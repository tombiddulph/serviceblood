# Benchmark methodology

The driver uses Azure.Messaging.ServiceBus 7.21.0 and synthetic messages over plaintext AMQP on loopback with the dummy `SAS_KEY_VALUE` credential. Use an empty, dedicated `orders` queue and trusted local binaries configured to bind only loopback. The driver restricts client and readiness endpoints to loopback; it cannot enforce the listener configuration of an arbitrary executable. Do not use real credentials or shared queues.

Each startup sample launches a fresh process, times process start to the configured ready signal, samples its working set immediately, and terminates its process tree. HTTP/TCP readiness is polled every 20 ms, so timing includes polling delay; stdout readiness recognizes `READY 127.0.0.1:<port>`. The loaded run uses another fresh process. RSS is the operating system working set (`Process.WorkingSet64`), sampled every 10 ms during each load phase; brief peaks may be missed and child processes are excluded. Values are KiB. An externally started broker has no process memory or startup samples. Startup results and load phases are independent; load metrics are one run per concurrency, not repeated trials. Repeat the full command for variation.

Each concurrency level warms up with 50 send/PeekLock receive/complete operations, then measures 500 such operations with 256-byte bodies. Concurrent operations share a sender and receiver; message IDs correlate each completed message to its send start. Latency ends after completion and nearest-rank percentiles use successful completions. Throughput is successful completions divided by measured wall time. Errors include warm-up and measured operation failures; failures can leave messages in the queue, so discard failed runs. Comparisons require zero errors and identical workload, host and machine conditions. Reports include revision and build flags supplied by the operator; verify those match the binaries. Process startup is cold at the process level, not necessarily at the OS cache level. Idle memory is sampled immediately at readiness, without an additional settling period.

## Batched sends and prefetch

The default `--batch-size 0` keeps each worker's send, receive and completion
together. Set `--batch-size 1` for one independent producer sending single
messages, or a larger value to send groups with `SendMessagesAsync`. In either
case `--concurrency` controls the number of consumers sharing one PeekLock
receiver by default. `--prefetch` sets the SDK buffer size **per receiver**
(default 0).

```sh
PREFETCH=64 BATCH_SIZE=16 MAX_IN_FLIGHT=64 CONCURRENCY=32 \
  WARMUP=5000 MESSAGES=500000 bash bench/run-compare.sh
```

The producer reserves space for each batch before sending. `--max-in-flight`
(default 256) bounds outstanding messages and must fit a whole batch. Keep
batches within the broker's encoded size limit. Latency starts just before the
send, excludes waiting for space and ends after individual completion.
Throughput includes draining all outstanding messages. A failed operation,
unknown ID or duplicate delivery aborts the pipeline run. Use a fresh queue
before retrying.

### Independent AMQP connections

In pipeline mode `--sender-connections` (default 1) creates one producer per
client. `--receiver-connections 0` shares the first producer's client. A positive
value creates that many dedicated clients, each with one receiver. Consumers
are assigned round-robin; the total concurrency must be at least the receiver
count. The in-flight limit applies across all senders. Use enough batches to
exercise every producer, since connections open on first use.

```sh
SENDER_CONNECTIONS=1 RECEIVER_CONNECTIONS=4 CONCURRENCY=32 \
  PREFETCH=16 BATCH_SIZE=16 MAX_IN_FLIGHT=64 \
  WARMUP=5000 MESSAGES=500000 bash bench/run-compare.sh
```

This example uses five connections, eight consumers per receiver and 64
prefetch slots in total. To compare against one shared connection, set
`RECEIVER_CONNECTIONS=0 PREFETCH=64`. Check `completed_by_receiver` in the
JSON report for the distribution of measured deliveries.

### Batched throughput on Apple M1 Max

The native broker (`48e5ed9`, `--opt=2`) completed one million messages in
19.31 seconds with zero errors over macOS ARM64 loopback. The .NET 11 driver
used `Azure.Messaging.ServiceBus` 7.21.0, 5,000 warmups, 256-byte messages,
batches of 16, 32 consumers and at most 64 messages in flight. Latency runs
from batch send through individual PeekLock completion.

| AMQP connections | Completed msg/s | Median latency | p99 latency | Peak broker RSS |
| --- | ---: | ---: | ---: | ---: |
| 1 shared | 44,523 | 0.741 ms | 4.307 ms | 3.50 MiB |
| 1 sender + 4 receivers | 51,798 | 0.602 ms | 4.436 ms | 4.66 MiB |

In a separate sweep of 500,000 messages per configuration, four receiver
connections gave the highest throughput with a total prefetch budget of 64.

| Dedicated receiver connections | Prefetch per receiver | Completed msg/s |
| ---: | ---: | ---: |
| 0 (shared with sender) | 64 | 39,810 |
| 1 | 64 | 39,534 |
| 2 | 32 | 45,617 |
| 4 | 16 | 50,652 |
| 8 | 8 | 42,840 |
| 16 | 4 | 31,484 |

With four receivers, raising prefetch to 64 per receiver reduced throughput
to 40,800 msg/s. Using two or four senders at prefetch 16 yielded 49,984 and
49,177 msg/s respectively. These are single runs on one machine.

### Docker Desktop on Apple M1 Max

For the v0.2.0 `scratch` build, Docker Desktop reported 5.11 MB on Linux
ARM64 versus 51.4 MB for the previous distroless image. The new filesystem
layer was 3.40 MB. Sizes vary by architecture and Docker storage backend.

Both images below passed all ten SDK suites with a read-only root filesystem
and configuration, all Linux capabilities dropped and `no-new-privileges`.
After a restart, each completed 100,000 messages with zero errors and
returned healthy from `/health`.

| Linux image | Completed msg/s | p99 latency |
| --- | ---: | ---: |
| ARM64 | 13,760 | 7.20 ms |
| AMD64 (emulated) | 13,230 | 9.88 ms |

These runs include host port forwarding. The .NET 11 client sent 256-byte
messages in batches of 16 after 1,000 warmups. Four receiver connections
shared 32 consumers with prefetch 16 per receiver, 64 messages in flight
and individual PeekLock completion. Native x86-64 performance may differ.

## Linux/macOS comparison

Install the pinned Blood toolchain from [blood-toolchain.md](blood-toolchain.md), the .NET 11 SDK, Python 3 and Native AOT prerequisites. Publish ServiceBus Lite Native AOT from its own checkout and set its absolute executable path and actual source revision/flags. For example, using a suitable runtime identifier:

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

- **Machine**: MacBook Pro (`MacBookPro18,4`), Apple M1 Max (10 cores), 64 GiB RAM, macOS 27.4 (ARM64), `.NET SDK 11.0.101`, `blood 0.0.25`
- **Workload**: 5 startup runs, 50 warmups, 500 measured send/PeekLock receive/complete operations, 256-byte payloads, queue `orders`, 0 errors on both brokers
- **Revisions**: ServiceBlood `--opt=3 --lto=full` (commit `188b52d`) vs ServiceBus Lite Native AOT (commit `e77a7c0`)

| Metric | ServiceBlood (`--opt=3 --lto=full`) | ServiceBus Lite (Native AOT) |
| --- | ---: | ---: |
| Executable size | `1,345,099` B (1.28 MiB) | `24,240,992` B (23.1 MiB)* |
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

## Verified Homelab LXC measurements (Linux x86-64, native binary)

Native Linux x86-64 benchmark on Proxmox LXC (no `.NET` SDK installed on this host, so throughput uses a raw Python AMQP 1.0 peer over loopback with `TCP_NODELAY`, excluding `.NET` SDK overhead):

- **Machine**: Proxmox LXC (`Debian GNU/Linux 13 trixie`, kernel `7.0.14-30-pve x86_64`), AMD Ryzen 7 H 255 w/ Radeon 780M Graphics (6 online vCPUs of 16 host threads), 32 GiB RAM (`memory.max=max`), `blood 0.0.25`
- **Binary**: ServiceBlood `--opt=3 --lto=full` (commit `01911f9`), `1,550,744` B (`1.48 MiB`), linked only against `libc.so.6`
- **Cold startup to `READY`** (5 runs, `/proc/<pid>/status` `VmRSS`):
  - Startup median: **`0.820 ms`** (range `0.660–1.158 ms`)
  - Idle `VmRSS` median: **`3,008 KiB` (`2.94 MiB`)** (range `2,880–3,052 KiB`)
- **Raw AMQP 1.0 single-connection throughput** (SASL `ANONYMOUS`, queue `orders`, 50 warmups + 500 measured, 256-byte payloads, 0 errors; **not** directly comparable to the `.NET` SDK numbers):

| Mode | Concurrency | Throughput | p50 / p95 / p99 | Peak `VmRSS` | Errors |
| --- | ---: | ---: | ---: | ---: | ---: |
| `PeekLock + Complete` | `1` | `29,487.8 msg/s` | `0.031 / 0.044 / 0.054 ms` | `3,456 KiB` (`3.38 MiB`) | `0` |
| `ReceiveAndDelete` | `1` | `35,906.4 msg/s` | `0.026 / 0.033 / 0.043 ms` | `3,504 KiB` (`3.42 MiB`) | `0` |

## Verified Windows measurements (Windows 11 x86-64)

- **Machine**: Windows 11 Pro (`Build 26300`, x86-64), 13th Gen Intel Core i7-13700KF (16 cores / 24 threads), 64 GiB RAM, `.NET SDK 11.0.101`, Docker Desktop `29.10.2` (WSL2 backend)
- **Workload**: Official `Azure.Messaging.ServiceBus` **7.21.0** driver (`bench/BrokerBench.csproj`), 50 warmups, 500 measured send/PeekLock receive/complete operations, 256-byte payloads, queue `orders`, 0 errors

### ServiceBlood (previous distroless Linux x86-64 container over Docker Desktop WSL2)

Blood `v0.0.25` Windows native builds are experimental, so ServiceBlood was measured on Windows using the repo's `gcr.io/distroless/base-debian13:nonroot` container (`40.5 MB` image) with host-to-WSL2 TCP port forwarding (`127.0.0.1:25673 -> container:5672`), which adds ~0.6–0.8 ms per-roundtrip proxy latency compared to native localhost:

| Metric | Value |
| --- | ---: |
| Container image size | `40.5 MB` (`gcr.io/distroless/base-debian13:nonroot`) |
| Container memory (`docker stats` idle / loaded) | `3.379 MiB` / `3.371 MiB` |
| `/health` endpoint (`127.0.0.1:5300/health`) | `{"status":"healthy"}` |
| `c=1` throughput | `999.936 msg/s` (`0.956 / 1.255 / 1.492 ms` p50/p95/p99) |
| `c=4` throughput | `3,385.735 msg/s` (`1.112 / 1.542 / 2.130 ms` p50/p95/p99) |
| Errors | `0` |

### ServiceBus Lite native Windows baseline

The checked-in [JSON report](../bench/lite-baseline.json) and [complete output](../bench/lite-baseline.md) are a native Windows ServiceBus Lite observation on the same machine from revision `1ad76bf567b25825790ba744ba364af850272250`. It used the existing Release published `ServiceBusLite.Tool.exe`; its AOT status was not verified, so this is **not** a Native AOT comparison. Five readiness samples were 599.853, 557.130, 549.481, 549.733 and 555.855 ms (median `555.855 ms`); idle working sets were 60064, 59036, 58964, 59316 and 59264 KiB (`~57.9 MiB` median). The measured results were:

| Concurrency | Completed | Errors | msg/s | p50 ms | p95 ms | p99 ms | Peak KiB |
|---:|---:|---:|---:|---:|---:|---:|---:|
| 1 | 500 | 0 | 2409.257 | 0.387 | 0.540 | 0.746 | 71324 |
| 4 | 500 | 0 | 8096.550 | 0.441 | 0.582 | 2.625 | 78856 |

Both load phases followed 50 warm-ups. The launched process exited after the run.
