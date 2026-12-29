#!/usr/bin/env bash
set -euo pipefail
root="$(cd "$(dirname "$0")/.." && pwd)"
cd "$root"
out="${BENCH_OUTPUT_DIR:-$root/bench-results}"
mkdir -p "$out"
out="$(cd "$out" && pwd)"
work="$(mktemp -d "${TMPDIR:-/tmp}/broker-bench.XXXXXXXX")"
trap 'rm -rf "$work"' EXIT
blood build --frozen --opt=3 --lto=full serviceblood.broker.main -o "$work/serviceblood"
dotnet build bench/BrokerBench.csproj -c Release
runner=(dotnet "$root/bench/bin/Release/net11.0/BrokerBench.dll")
common=(--warmup "${WARMUP:-50}" --messages "${MESSAGES:-500}" --payload-bytes "${PAYLOAD_BYTES:-256}" --concurrency "${CONCURRENCY:-1,4}" --prefetch "${PREFETCH:-0}" --startup-runs "${STARTUP_RUNS:-5}")
common+=(--batch-size "${BATCH_SIZE:-0}" --max-in-flight "${MAX_IN_FLIGHT:-256}")
common+=(--sender-connections "${SENDER_CONNECTIONS:-1}" --receiver-connections "${RECEIVER_CONNECTIONS:-0}")
"${runner[@]}" --name serviceblood --command "$work/serviceblood" --port "${BLOOD_PORT:-25673}" --env SB_HOST=127.0.0.1 --env "SB_PORT=${BLOOD_PORT:-25673}" --env SB_QUEUE=orders --readiness-mode stdout --revision "$(git rev-parse HEAD)" --build-flags '--opt=3 --lto=full --frozen' --output "$out/serviceblood" "${common[@]}"
if [[ -n "${SERVICEBUS_LITE_BIN:-}" ]]; then
  : "${SERVICEBUS_LITE_REVISION:?Set SERVICEBUS_LITE_REVISION to the Lite source revision}"
  : "${SERVICEBUS_LITE_BUILD_FLAGS:?Set SERVICEBUS_LITE_BUILD_FLAGS to its actual build flags}"
  "${runner[@]}" --name servicebus-lite --command "$SERVICEBUS_LITE_BIN" --port "${LITE_PORT:-25672}" --admin-port "${LITE_ADMIN_PORT:-25300}" --env "SERVICEBUSLITE_AMQP_PORT=${LITE_PORT:-25672}" --env "SERVICEBUSLITE_ADMIN_PORT=${LITE_ADMIN_PORT:-25300}" --readiness-mode http --revision "$SERVICEBUS_LITE_REVISION" --build-flags "$SERVICEBUS_LITE_BUILD_FLAGS" --output "$out/lite" "${common[@]}"
fi
python3 - "$out" <<'PY'
import json, pathlib, statistics, sys
p = pathlib.Path(sys.argv[1])
names = ['serviceblood'] + (['lite'] if __import__('os').environ.get('SERVICEBUS_LITE_BIN') else [])
lines = ['# Broker comparison', '']
workload = json.loads((p / 'serviceblood.json').read_text())
topology = workload['results'][0]
lines += [f"Sender connections: {topology['sender_connections']}; dedicated receiver connections: {topology['receiver_connections']}."]
lines += [f"Prefetch: {workload['prefetch']}; batch size: {workload['batch_size'] or 'coupled'}; max in flight: {workload['max_in_flight'] or 'per worker'}.", '',
          '| Broker | Concurrency | Startup median ms | Idle median KiB | Peak loaded KiB | msg/s | p50 ms | p95 ms | p99 ms | Errors |', '|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|']
for name in names:
    d = json.loads((p / (name + '.json')).read_text())
    for r in d['results']:
        lines.append('| {} | {} | {:.3f} | {:.0f} | {} | {} | {} | {} | {} | {} |'.format(d['name'], r['concurrency'], statistics.median(x['time_to_ready_ms'] for x in d['startup_runs']), statistics.median(x['idle_rss_kb'] for x in d['startup_runs']), r['loaded_peak_rss_kb'], r['throughput_msg_s'], r['p50_ms'], r['p95_ms'], r['p99_ms'], r['errors']))
(p / 'comparison.md').write_text('\n'.join(lines) + '\n')
print('\n'.join(lines))
PY

