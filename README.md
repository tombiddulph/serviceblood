# ServiceBlood

A compact, native-binary Azure Service Bus emulator written in [Blood](https://blood-lang.org/), implementing AMQP 1.0 and HTTP health endpoints with full Tier 1 + Tier 2 parity verified against the unmodified official `Azure.Messaging.ServiceBus` .NET SDK (**7.21.0**).

**Status: Tier 1 + Tier 2 parity verified in CI.** All 10 official `.NET` SDK suites (`core`, `batch`, `topics`, `management`, `ttl`, `dedup`, `forward`, `sessions`, `transactions`, `health`) run against a fresh ServiceBlood broker on every push and pull request. Native release archives (`linux-x86_64`, `linux-arm64`, `macos-arm64`) and a non-root distroless container image are included. This is an independent side project, separate from [ServiceBus Lite](https://github.com/tombiddulph/servicebus-lite) and unaffiliated with Microsoft.

For the pinned compiler, setup and test instructions, see [Blood toolchain](docs/blood-toolchain.md).

## Verified feature set

- **Core AMQP 1.0 queues & settlement (`core`)**: PeekLock, ReceiveAndDelete, Complete, Abandon, Defer, DeadLetter, delivery counts, lock expiry, stale-token rejection, and bounded model checking (`queue_model_test.blood`, `sessions_model_test.blood`).
- **Batching (`batch`)**: AMQP batch envelopes and multi-message transfers.
- **Topics, subscriptions & filters (`topics`)**: Topic fan-out, subscription isolation, True/False/Correlation/SQL rule evaluation, and SQL actions.
- **Management (`management`)**: `$management` request/response operations (peek, receive deferred, schedule/cancel, renew lock, update disposition).
- **TTL & dead-lettering (`ttl`)**: Message expiration and dead-letter queue routing (`/$deadletterqueue`).
- **Duplicate detection (`dedup`)**: History time windows keyed by message ID.
- **Entity forwarding (`forward`)**: `ForwardTo` and `ForwardDeadLetteredMessagesTo` chaining.
- **Sessions (`sessions`)**: Session-enabled queues/subscriptions with exclusive locking, session state, and ordered delivery.
- **Local transactions (`transactions`)**: Coordinator attach, declare, transactional send/disposition, discharge (commit/rollback).
- **HTTP health & emulator config (`health`)**: `Config.json` compatibility (`UserConfig.Namespaces`, queues, topics, subscriptions, rules) and `/health` endpoint on `SB_HEALTH_PORT`.
- **Native binaries & containers**: Standalone optimized binaries (`--opt=3 --lto=full`, ~1.28 MB on macOS ARM64) and a non-root distroless `Dockerfile` / `docker-compose.yml`.

## Benchmarks

On Apple M1 Max (macOS ARM64), side-by-side against **ServiceBus Lite (Native AOT)** using the official `.NET` SDK (`50` warmups, `500` messages, `256`-byte payloads, `0` errors on both):

| Metric | ServiceBlood (`--opt=3 --lto=full`) | ServiceBus Lite (Native AOT) |
| --- | ---: | ---: |
| Executable size | 1.28 MB (`1,345,099` B) | 23.1 MB (`24,240,992` B)* |
| Startup median | 45.956 ms | 72.974 ms |
| Idle RSS | 2.06 MiB (`2,112` KiB) | 37.78 MiB (`38,688` KiB) |
| Loaded peak RSS | 3.06 MiB (`3,136` KiB) | 40.23 MiB (`41,200` KiB) |
| Throughput (`c=1`) | 2,755.024 msg/s (p50 0.290 ms) | 2,113.512 msg/s (p50 0.356 ms) |
| Throughput (`c=4`) | 13,594.197 msg/s (p50 0.278 ms) | 9,689.998 msg/s (p50 0.365 ms) |

\*Excludes accompanying `libe_sqlite3.dylib`. See [docs/benchmarks.md](docs/benchmarks.md) for full methodology, percentiles, commit SHAs, and hardware details.

## Reproduce locally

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

Both runners build a fresh broker, bind ephemeral loopback ports, wait up to
15 seconds for readiness, run the official `.NET` client (`Azure.Messaging.ServiceBus`
**7.21.0**), and stop the broker on exit.

### Native binaries & container

See [Native binaries](docs/native-binaries.md) for prebuilt release archives
(`linux-x86_64`, `linux-arm64`, `macos-arm64`), SHA-256 verification, and
`Dockerfile` / `docker-compose.yml` usage.

## Documentation

- [Blood toolchain](docs/blood-toolchain.md)
- [Native binaries](docs/native-binaries.md)
- [Emulator `Config.json` format](docs/config-format.md)
- [Benchmarks](docs/benchmarks.md)
- [AMQP 1.0 links & settlement](docs/amqp-links.md)
- [Simulated local auth (`$cbs` & SASL)](docs/simulated-auth.md)
- [Bounded model checking](docs/queue-model-checking.md)
- [Lifecycle comparison](docs/lifecycle-comparison.md)
- [Protocol requirements](docs/protocol-requirements.md)

## Scope and safety

For local development and testing with synthetic data only. The broker is
plaintext and loopback-only by default (`SB_CONTAINER_BIND=true` is required for
non-loopback binds), with simulated SASL/CBS authentication and dummy
credentials; it does not validate tokens or provide TLS and must not be exposed
to untrusted clients. It is in-memory only and is not a production Azure Service
Bus replacement. Keep real connection strings, raw traffic captures and private
infrastructure details out of issues, logs and fixtures.

`blood-lint.json` suppresses the compiler's `unwired_export` rule: this package
exports a reusable library and test helpers alongside its executable, so that
executable-reachability rule flags library APIs and test helpers as unused.

Protocol references: [OASIS AMQP 1.0](https://www.oasis-open.org/standard/amqp/) and [Microsoft's Service Bus AMQP guide](https://learn.microsoft.com/azure/service-bus-messaging/service-bus-amqp-protocol-guide).

## License

Licensed under the [MIT License](LICENSE).
