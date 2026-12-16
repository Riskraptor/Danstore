#!/usr/bin/env bash
# Builds DanStore for macOS on one processor: the native (ahead-of-time
# compiled) app, wrapped in DanStore.app with its Info.plist and icon, signed
# ad hoc (no paid certificate, so macOS asks once before the first open), then
# a .dmg for people to download and a .zip of the same app that installed
# copies update themselves from. Runs on a Mac; Apple silicon builds the Intel
# version too. latest.json for both is written afterwards by release-manifest.sh.
#
#   ./scripts/package-macos.sh --arch arm64            # or x64
#   ./scripts/package-macos.sh --arch x64 --publish-dir <folder>
#
# Output: artifacts/release-macos/
#   DanStore-<version>-macos-<arch>.dmg
#   DanStore-<version>-macos-<arch>.zip
set -euo pipefail

here=$(cd "$(dirname "$0")" && pwd)
root=$(dirname "$here")                       # Desktop/
repo=$(dirname "$root")
arch=""
version=""
publish_dir=""
configuration=Release

while [ $# -gt 0 ]; do
  case "$1" in
    --arch) arch=$2; shift 2 ;;
    --version) version=$2; shift 2 ;;
    --publish-dir) publish_dir=$2; shift 2 ;;
    --configuration) configuration=$2; shift 2 ;;
    *) echo "Unknown option: $1" >&2; exit 2 ;;
  esac
done

case "$arch" in
  arm64|x64) ;;
  *) echo "--arch must be arm64 or x64" >&2; exit 2 ;;
esac
if [ -z "$version" ]; then
  version=$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' "$root/Directory.Build.props" | head -1)
fi
[[ "$version" =~ ^[0-9]+\.[0-9]+\.[0-9]+$ ]] || { echo "Version '$version' should look like 1.2.3" >&2; exit 2; }
echo "DanStore $version for macOS $arch"

# The same identifier MacDesktop uses for its LaunchAgents.
bundle_id=ke.co.kavangi.danstore
artifacts="$root/artifacts"
release="$artifacts/release-macos"
work="$artifacts/macos-$arch"
icon_512="$repo/StoreWeb/public/catalog/icons/danstore.png"
mkdir -p "$release"
rm -rf "$work"
mkdir -p "$work"

# ── The app ─────────────────────────────────────────────────────────────
if [ -z "$publish_dir" ]; then
  publish_dir="$artifacts/publish/osx-$arch"
  rm -rf "$publish_dir"
  echo "::group::Publish osx-$arch"
  dotnet publish "$root/src/DanStore.App/DanStore.App.csproj" -c "$configuration" -f net10.0 -r "osx-$arch" \
    -o "$publish_dir" "-p:Version=$version" -nologo
  echo "::endgroup::"
fi

app="$work/DanStore.app"
contents="$app/Contents"
mkdir -p "$contents/MacOS" "$contents/Resources"
cp -R "$publish_dir"/. "$contents/MacOS"/
# Debug symbols stay out of what people download.
find "$contents/MacOS" \( -name '*.dbg' -o -name '*.pdb' -o -name '*.dSYM' \) -prune -exec rm -rf {} +
exe="$contents/MacOS/DanStore"
[ -f "$exe" ] || { echo "No DanStore program in $publish_dir" >&2; exit 1; }
chmod 755 "$exe"
built_for=$(lipo -archs "$exe")
[ "$built_for" = "$([ "$arch" = x64 ] && echo x86_64 || echo arm64)" ] \
  || { echo "DanStore in $publish_dir is built for $built_for, not $arch" >&2; exit 1; }
echo "DanStore: $(du -sh "$exe" | cut -f1), app $(du -sh "$app" | cut -f1)"

# The oldest macOS the program itself was built to load on, so Finder says so
# plainly on an older Mac instead of the app failing to start.
min_macos=$(otool -l "$exe" | awk '/LC_BUILD_VERSION/ {found = 1} found && $1 == "minos" {print $2; exit}')
min_macos=${min_macos:-12.0}
echo "Needs macOS $min_macos or newer"

# ── The icon, at every size Finder and the Dock ask for ────────────────────
iconset="$work/danstore.iconset"
mkdir -p "$iconset"
for size in 16 32 128 256 512; do
  sips -z "$size" "$size" "$icon_512" --out "$iconset/icon_${size}x${size}.png" > /dev/null
  double=$((size * 2))
  if [ "$double" -le 512 ]; then
    sips -z "$double" "$double" "$icon_512" --out "$iconset/icon_${size}x${size}@2x.png" > /dev/null
  fi
done
iconutil -c icns "$iconset" -o "$contents/Resources/danstore.icns"

cat > "$contents/Info.plist" << EOF
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
  <key>CFBundleDevelopmentRegion</key>
  <string>en</string>
  <key>CFBundleDisplayName</key>
  <string>DanStore</string>
  <key>CFBundleExecutable</key>
  <string>DanStore</string>
  <key>CFBundleIconFile</key>
  <string>danstore</string>
  <key>CFBundleIdentifier</key>
  <string>$bundle_id</string>
  <key>CFBundleInfoDictionaryVersion</key>
  <string>6.0</string>
  <key>CFBundleName</key>
  <string>DanStore</string>
  <key>CFBundlePackageType</key>
  <string>APPL</string>
  <key>CFBundleShortVersionString</key>
  <string>$version</string>
  <key>CFBundleVersion</key>
  <string>$version</string>
  <key>LSApplicationCategoryType</key>
  <string>public.app-category.utilities</string>
  <key>LSMinimumSystemVersion</key>
  <string>$min_macos</string>
  <key>NSHighResolutionCapable</key>
  <true/>
  <key>NSHumanReadableCopyright</key>
  <string>DanStore. https://danstore.kavangi.co.ke</string>
</dict>
</plist>
EOF
plutil -lint "$contents/Info.plist"
printf 'APPL????' > "$contents/PkgInfo"

# Ad hoc: the app is sealed (any change to it shows), but by no named developer.
codesign --force --deep --sign - --identifier "$bundle_id" "$app"
codesign --verify --deep --strict --verbose=2 "$app"

# ── .zip: what installed copies download to update themselves ─────────────
# ditto keeps the signature, permissions and links exactly as they are.
ditto -c -k --keepParent "$app" "$release/DanStore-$version-macos-$arch.zip"

# ── .dmg: DanStore.app next to a link to Applications, to drag across ────
dmg_root="$work/dmg"
mkdir -p "$dmg_root"
ditto "$app" "$dmg_root/DanStore.app"
ln -s /Applications "$dmg_root/Applications"
hdiutil create -volname DanStore -srcfolder "$dmg_root" -fs HFS+ -format UDZO -ov \
  "$release/DanStore-$version-macos-$arch.dmg" > /dev/null
hdiutil verify "$release/DanStore-$version-macos-$arch.dmg" > /dev/null

ls -la "$release"
