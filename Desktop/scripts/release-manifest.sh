#!/usr/bin/env bash
# Writes latest.json for DanStore's Linux or macOS release, from the files in a
# folder, and signs it exactly as package.ps1 signs Windows' latest.json: an
# ECDSA P-256 / SHA-256 signature by $DANSTORE_RELEASE_KEY (a PEM private key),
# DER, base64, in latest.json.sig. Installed copies only update to a latest.json
# carrying that signature, and only to a file whose SHA-256 and size it lists.
#
#   release-manifest.sh --os linux --dir artifacts/release-linux [--require-signature]
#   release-manifest.sh --os macos --dir artifacts/release-macos [--require-signature]
#
# Linux:  { version, released, notes,
#           appimage: { x64, arm64 }, deb: { x64, arm64 }, tarball: { x64, arm64 } }
# macOS:  { version, released, notes, dmg: { arm64, x64 }, zip: { arm64, x64 } }
# Each file is { url, sha256, size }. Windows' latest.json is not touched.
set -euo pipefail

here=$(cd "$(dirname "$0")" && pwd)
root=$(dirname "$here")                       # Desktop/
os=""
dir=""
version=""
base_url=""
notes_file=""
require_signature=false

while [ $# -gt 0 ]; do
  case "$1" in
    --os) os=$2; shift 2 ;;
    --dir) dir=$2; shift 2 ;;
    --version) version=$2; shift 2 ;;
    --base-url) base_url=$2; shift 2 ;;
    --notes) notes_file=$2; shift 2 ;;
    --require-signature) require_signature=true; shift ;;
    *) echo "Unknown option: $1" >&2; exit 2 ;;
  esac
done

case "$os" in
  linux) kinds="appimage:AppImage deb:deb tarball:tar.gz" ;;
  macos) kinds="dmg:dmg zip:zip" ;;
  *) echo "--os must be linux or macos" >&2; exit 2 ;;
esac
[ -n "$dir" ] && [ -d "$dir" ] || { echo "--dir must be a folder with the release files" >&2; exit 2; }
if [ -z "$version" ]; then
  version=$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' "$root/Directory.Build.props" | head -1)
fi
[[ "$version" =~ ^[0-9]+\.[0-9]+\.[0-9]+$ ]] || { echo "Version '$version' should look like 1.2.3" >&2; exit 2; }
base_url=${base_url:-https://danstore.kavangi.co.ke/downloads/$os}
if [ -z "$notes_file" ]; then
  notes_file="$root/installer/release-notes-unix.txt"
  [ -f "$notes_file" ] || notes_file="$root/installer/release-notes.txt"
fi

# A JSON string: our own notes, links, hashes and numbers need no more than this.
json_string() {
  local s=$1
  s=${s//\\/\\\\}; s=${s//\"/\\\"}; s=${s//$'\r'/}; s=${s//$'\n'/\\n}; s=${s//$'\t'/\\t}
  printf '"%s"' "$s"
}

sha256_of() {
  if command -v sha256sum > /dev/null; then sha256sum "$1" | cut -d' ' -f1; else shasum -a 256 "$1" | cut -d' ' -f1; fi
}

size_of() { wc -c < "$1" | tr -d ' '; }

body=""
found=0
for kind in $kinds; do
  key=${kind%%:*}
  ext=${kind#*:}
  entries=""
  for arch in x64 arm64; do
    file="$dir/DanStore-$version-$os-$arch.$ext"
    [ -f "$file" ] || continue
    name=$(basename "$file")
    entry="$(json_string "$arch"): { \"url\": $(json_string "$base_url/$name"), \"sha256\": \"$(sha256_of "$file")\", \"size\": $(size_of "$file") }"
    entries="${entries:+$entries,
    }$entry"
    found=$((found + 1))
  done
  [ -n "$entries" ] && body="$body,
  \"$key\": {
    $entries
  }"
done
[ "$found" -gt 0 ] || { echo "No DanStore-$version-$os-*.* files in $dir" >&2; exit 1; }

notes=""
[ -f "$notes_file" ] && notes=$(sed -e 's/[[:space:]]*$//' "$notes_file")
manifest="$dir/latest.json"
{
  printf '{\n  "version": %s,\n  "released": %s' "$(json_string "$version")" "$(json_string "$(date -u +%Y-%m-%dT%H:%M:%SZ)")"
  [ -n "$notes" ] && printf ',\n  "notes": %s' "$(json_string "$notes")"
  printf '%s\n}\n' "$body"
} > "$manifest"

# Checked as JSON by whichever reader this machine has.
if command -v jq > /dev/null; then jq -e '.version' "$manifest" > /dev/null
elif command -v python3 > /dev/null; then python3 -I -c 'import json,sys; json.load(open(sys.argv[1]))' "$manifest"
fi
echo "Wrote $manifest ($found files)"

# The signature covers latest.json byte for byte, and with it every file's SHA-256.
if [ -n "${DANSTORE_RELEASE_KEY:-}" ]; then
  umask 077
  work=$(mktemp -d)
  trap 'rm -rf "$work"' EXIT
  printf '%s\n' "$DANSTORE_RELEASE_KEY" > "$work/key.pem"
  if ! openssl dgst -sha256 -sign "$work/key.pem" -out "$work/latest.der" "$manifest"; then
    echo "Signing latest.json failed: is DANSTORE_RELEASE_KEY a PEM private key?" >&2
    exit 1
  fi
  base64 < "$work/latest.der" | tr -d '\n' > "$manifest.sig"
  # The same check installed copies make, against the public key kept in the repo.
  openssl dgst -sha256 -verify "$root/installer/danstore-release-public.pem" -signature "$work/latest.der" "$manifest" > /dev/null \
    || { echo "latest.json.sig doesn't match installer/danstore-release-public.pem" >&2; exit 1; }
  echo "latest.json signed with the release key"
elif [ "$require_signature" = true ]; then
  echo "DANSTORE_RELEASE_KEY is needed: installed copies of DanStore refuse an unsigned latest.json" >&2
  exit 1
else
  echo "warning: latest.json is not signed (no DANSTORE_RELEASE_KEY), so installed copies would not update to this build" >&2
fi
