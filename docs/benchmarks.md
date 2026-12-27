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

## Verified Apple M1 Max comparison (macOS ARM64)

Side-by-side benchmark run using the official `Azure.Messaging.ServiceBus` **7.21.0** `.NET` SDK driver (`bench/run-compare.sh`):

- **Hardware**: MacBook Pro (`MacBookPro18,4`), Apple M1 Max, 10 cores, 64 GiB RAM, macOS 27.4
- **Workload**: 5 startup runs, 50 warmups, 500 measured send/PeekLock receive/complete operations, 256-byte payloads, queue `orders`, 0 errors on both brokers
- **Revisions**: ServiceBlood `--opt=3 --lto=full` (commit `188b52d`) vs ServiceBus Lite Native AOT (commit `e77a7c0`)

| Metric | ServiceBlood (`--opt=3 --lto=full`) | ServiceBus Lite (Native AOT) |
| --- | ---: | ---: |
| Executable size | `1,345,099` B (1.28 MB) | `24,240,992` B (23.1 MB)* |
| Startup median | `45.956 ms` | `72.974 ms` |
| Startup range | `44.095–200.813 ms` | `69.720–663.470 ms` |
| Idle RSS | `2,112 KiB` (`2.06 MiB`) | `38,688 KiB` (`37.78 MiB`) |
| Loaded peak RSS | `3,136 KiB` (`3.06 MiB`) | `41,200 KiB` (`40.23 MiB`) |
| `c=1` throughput | `2,755.024 msg/s` | `2,113.512 msg/s` |
| `c=1` latency (p50 / p95 / p99) | `0.290 / 0.666 / 1.498 ms` | `0.356 / 0.952 / 2.127 ms` |
| `c=4` throughput | `13,594.197 msg/s` | `9,689.998 msg/s` |
| `c=4` latency (p50 / p95 / p99) | `0.278 / 0.381 / 0.414 ms` | `0.365 / 0.606 / 1.419 ms` |
| Errors | `0` | `0` |

\*Excludes the accompanying `libe_sqlite3.dylib`.

## Raw AMQP 1.0 smoke measurements (Linux x64, separate from `.NET` SDK benchmark)

The following measurements are raw cross-connection AMQP 1.0 peer smoke tests on a Homelab Linux x64 host. They exclude the `.NET` SDK client overhead and are **not** directly comparable to the official `.NET` SDK benchmark above:

- PeekLock + Complete RTT (p50): `36.6 µs`
- PeekLock + Complete throughput: `71,640 msg/s`
- ReceiveAndDelete throughput: `249,078 msg/s`

## Verified Windows baseline

The checked-in [JSON report](../bench/lite-baseline.json) and [complete output](../bench/lite-baseline.md) are a Windows ServiceBus Lite-only observation on the recorded machine, from revision `1ad76bf567b25825790ba744ba364af850272250`. It used the existing Release published `ServiceBusLite.Tool.exe`; its AOT status was not verified, so this is **not** a Native AOT comparison. Five readiness samples were 599.853, 557.130, 549.481, 549.733 and 555.855 ms; idle working sets were 60064, 59036, 58964, 59316 and 59264 KiB. The measured results were:

| Concurrency | Completed | Errors | msg/s | p50 ms | p95 ms | p99 ms | Peak KiB |
|---:|---:|---:|---:|---:|---:|---:|---:|
| 1 | 500 | 0 | 2409.257 | 0.387 | 0.540 | 0.746 | 71324 |
| 4 | 500 | 0 | 8096.550 | 0.441 | 0.582 | 2.625 | 78856 |

Both load phases followed 50 warm-ups. The launched process exited after the run.
