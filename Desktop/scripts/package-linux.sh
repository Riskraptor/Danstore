#!/usr/bin/env bash
# Builds DanStore for Linux on one processor: the native (ahead-of-time
# compiled) app, then an AppImage, a .deb and a .tar.gz of it, each with the
# menu entry and icon. Run it on a Linux machine of that processor (CI uses
# ubuntu-latest for x64 and ubuntu-24.04-arm for arm64). latest.json for both
# processors is written afterwards by release-manifest.sh.
#
#   ./scripts/package-linux.sh --arch x64            # or arm64
#   ./scripts/package-linux.sh --arch x64 --publish-dir <folder>
#       packages an app already published there (from any OS, e.g. a
#       self-contained build made with -p:PublishAot=false)
#
# Output: artifacts/release-linux/
#   DanStore-<version>-linux-<arch>.AppImage
#   DanStore-<version>-linux-<arch>.deb
#   DanStore-<version>-linux-<arch>.tar.gz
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
  x64) deb_arch=amd64; appimage_arch=x86_64 ;;
  arm64) deb_arch=arm64; appimage_arch=aarch64 ;;
  *) echo "--arch must be x64 or arm64" >&2; exit 2 ;;
esac
if [ -z "$version" ]; then
  version=$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' "$root/Directory.Build.props" | head -1)
fi
[[ "$version" =~ ^[0-9]+\.[0-9]+\.[0-9]+$ ]] || { echo "Version '$version' should look like 1.2.3" >&2; exit 2; }
echo "DanStore $version for Linux $arch"

# The official AppImage tools, pinned: a version and its SHA-256 (from the
# GitHub release), checked before anything runs. appimagetool runs on this
# machine's processor; the runtime is the one built into the AppImage.
appimagetool_version=1.9.1
runtime_version=20251108
declare -A appimagetool_sha=(
  [x86_64]=ed4ce84f0d9caff66f50bcca6ff6f35aae54ce8135408b3fa33abfc3cb384eb0
  [aarch64]=f0837e7448a0c1e4e650a93bb3e85802546e60654ef287576f46c71c126a9158
)
declare -A runtime_sha=(
  [x86_64]=2fca8b443c92510f1483a883f60061ad09b46b978b2631c807cd873a47ec260d
  [aarch64]=00cbdfcf917cc6c0ff6d3347d59e0ca1f7f45a6df1a428a0d6d8a78664d87444
)

artifacts="$root/artifacts"
release="$artifacts/release-linux"
work="$artifacts/linux-$arch"
icon_svg="$root/src/DanStore.App/Assets/logo.svg"
icon_256="$root/src/DanStore.App/Assets/logo-256.png"
icon_512="$repo/StoreWeb/public/catalog/icons/danstore.png"
mkdir -p "$release"
rm -rf "$work"
mkdir -p "$work"

# ── The app ─────────────────────────────────────────────────────────────
if [ -z "$publish_dir" ]; then
  publish_dir="$artifacts/publish/linux-$arch"
  rm -rf "$publish_dir"
  echo "::group::Publish linux-$arch"
  dotnet publish "$root/src/DanStore.App/DanStore.App.csproj" -c "$configuration" -f net10.0 -r "linux-$arch" \
    -o "$publish_dir" "-p:Version=$version" -nologo
  echo "::endgroup::"
fi
app="$work/app"
mkdir -p "$app"
cp -R "$publish_dir"/. "$app"/
find "$app" \( -name '*.dbg' -o -name '*.pdb' \) -delete
[ -f "$app/DanStore" ] || { echo "No DanStore program in $publish_dir" >&2; exit 1; }
chmod 755 "$app/DanStore"
echo "DanStore: $(du -sh "$app/DanStore" | cut -f1), folder $(du -sh "$app" | cut -f1)"

# The newest C library the app needs, so the .deb asks for at least that one.
glibc=2.34
if command -v objdump > /dev/null; then
  needed=$(find "$app" -maxdepth 1 -type f \( -name DanStore -o -name '*.so' \) -exec objdump -T {} + 2> /dev/null \
    | grep -o 'GLIBC_[0-9][0-9.]*' | sed 's/GLIBC_//' | sort -uV | tail -1 || true)
  [ -n "$needed" ] && glibc=$needed
  echo "Needs glibc $glibc or newer; libraries: $(objdump -p "$app/DanStore" | awk '/NEEDED/ {print $2}' | tr '\n' ' ')"
fi

desktop_entry() {
  # $1: what Exec starts. %u passes a danstore:// link to the running copy.
  cat << EOF
[Desktop Entry]
Type=Application
Name=DanStore
GenericName=App Store
Comment=Find, install and update apps from every source in one place
Exec=$1 %u
Icon=danstore
Terminal=false
Categories=Utility;
Keywords=apps;store;install;update;flatpak;homebrew;
MimeType=x-scheme-handler/danstore;
StartupWMClass=DanStore
EOF
}

# ── .tar.gz: the app folder as it is, for people who keep it themselves ──
tar_name="DanStore-$version-linux-$arch"
tar_root="$work/tar/$tar_name"
mkdir -p "$tar_root"
cp -R "$app"/. "$tar_root"/
install -m 644 "$icon_256" "$tar_root/danstore.png"
tar -C "$work/tar" --owner=0 --group=0 --numeric-owner -czf "$release/$tar_name.tar.gz" "$tar_name"

# ── .deb: /opt/danstore, a danstore command, the menu entry and icons ────
deb="$work/deb"
mkdir -p "$deb/DEBIAN" "$deb/opt/danstore" "$deb/usr/bin" "$deb/usr/share/applications" \
  "$deb/usr/share/icons/hicolor/scalable/apps" "$deb/usr/share/icons/hicolor/256x256/apps" \
  "$deb/usr/share/icons/hicolor/512x512/apps" "$deb/usr/share/doc/danstore"
cp -R "$app"/. "$deb/opt/danstore"/
ln -s ../../opt/danstore/DanStore "$deb/usr/bin/danstore"
desktop_entry /opt/danstore/DanStore > "$deb/usr/share/applications/danstore.desktop"
install -m 644 "$icon_svg" "$deb/usr/share/icons/hicolor/scalable/apps/danstore.svg"
install -m 644 "$icon_256" "$deb/usr/share/icons/hicolor/256x256/apps/danstore.png"
install -m 644 "$icon_512" "$deb/usr/share/icons/hicolor/512x512/apps/danstore.png"
cat > "$deb/usr/share/doc/danstore/copyright" << EOF
DanStore
Copyright DanStore
https://danstore.kavangi.co.ke
EOF
installed_size=$(du -sk --exclude=DEBIAN "$deb" | cut -f1)
# The text libraries come with the app (no ICU needed); TLS comes from the system's OpenSSL.
cat > "$deb/DEBIAN/control" << EOF
Package: danstore
Version: $version
Architecture: $deb_arch
Maintainer: DanStore <https://danstore.kavangi.co.ke/contact>
Installed-Size: $installed_size
Depends: libc6 (>= $glibc), libgcc-s1, libstdc++6, zlib1g, libssl3t64 | libssl3 | libssl1.1, libfontconfig1, libfreetype6, libx11-6, libice6, libsm6
Section: admin
Priority: optional
Homepage: https://danstore.kavangi.co.ke
Description: Apps from every source, in one store
 DanStore finds, installs and keeps up to date apps from Flathub, Homebrew,
 the maker's own apps and developer tools (npm, pip, cargo, .NET tools),
 all in one place.
EOF
find "$deb" -type d -exec chmod 755 {} +
dpkg-deb --root-owner-group -Zxz --build "$deb" "$release/DanStore-$version-linux-$arch.deb" > /dev/null
dpkg-deb --info "$release/DanStore-$version-linux-$arch.deb" | sed -n '1,20p'

# ── AppImage: one file that runs from anywhere and updates itself ────────
tools="$artifacts/appimage-tools"
mkdir -p "$tools"
host_arch=$(uname -m)
[ -n "${appimagetool_sha[$host_arch]:-}" ] || { echo "No pinned appimagetool for this machine ($host_arch)" >&2; exit 1; }

fetch_checked() {
  # Downloaded only when missing, and always checked before it's used.
  local url=$1 file=$2 sha=$3
  if [ ! -f "$file" ]; then
    curl -fsSL --retry 3 -o "$file.part" "$url"
    mv "$file.part" "$file"
  fi
  if ! echo "$sha  $file" | sha256sum -c - > /dev/null; then
    rm -f "$file"
    echo "$(basename "$file") doesn't match its pinned SHA-256, so it wasn't used" >&2
    exit 1
  fi
}
appimagetool="$tools/appimagetool-$appimagetool_version-$host_arch.AppImage"
runtime="$tools/runtime-$runtime_version-$appimage_arch"
fetch_checked "https://github.com/AppImage/appimagetool/releases/download/$appimagetool_version/appimagetool-$host_arch.AppImage" "$appimagetool" "${appimagetool_sha[$host_arch]}"
fetch_checked "https://github.com/AppImage/type2-runtime/releases/download/$runtime_version/runtime-$appimage_arch" "$runtime" "${runtime_sha[$appimage_arch]}"
chmod 755 "$appimagetool"

appdir="$work/DanStore.AppDir"
mkdir -p "$appdir/usr/bin" "$appdir/usr/share/applications" "$appdir/usr/share/icons/hicolor/256x256/apps"
cp -R "$app"/. "$appdir/usr/bin"/
ln -s usr/bin/DanStore "$appdir/AppRun"
desktop_entry DanStore > "$appdir/danstore.desktop"
cp "$appdir/danstore.desktop" "$appdir/usr/share/applications/danstore.desktop"
install -m 644 "$icon_256" "$appdir/danstore.png"
install -m 644 "$icon_256" "$appdir/usr/share/icons/hicolor/256x256/apps/danstore.png"
ln -s danstore.png "$appdir/.DirIcon"
# Extract-and-run: CI machines have no FUSE to mount appimagetool's own AppImage.
APPIMAGE_EXTRACT_AND_RUN=1 ARCH=$appimage_arch "$appimagetool" --no-appstream --runtime-file "$runtime" \
  "$appdir" "$release/DanStore-$version-linux-$arch.AppImage"
chmod 755 "$release/DanStore-$version-linux-$arch.AppImage"

ls -la "$release"
