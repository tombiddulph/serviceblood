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

</div>

ServiceBlood is a standalone, native-binary Azure Service Bus emulator written in [Blood](https://blood-lang.org/) (`v0.0.25`) with full Tier 1 + Tier 2 AMQP 1.0 parity verified on every commit against the unmodified official `Azure.Messaging.ServiceBus` (`7.21.0`) `.NET` SDK. It sustains **13,594 msg/s** (c=4), idles at **~2–3 MiB RAM**, and cold-starts in **0.82 ms on Linux** — no SQL Server, JVM, or multi-hundred-MB runtime stack required.

> Independent side project, separate from [ServiceBus Lite](https://github.com/tombiddulph/servicebus-lite) and unaffiliated with Microsoft.

## 30-Second Quickstart

### Prebuilt native binary (`v0.1.0`)

Download the archive for your platform from the [`v0.1.0` release](https://github.com/tombiddulph/serviceblood/releases/tag/v0.1.0), verify its checksum against `SHA256SUMS.txt`, and run:

```sh
version=0.1.0
target=linux-x86_64 # or linux-arm64, macos-arm64
base="https://github.com/tombiddulph/serviceblood/releases/download/v${version}"
archive="serviceblood-${version}-${target}.tar.gz"

curl -fLO "$base/$archive"
curl -fLO "$base/SHA256SUMS.txt"
grep "  ${archive}$" SHA256SUMS.txt | sha256sum -c - # macOS: shasum -a 256 -c -
tar -xzf "$archive"
SB_HOST=127.0.0.1 SB_PORT=5672 ./serviceblood
```

| Target | Archive | Size |
| --- | --- | ---: |
| macOS ARM64 | `serviceblood-0.1.0-macos-arm64.tar.gz` | 637 KiB |
| Linux ARM64 | `serviceblood-0.1.0-linux-arm64.tar.gz` | 711 KiB |
| Linux x86-64 | `serviceblood-0.1.0-linux-x86_64.tar.gz` | 712 KiB |

Checksums for all three archives are published in `SHA256SUMS.txt`. On macOS, run `xattr -d com.apple.quarantine ./serviceblood` if Gatekeeper blocks the unsigned binary after verification. See [Native binaries](docs/native-binaries.md) for `SB_QUEUE`, `SB_CONFIG_PATH`, and ephemeral port options.

### Docker (`40.5 MB` non-root distroless image)

With an official emulator `Config.json` in the current directory:

```sh
docker compose up --build
curl -f http://127.0.0.1:5300/health
```

Both AMQP (`5672`) and health (`5300`) ports bind to loopback by default (`127.0.0.1`). The runtime image is `gcr.io/distroless/base-debian13:nonroot` with no shell or extra runtime dependencies.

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
- **Windows 11 x86-64 (distroless container over Docker Desktop WSL2):** `40.5 MB` image (`gcr.io/distroless/base-debian13:nonroot`), **`3.379 MiB` idle / `3.371 MiB` loaded RAM**, `999.936 msg/s` (`c=1`) and `3,385.735 msg/s` (`c=4`) with the official `.NET` SDK (`0` errors; includes host-to-WSL2 TCP proxy overhead).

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

Install .NET 8 or later and the native build prerequisites in [Blood toolchain](docs/blood-toolchain.md), then from a clean checkout:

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
