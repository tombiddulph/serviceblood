#!/usr/bin/env bash
set -euo pipefail

root="$(cd "$(dirname "$0")/.." && pwd)"
cd "$root"
work="$(mktemp -d "${TMPDIR:-/tmp}/blood-parity.XXXXXXXX")"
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
SB_HOST=127.0.0.1 SB_PORT=0 SB_HEALTH_PORT=0 \
  SB_CONFIG_PATH=tests/dotnet-parity/Config.parity.json \
  "$work/broker" >"$work/broker.log" 2>&1 &
pid=$!
port=""
health_port=""
for ((i = 0; i < 150; i++)); do
  line="$(grep -sm1 '^READY 127\.0\.0\.1:[0-9][0-9]*$' "$work/broker.log" || true)"
  health_line="$(grep -sm1 '^HEALTH 127\.0\.0\.1:[0-9][0-9]*$' "$work/broker.log" || true)"
  [[ -z "$line" ]] || port="${line##*:}"
  [[ -z "$health_line" ]] || health_port="${health_line##*:}"
  if [[ -n "$port" && -n "$health_port" ]]; then
    break
  fi
  if ! kill -0 "$pid" 2>/dev/null; then
    echo "Broker exited before readiness" >&2
    cat "$work/broker.log" >&2
    exit 1
  fi
  sleep 0.1
done
if [[ -z "$port" || -z "$health_port" ]]; then
  echo "Timed out waiting for broker readiness" >&2
  cat "$work/broker.log" >&2
  exit 1
fi
echo "HEALTH 127.0.0.1:$health_port"
echo "READY 127.0.0.1:$port"
dotnet run --project tests/dotnet-parity/ParitySuite.csproj -- \
  --host 127.0.0.1 --amqp-port "$port" --health-port "$health_port" --suite all
