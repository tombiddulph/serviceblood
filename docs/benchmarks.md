# Benchmark methodology

The driver uses Azure.Messaging.ServiceBus 7.21.0 and synthetic messages over plaintext AMQP on loopback with the dummy `SAS_KEY_VALUE` credential. Use an empty, dedicated `orders` queue and trusted local binaries configured to bind only loopback. The driver restricts client and readiness endpoints to loopback; it cannot enforce the listener configuration of an arbitrary executable. Do not use real credentials or shared queues.

Each startup sample launches a fresh process, times process start to the configured ready signal, samples its working set immediately, and terminates its process tree. HTTP/TCP readiness is polled every 20 ms, so timing includes polling delay; stdout readiness recognizes `READY 127.0.0.1:<port>`. The loaded run uses another fresh process. RSS is the operating system working set (`Process.WorkingSet64`), sampled every 10 ms during each load phase; brief peaks may be missed and child processes are excluded. Values are KiB. An externally started broker has no process memory or startup samples. Startup results and load phases are independent; load metrics are one run per concurrency, not repeated trials. Repeat the full command for variation.

Each concurrency level warms up with 50 send/PeekLock receive/complete operations, then measures 500 such operations with 256-byte bodies. Concurrent operations share a sender and receiver; message IDs correlate each completed message to its send start. Latency ends after completion and nearest-rank percentiles use successful completions. Throughput is successful completions divided by measured wall time. Errors include warm-up and measured operation failures; failures can leave messages in the queue, so discard failed runs. Comparisons require zero errors and identical workload, host and machine conditions. Reports include revision and build flags supplied by the operator; verify those match the binaries. Process startup is cold at the process level, not necessarily at the OS cache level. Idle memory is sampled immediately at readiness, without an additional settling period.

## Linux/macOS comparison

Install the pinned Blood toolchain from [blood-toolchain.md](blood-toolchain.md), .NET SDK 8 or later, Python 3 and Native AOT prerequisites. Publish ServiceBus Lite Native AOT from its own checkout and set its absolute executable path and actual source revision/flags. For example, using a suitable runtime identifier:

```sh
# In the ServiceBus Lite checkout (choose linux-x64, linux-arm64, osx-x64 or osx-arm64):
dotnet publish src/ServiceBusLite.Native/ServiceBusLite.Native.csproj -c Release -r linux-x64 -p:PublishAot=true -o /tmp/lite-aot
# In this checkout:
blood pkg fetch
export SERVICEBUS_LITE_BIN=/tmp/lite-aot/ServiceBusLite.Native
export SERVICEBUS_LITE_REVISION='<Lite git revision>'
export SERVICEBUS_LITE_BUILD_FLAGS='-c Release -r linux-x64 -p:PublishAot=true'
./bench/run-compare.sh
```

The script builds Blood with `--frozen --opt=3 --lto=full`, runs both brokers sequentially, and writes JSON, Markdown and a comparison table under `bench-results/` (override with `BENCH_OUTPUT_DIR`). Without `SERVICEBUS_LITE_BIN` it runs Blood only. Override `WARMUP`, `MESSAGES`, `PAYLOAD_BYTES`, `CONCURRENCY` (comma-separated), `STARTUP_RUNS`, `BLOOD_PORT`, `LITE_PORT`, or `LITE_ADMIN_PORT` as needed. Reserve unused ports and avoid other workloads. The script and Blood optimized build require verification on the target platform.

For an existing process use `dotnet run --project bench/BrokerBench.csproj -- --name lite --host 127.0.0.1 --port 25672 --readiness-mode tcp --revision <revision> --build-flags <flags> --output bench-result`. For spawned processes use `--command`, optional `--args` and repeated `--env KEY=VALUE`; HTTP readiness uses `--admin-port`, and `--timeout-seconds` bounds readiness and individual operations. The process is forcefully terminated after each sample, including on errors. Avoid wrappers: memory covers only the launched process. A pre-started run does not measure startup or RSS.

## Verified Windows baseline

The checked-in [JSON report](../bench/lite-baseline.json) and [complete output](../bench/lite-baseline.md) are a Windows ServiceBus Lite-only observation on the recorded machine, from revision `1ad76bf567b25825790ba744ba364af850272250`. It used the existing Release published `ServiceBusLite.Tool.exe`; its AOT status was not verified, so this is **not** a Native AOT comparison. Five readiness samples were 599.853, 557.130, 549.481, 549.733 and 555.855 ms; idle working sets were 60064, 59036, 58964, 59316 and 59264 KiB. The measured results were:

| Concurrency | Completed | Errors | msg/s | p50 ms | p95 ms | p99 ms | Peak KiB |
|---:|---:|---:|---:|---:|---:|---:|---:|
| 1 | 500 | 0 | 2409.257 | 0.387 | 0.540 | 0.746 | 71324 |
| 4 | 500 | 0 | 8096.550 | 0.441 | 0.582 | 2.625 | 78856 |

Both load phases followed 50 warm-ups. The launched process exited after the run. Side-by-side optimized Blood and ServiceBus Lite Native AOT numbers remain to be captured on macOS or Linux; this Windows run does not establish a comparison.
