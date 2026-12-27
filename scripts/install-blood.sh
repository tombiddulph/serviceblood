#!/usr/bin/env bash
set -euo pipefail

version=0.0.25
case "$(uname -s)-$(uname -m)" in
    Linux-x86_64) platform=linux-x86_64; sha=0c5e90877eda2a174500dbe02f37b35b0c5e771a7e60919b3eb42cb517fd7e84 ;;
    Linux-aarch64|Linux-arm64) platform=linux-arm64; sha=68a0dd09f4386ee8a39c4120857e015fc94afa1830ca98341bb7a0fb294b2249 ;;
    Darwin-arm64) platform=macos-arm64; sha=d480f13c805a11a829297fd5dcc9cb0cef71fbcbbacae87725dd3edaabdbe566 ;;
    *) echo "Unsupported platform: $(uname -s)-$(uname -m)" >&2; exit 1 ;;
esac

root="$(cd "$(dirname "$0")/.." && pwd)"
dest="$root/.blood/toolchain/$version"
archive="blood-$version-$platform.tar.gz"
tmp="$(mktemp -d)"
trap 'rm -rf "$tmp"' EXIT
curl --fail --location --silent --show-error \
    "https://github.com/anomalyco/blood/releases/download/v$version/$archive" -o "$tmp/$archive"
if command -v sha256sum >/dev/null 2>&1; then
    actual="$(sha256sum "$tmp/$archive" | cut -d ' ' -f 1)"
else
    actual="$(shasum -a 256 "$tmp/$archive" | cut -d ' ' -f 1)"
fi
if [[ "$actual" != "$sha" ]]; then
    echo "SHA256 mismatch for $archive" >&2
    exit 1
fi
mkdir -p "$dest"
tar -xzf "$tmp/$archive" -C "$dest"
echo "Installed Blood in $dest"
