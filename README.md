<div align="center">

# ServiceBlood

**A tiny, native-binary Azure Service Bus emulator written in [Blood](https://blood-lang.org/).**

[![CI](https://github.com/tombiddulph/serviceblood/actions/workflows/ci.yml/badge.svg)](https://github.com/tombiddulph/serviceblood/actions/workflows/ci.yml)
[![Release](https://img.shields.io/github/v/release/tombiddulph/serviceblood)](https://github.com/tombiddulph/serviceblood/releases/latest)
[![License](https://img.shields.io/github/license/tombiddulph/serviceblood)](LICENSE)
![10/10 .NET SDK Parity](https://img.shields.io/badge/.NET_SDK_Parity-10%2F10_Suites-brightgreen)
![1.28 MB Native Binary](https://img.shields.io/badge/Native_Binary-1.28_MB-blue)
![2 MiB Idle RAM](https://img.shields.io/badge/Idle_RAM-2_MiB-blue)
![0 External Runtime Deps](https://img.shields.io/badge/Runtime_Deps-0-informational)
[![BloodPkg](https://bloodpkg.org/badge/tombiddulph/serviceblood.svg)](https://bloodpkg.org/pkg/tombiddulph/serviceblood/)

</div>

ServiceBlood is a standalone, native-binary Azure Service Bus emulator written in [Blood](https://blood-lang.org/) (`v0.0.25`) with full Tier 1 + Tier 2 AMQP 1.0 parity verified on every commit against the unmodified official `Azure.Messaging.ServiceBus` (`7.21.0`) `.NET` SDK. It averaged **[51,798 completed messages/s](#batched-throughput-on-apple-m1-max)** in a million-message loopback test, idles at **~2–3 MiB RAM**, and cold-starts in **0.82 ms on Linux** — no SQL Server, JVM, or multi-hundred-MB runtime stack required.

> Independent side project, separate from [ServiceBus Lite](https://github.com/tombiddulph/servicebus-lite) and unaffiliated with Microsoft.

See the [v0.2.0 release notes](docs/releases/v0.2.0.md) for the smaller Docker image, local Aspire sample and new benchmark options.

## 30-Second Quickstart

### Prebuilt native binary

Choose a version from the [published releases](https://github.com/tombiddulph/serviceblood/releases/latest). Run this in an empty directory and set `target` for your machine.
The v0.2.0 examples include macOS ARM64. Subsequent releases target Linux;
macOS builds are available [on demand](docs/native-binaries.md).

```sh
(
set -e
version=0.2.0
target=linux-x86_64 # or linux-arm64, macos-arm64
base="https://github.com/tombiddulph/serviceblood/releases/download/v${version}"
archive="serviceblood-${version}-${target}.tar.gz"

curl -fLO "$base/$archive"
curl -fLO "$base/SHA256SUMS.txt"
if command -v sha256sum >/dev/null; then
  grep -F "  $archive" SHA256SUMS.txt | sha256sum -c -
else
  grep -F "  $archive" SHA256SUMS.txt | shasum -a 256 -c -
fi
tar -xzf "$archive"
SB_HOST=127.0.0.1 SB_PORT=5672 ./serviceblood
)
```

| Target | Archive | Size |
| --- | --- | ---: |
| macOS ARM64 | `serviceblood-0.2.0-macos-arm64.tar.gz` | 641 KiB |
| Linux ARM64 | `serviceblood-0.2.0-linux-arm64.tar.gz` | 716 KiB |
| Linux x86-64 | `serviceblood-0.2.0-linux-x86_64.tar.gz` | 717 KiB |

Checksums for all three archives are published in `SHA256SUMS.txt`. On macOS, run `xattr -d com.apple.quarantine ./serviceblood` if Gatekeeper blocks the unsigned binary after verification. See [Native binaries](docs/native-binaries.md) for `SB_QUEUE`, `SB_CONFIG_PATH`, and ephemeral port options.

### Local Aspire demo

With the .NET 11 SDK and native build tools installed, run this from the repository root:

```sh
bash samples/aspire/run.sh
```

The script installs the pinned Blood compiler if needed, builds `.blood/serviceblood`
from this checkout, then starts the [Aspire AppHost](samples/aspire/AppHost/AppHost.cs).
Aspire assigns local ports and waits for `/health` before starting both .NET apps.
No Docker or Azure account is required.

Open the dashboard login link printed in the terminal. In **Console logs**, compare
`sender` and `receiver` message IDs. The sender posts to `orders` every five seconds;
the receiver logs each message after completing it. Press Ctrl+C to stop the demo.
To reuse the binary, run `dotnet run --project samples/aspire/AppHost`.

### Docker (non-root `scratch` image)

See [container builds and verification](docs/containers.md) for the Linux
AMD64 and ARM64 image workflow. The v0.2.0 release uses the source build below.

From a fresh checkout, start the broker with the bundled `orders` queue:

```sh
docker compose up --build -d
curl --retry 5 --retry-connrefused -f http://127.0.0.1:5300/health
```

Try the [SDK example](#connect-with-the-official-net-sdk) below or run
`dotnet run --project tests/dotnet-client/Scenario.csproj` with the .NET 11
SDK against the fresh queue. Run `docker compose down` when finished.
To use a custom [configuration](docs/config-format.md), start with
`SERVICEBLOOD_CONFIG=/absolute/path/to/Config.json docker compose up --build -d`.

Compose publishes AMQP (`5672`)
and health (`5300`) on loopback (`127.0.0.1`).
The `scratch` image runs as `65532:65532` and contains the broker, Linux loader,
glibc and license files. On Linux ARM64, Docker Desktop reported **5.11 MB**
for this image versus **51.4 MB** for the previous distroless build on the
same machine (`docker image ls`). The new filesystem layer was **3.40 MB**
(`docker history`). Sizes vary by architecture and Docker storage backend.

#### Docker verification

Both images passed all 10 .NET SDK parity suites with a read-only root
filesystem, a read-only configuration mount, all Linux capabilities dropped
and `no-new-privileges` enabled. After a restart, each container completed
100,000 messages with zero errors and returned healthy from `/health`.

| Linux image | SDK suites | Completed msg/s | p99 latency |
|---|---:|---:|---:|
| ARM64 | 10/10 | 13,760 | 7.20 ms |
| AMD64 (emulated) | 10/10 | 13,230 | 9.88 ms |

These single runs used Docker Desktop on an Apple M1 Max and include host
port forwarding. The .NET 11 client sent 256-byte messages in batches of 16
after 1,000 warmups. Four receiver connections shared 32 consumers, with
prefetch 16 per receiver, 64 messages in flight and individual PeekLock
completion. The AMD64 run verifies compatibility under emulation; native
x86-64 performance may differ.

### Connect with the official `.NET` SDK

```csharp
using Azure.Messaging.ServiceBus;

const string connectionString =
    "Endpoint=sb://127.0.0.1:5672;" +
    "SharedAccessKeyName=RootManageSharedAccessKey;" +
    "SharedAccessKey=SAS_KEY_VALUE;" +
    "UseDevelopmentEmulator=true;";

await using var client = new ServiceBusClient(connectionString);
await using var sender = client.CreateSender("orders");
await sender.SendMessageAsync(new ServiceBusMessage("hello serviceblood"));

await using var receiver = client.CreateReceiver("orders");
var message = await receiver.ReceiveMessageAsync();
await receiver.CompleteMessageAsync(message);
```

## Feature Parity & Formal Verification

All 10 official `.NET` SDK parity suites (`Azure.Messaging.ServiceBus` **7.21.0**) run against a fresh ServiceBlood broker on every push and pull request via [`.github/workflows/ci.yml`](.github/workflows/ci.yml).

| Suite | Coverage | CI |
| --- | --- | :---: |
| `core` | PeekLock, ReceiveAndDelete, Complete, Abandon, Defer, DeadLetter, delivery counts, lock expiry, stale-token rejection | Pass |
| `batch` | AMQP batch envelopes (`0x80013700`) and multi-message transfers | Pass |
| `topics` | Topic fan-out, subscription isolation, True/False/Correlation/SQL rule filters, and SQL rule actions | Pass |
| `management` | `$management` request/response (peek, receive deferred, schedule/cancel, renew lock, update disposition) | Pass |
| `ttl` | Message expiration and dead-letter queue routing (`/$deadletterqueue`) | Pass |
| `dedup` | Duplicate detection history windows keyed by message ID | Pass |
| `forward` | `ForwardTo` and `ForwardDeadLetteredMessagesTo` entity chaining (bounded hops) | Pass |
| `sessions` | Session-enabled queues/subscriptions with exclusive locking, session state, and ordered delivery | Pass |
| `transactions` | Local transactions: coordinator attach, declare, transactional send/disposition, discharge (commit/rollback) | Pass |
| `health` | `Config.json` compatibility (`UserConfig.Namespaces`, queues, topics, subscriptions, rules) and `/health` on `SB_HEALTH_PORT` | Pass |

### Exhaustive Bounded Model Proofs (`verify`)

Core state machines are exhaustively model-checked with Blood's first-party `verify` package and replayed step-by-step against the real implementation under `std.sys.Clock.Test`:

| Model Test | Reachable States | Explored Edges | Verdict | Key Invariants |
| --- | ---: | ---: | :---: | --- |
| [`queue_model_test.blood`](queue_model_test.blood) | 2,211 | 18,152 | `Proof.Proved` | Exclusive lock ownership, stale-token rejection/non-mutation, completion permanence, exclusive state membership |
| [`sessions_model_test.blood`](sessions_model_test.blood) | 5,053 | 41,266 | `Proof.Proved` | Exclusive session lock ownership, stale session lock token rejection (renew/release/set_state) |

See [Bounded model checking](docs/queue-model-checking.md) for bounds, counterexample regression traces, and unexplored scope.

## Performance & Footprint

### Batched throughput on Apple M1 Max

ServiceBlood completed **1,000,000 messages in 19.31 seconds with zero errors**
using one sender connection and four dedicated receiver connections. That was
**16.3% faster** than sharing a single connection in the same workload.

| AMQP connections | Completed msg/s | Median latency | p99 latency | Peak broker RSS |
|---|---:|---:|---:|---:|
| 1 shared | 44,523 | 0.741 ms | 4.307 ms | 3.50 MiB |
| 1 sender + 4 receivers | **51,798** | **0.602 ms** | 4.436 ms | 4.66 MiB |

Both runs used the native broker (`48e5ed9`, `--opt=2`) directly over macOS
ARM64 loopback, outside Aspire. The .NET 11 driver used `Azure.Messaging.ServiceBus`
7.21.0, 5,000 warmups, 256-byte messages, batches of 16, 32 concurrent consumers
and at most 64 messages in flight. Each message counted only after PeekLock
receive and individual completion. Latency runs from batch send to completion.

In a separate sweep of 500,000 messages per configuration, four receiver
connections gave the highest throughput. Each configuration shared a total
prefetch budget of 64 across its receivers.

| Dedicated receiver connections | Prefetch per receiver | Completed msg/s |
|---:|---:|---:|
| 0 (shared with sender) | 64 | 39,810 |
| 1 | 64 | 39,534 |
| 2 | 32 | 45,617 |
| **4** | **16** | **50,652** |
| 8 | 8 | 42,840 |
| 16 | 4 | 31,484 |

With four receivers, raising prefetch to 64 **per receiver** reduced throughput
to 40,800 msg/s. Adding a second or fourth sender at prefetch 16 yielded
49,984 and 49,177 msg/s respectively. These are single runs on one machine;
see [benchmark settings](docs/benchmarks.md#independent-amqp-connections)
to test your workload.

### Apple M1 Max (macOS ARM64, official `.NET` SDK)

Side-by-side comparison against **ServiceBus Lite (Native AOT)** using `Azure.Messaging.ServiceBus` **7.21.0** (`50` warmups, `500` measured send/PeekLock receive/complete ops, `256`-byte payloads, queue `orders`, `0` errors on both):

| Metric | ServiceBlood (`--opt=3 --lto=full`) | ServiceBus Lite (Native AOT) |
| --- | ---: | ---: |
| Executable size | **1.28 MB** (`1,345,099` B) | 23.1 MB (`24,240,992` B)* |
| Startup median | **45.956 ms** | 72.974 ms |
| Idle RSS | **2.06 MiB** (`2,112` KiB) | 37.78 MiB (`38,688` KiB) |
| Loaded peak RSS | **3.06 MiB** (`3,136` KiB) | 40.23 MiB (`41,200` KiB) |
| Throughput (`c=1`) | **2,755.024 msg/s** (p50 `0.290 ms`) | 2,113.512 msg/s (p50 `0.356 ms`) |
| Throughput (`c=4`) | **13,594.197 msg/s** (p50 `0.278 ms`) | 9,689.998 msg/s (p50 `0.365 ms`) |
| Latency p99 (`c=4`) | **0.414 ms** | 1.419 ms |

\*Excludes accompanying `libe_sqlite3.dylib`.

### Additional Platform Highlights

- **Linux x86-64 (native Proxmox LXC):** `1.48 MB` (`1,550,744` B) binary linked only to `libc.so.6`, **`0.820 ms` cold startup median** (`0.660–1.158 ms`), **`2.94 MiB` idle `VmRSS`**, and **`29,487.8 msg/s`** (`PeekLock + Complete`) / **`35,906.4 msg/s`** (`ReceiveAndDelete`) against a raw single-connection Python AMQP 1.0 peer over loopback (excludes `.NET` SDK overhead, so not directly comparable to the M1 Max table).
- **Windows 11 x86-64 (previous distroless image over Docker Desktop WSL2):** `40.5 MB` image (`gcr.io/distroless/base-debian13:nonroot`), **`3.379 MiB` idle / `3.371 MiB` loaded RAM**, `999.936 msg/s` (`c=1`) and `3,385.735 msg/s` (`c=4`) with the official `.NET` SDK (`0` errors; includes host-to-WSL2 TCP proxy overhead).

Full methodology, percentiles, commit SHAs, and hardware details are in [docs/benchmarks.md](docs/benchmarks.md).

## Architecture Overview

```mermaid
flowchart TD
    client["Official .NET SDK / AMQP 1.0 Clients"]
    ops["Health Probes (HTTP)"]
    cfgfile["Config.json"]

    subgraph serviceblood["ServiceBlood Native Binary (Blood v0.0.25)"]
        broker["broker.blood (Server Loop & Dispatch)"]
        health["http_health.blood (/health Endpoint)"]
        config["config.blood (Config.json Parser)"]

        subgraph protocol["AMQP 1.0 Protocol Layer"]
            transport["amqp_transport.blood (Framing & Open/Begin)"]
            auth["amqp_auth.blood (Simulated SASL & $cbs)"]
            links["amqp_links.blood (Attach, Flow, Transfer, Disposition)"]
            mgmt["amqp_management.blood ($management RPC)"]
            txn["amqp_txn.blood (Local Transactions)"]
            batch["amqp_batch.blood (Batch Envelopes)"]
        end
        codec["amqp_codec.blood (AMQP Type Codec)"]

        subgraph engine["Messaging Engine"]
            registry["registry.blood (Namespaces, Routing & Forwarding)"]
            queue["queue.blood (Queues, Locks, TTL, Dedup & DLQ)"]
            sessions["sessions.blood (Exclusive Session Locks & State)"]
            filters["filters.blood (Correlation & SQL Rules/Actions)"]
        end
    end

    client -->|"AMQP 1.0 TCP"| broker
    ops -->|"HTTP GET"| health
    cfgfile --> config
    config --> registry
    broker --> transport
    broker --> auth
    broker --> links
    broker --> mgmt
    broker --> txn
    broker --> batch
    protocol --> codec
    broker --> registry
    registry --> queue
    registry --> sessions
    registry --> filters
```

| Module | Responsibility |
| --- | --- |
| [`broker.blood`](broker.blood) | Executable entry point (`serviceblood.broker.main`), TCP listener, session/link dispatch |
| [`http_health.blood`](http_health.blood) | Minimal HTTP `/health` listener on `SB_HEALTH_PORT` |
| [`config.blood`](config.blood) | Bounded `Config.json` parser, ISO-8601 duration parser, entity validation |
| [`amqp_codec.blood`](amqp_codec.blood) | Bounded AMQP 1.0 primitive and composite type encoder/decoder |
| [`amqp_transport.blood`](amqp_transport.blood) | Protocol header, frame framing, `Open`/`Begin`/`End`/`Close` |
| [`amqp_auth.blood`](amqp_auth.blood) | Simulated SASL (`MSSBCBS`, `ANONYMOUS`) and `$cbs` put-token handling |
| [`amqp_links.blood`](amqp_links.blood) | `Attach`, `Flow`, `Transfer`, `Disposition`, `Detach`, message sections |
| [`amqp_management.blood`](amqp_management.blood) | `$management` request/response operations |
| [`amqp_txn.blood`](amqp_txn.blood) | AMQP 1.0 Part 4 transaction coordinator, declare, discharge |
| [`amqp_batch.blood`](amqp_batch.blood) | Azure Service Bus batched-message format (`0x80013700`) |
| [`registry.blood`](registry.blood) | Namespace/entity topology, topic fan-out, DLQ addressing, bounded forwarding |
| [`queue.blood`](queue.blood) | PeekLock state machine, lock expiry, TTL, duplicate detection, DLQ |
| [`sessions.blood`](sessions.blood) | Session-enabled queues/subscriptions, exclusive leases, session state |
| [`filters.blood`](filters.blood) | Bounded Correlation and SQL filter/action evaluator |

## Build & Test from Source

Install the stable .NET 11 SDK and the native build prerequisites in [Blood toolchain](docs/blood-toolchain.md), then from a clean checkout:

```sh
./scripts/install-blood.sh
export PATH="$PWD/.blood/toolchain/0.0.25:$PATH"
blood pkg fetch
blood check --frozen
blood test --frozen
blood lint
./scripts/run-dotnet-roundtrip.sh
./scripts/run-dotnet-parity.sh
```

Both `.NET` runners build a fresh broker, bind ephemeral loopback ports, wait up to 15 seconds for readiness, execute the official `Azure.Messaging.ServiceBus` **7.21.0** client, and stop the broker on exit.

## Documentation

- [Contributing](CONTRIBUTING.md) · [Security and private reporting](SECURITY.md) · [Roadmap](ROADMAP.md)

- [Blood toolchain](docs/blood-toolchain.md) — pinned `v0.0.25` compiler setup, checksums, and capability notes
- [Native binaries](docs/native-binaries.md) — release archives, SHA-256 verification, container & config usage
- [Emulator `Config.json` format](docs/config-format.md) — supported schema, defaults, and parser limits
- [Benchmarks](docs/benchmarks.md) — full methodology, Apple M1 Max, Linux x86-64, and Windows measurements
- [AMQP 1.0 links & settlement](docs/amqp-links.md) — link lifecycle and delivery outcome handling
- [Simulated local auth (`$cbs` & SASL)](docs/simulated-auth.md) — dummy SASL/CBS handshake details
- [Bounded model checking](docs/queue-model-checking.md) — `verify` bounds, invariants, and replay suites
- [Lifecycle comparison](docs/lifecycle-comparison.md) — message lifecycle comparison notes
- [Protocol requirements](docs/protocol-requirements.md) — Service Bus AMQP 1.0 protocol mapping

## Scope & Safety

For **local development and testing with synthetic data only**. The broker is plaintext and loopback-only by default (`SB_CONTAINER_BIND=true` is required for non-loopback binds), with simulated SASL/CBS authentication and dummy credentials; it does not validate tokens or provide TLS and must not be exposed to untrusted clients. State is in-memory only and it is not a production Azure Service Bus replacement. Keep real connection strings, raw traffic captures, and private infrastructure details out of issues, logs, and fixtures.

`blood-lint.json` suppresses the compiler's `unwired_export` rule because this package exports a reusable library and test helpers alongside its executable, so that executable-reachability rule flags library APIs and test helpers as unused.

Protocol references: [OASIS AMQP 1.0](https://www.oasis-open.org/standard/amqp/) and [Microsoft's Service Bus AMQP guide](https://learn.microsoft.com/azure/service-bus-messaging/service-bus-amqp-protocol-guide).

## License

Licensed under the [MIT License](LICENSE).
