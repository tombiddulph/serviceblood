#!/usr/bin/env bash
set -euo pipefail

if [[ $# != 2 || ! "$1" =~ ^[A-Za-z0-9._+-]+$ || ! "$2" =~ ^[A-Za-z0-9._+-]+$ ]]; then
  echo "Usage: $0 <version> <target>" >&2
  exit 2
fi
root="$(cd "$(dirname "$0")/.." && pwd)"
cd "$root"
version="$1"
target="$2"
work="$(mktemp -d "${TMPDIR:-/tmp}/servicebus-release.XXXXXXXX")"
pid=""
cleanup() {
  if [[ -n "$pid" ]]; then
    kill "$pid" 2>/dev/null || true
    wait "$pid" 2>/dev/null || true
  fi
  rm -rf "$work"
}
trap cleanup EXIT
trap 'exit 130' INT
trap 'exit 143' TERM

blood build --frozen --opt=3 --lto=full servicebus_blood.broker.main -o "$work/servicebus-blood"
SB_HOST=127.0.0.1 SB_PORT=0 "$work/servicebus-blood" >"$work/broker.log" 2>&1 &
pid=$!
ready=""
for ((i = 0; i < 50; i++)); do
  ready="$(grep -m1 '^READY 127\.0\.0\.1:[0-9][0-9]*$' "$work/broker.log" || true)"
  [[ -n "$ready" ]] && break
  if ! kill -0 "$pid" 2>/dev/null; then
    echo "Broker exited before readiness" >&2
    cat "$work/broker.log" >&2
    exit 1
  fi
  sleep 0.1
done
if [[ -z "$ready" ]]; then
  echo "Timed out waiting for broker readiness" >&2
  cat "$work/broker.log" >&2
  exit 1
fi
echo "$ready"
kill "$pid"
wait "$pid" 2>/dev/null || true
pid=""
cp README.md "$work/README.md"
mkdir -p dist
archive="servicebus-blood-$version-$target.tar.gz"
tar -czf "dist/$archive" -C "$work" servicebus-blood README.md
(
  cd dist
  if command -v sha256sum >/dev/null 2>&1; then
    sha256sum "$archive"
  else
    shasum -a 256 "$archive"
  fi
) >> dist/SHA256SUMS.txt
