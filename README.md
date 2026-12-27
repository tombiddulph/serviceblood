# ServiceBus Blood

Can a small broker written in [Blood](https://blood-lang.org/) handle a message from an unmodified Azure Service Bus client? This experiment starts with one in-memory queue and a clock we can advance in tests.

**Status: planning.** There is no runnable broker yet. This is an independent side project, separate from [ServiceBus Lite](https://github.com/tombiddulph/servicebus-lite) and unaffiliated with Microsoft.

For the pinned compiler, setup and test instructions, see [Blood toolchain](docs/blood-toolchain.md).

## First demonstration

1. Start the broker on loopback with an empty `orders` queue.
2. Send a message using the official .NET client over AMQP 1.0.
3. Receive it under a lock, verify the payload and complete it.
4. Advance beyond the lock duration and check that the message stays gone.

One important failure case: Alice receives a message, her lock expires, and Bob receives it again. Alice's late completion must leave Bob's delivery intact. We'll explore small models of cases like this and replay them against the queue implementation.

## Roadmap

Follow the [milestones](../../milestones) and [open issues](../../issues) for the work and acceptance criteria. The first demonstration excludes persistence, topics, sessions and management APIs. Compatibility claims will be limited to tested scenarios and client versions.

## Scope and safety

For local experiments with synthetic data only. Use loopback endpoints and dummy credentials. Keep real connection strings, raw traffic captures and private infrastructure details out of issues, logs and fixtures.

Protocol references: [OASIS AMQP 1.0](https://www.oasis-open.org/standard/amqp/) and [Microsoft's Service Bus AMQP guide](https://learn.microsoft.com/azure/service-bus-messaging/service-bus-amqp-protocol-guide).
