# ServiceBus Blood

Can a small broker written in [Blood](https://blood-lang.org/) handle a message from an unmodified Azure Service Bus client? This experiment starts with one in-memory queue and a clock we can advance in tests.

**Status: experimental local MVP.** The official .NET client scenario exercises a runnable Blood broker with an in-memory queue. This is an independent side project, separate from [ServiceBus Lite](https://github.com/tombiddulph/servicebus-lite) and unaffiliated with Microsoft.

For the pinned compiler, setup and test instructions, see [Blood toolchain](docs/blood-toolchain.md).

## Reproduce the round trip

Install .NET 8 or later and the native build prerequisites in [Blood toolchain](docs/blood-toolchain.md), then from a clean checkout:

```sh
./scripts/install-blood.sh
export PATH="$PWD/.blood/toolchain/0.0.25:$PATH"
blood pkg fetch
blood check --frozen
blood test --frozen
blood lint
./scripts/run-dotnet-roundtrip.sh
```

The runner builds a fresh broker, binds an ephemeral loopback port, waits up to
15 seconds for readiness, runs the client and stops the broker on exit. The
scenario uses `Azure.Messaging.ServiceBus` **7.21.0**. Tested locally on macOS
ARM64 with Blood **0.0.25 (store vintage #e480e909)** and .NET SDK **11.0.101**
targeting .NET 8; CI is configured with the .NET 8 SDK on Ubuntu.

The scenario closes the receiver after its empty, timed-out check and uses a new
receiver for the abandonment case. This avoids leftover AMQP credit from the
timed-out receive releasing a subsequent delivery before that case starts.

### What the scenario checks

1. Start the broker on loopback with an empty `orders` queue.
2. Send a message using the official .NET client over AMQP 1.0.
3. Receive it under a lock, verify the payload and complete it.
4. Wait beyond the lock duration and check that the message stays gone.
5. Send another binary message, abandon its first delivery, verify redelivery
   count 2, and complete it.

Queue-level tests also cover expired and stale locks; the client scenario does
not independently exercise expiry redelivery or stale settlement.

## Roadmap

Follow the [milestones](../../milestones) and [open issues](../../issues) for the work and acceptance criteria. The first demonstration excludes persistence, topics, sessions and management APIs. Compatibility claims will be limited to tested scenarios and client versions.

## Scope and safety

For local experiments with synthetic data only. The broker is plaintext and
loopback-only, with simulated SASL/CBS authentication and dummy credentials; it
does not validate tokens and must not be exposed to untrusted clients. It
provides one in-memory queue (`orders` by default) and bounded single-frame
transfers, with no persistence, topics, Service Bus sessions, transactions or
management APIs. It is not an Azure Service Bus replacement. Keep real
connection strings, raw traffic captures and private infrastructure details
out of issues, logs and fixtures.

`blood-lint.json` suppresses the compiler's `unwired_export` rule: this package
exports a reusable library and test helpers alongside its executable, so that
executable-reachability rule flags library APIs and test helpers as unused.

Protocol references: [OASIS AMQP 1.0](https://www.oasis-open.org/standard/amqp/) and [Microsoft's Service Bus AMQP guide](https://learn.microsoft.com/azure/service-bus-messaging/service-bus-amqp-protocol-guide).
