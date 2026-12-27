#!/usr/bin/env bash
set -euo pipefail

root="$(cd "$(dirname "$0")/.." && pwd)"
cd "$root"
work="$(mktemp -d "${TMPDIR:-/tmp}/blood-roundtrip.XXXXXXXX")"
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

blood build --frozen servicebus_blood.broker.main -o "$work/broker"
SB_HOST=127.0.0.1 SB_PORT=0 SB_QUEUE=orders SB_LOCK_SECONDS=5 \
  "$work/broker" >"$work/broker.log" 2>&1 &
pid=$!
port=""
for ((i = 0; i < 150; i++)); do
  if [[ -f "$work/broker.log" ]]; then
    line="$(grep -m1 '^READY 127\.0\.0\.1:[0-9][0-9]*$' "$work/broker.log" || true)"
    if [[ -n "$line" ]]; then
      port="${line##*:}"
      break
    fi
  fi
  if ! kill -0 "$pid" 2>/dev/null; then
    echo "Broker exited before readiness" >&2
    cat "$work/broker.log" >&2
    exit 1
  fi
  sleep 0.1
done
if [[ -z "$port" ]]; then
  echo "Timed out waiting for broker readiness" >&2
  cat "$work/broker.log" >&2
  exit 1
fi
echo "READY 127.0.0.1:$port"
SB_HOST=127.0.0.1 SB_PORT="$port" SB_QUEUE=orders SB_LOCK_SECONDS=5 \
  dotnet run --project tests/dotnet-client/Scenario.csproj
