# ServiceBlood architecture

The native broker handles AMQP traffic, queue state and an optional HTTP
health endpoint in one process. It loads the [entity configuration](config-format.md)
at startup. Messages, locks and session state live in memory.

```mermaid
flowchart TD
    client["AMQP 1.0 client"] -->|TCP| broker["Broker"]
    probe["Health probe"] -->|HTTP GET| health["Health listener"]
    config["Config.json"] --> parser["Configuration parser"]
    parser --> registry["Entity registry"]
    broker --> protocol["Transport, authentication and links"]
    protocol --> codec["AMQP codec"]
    broker --> operations["Management, transactions and batches"]
    operations --> codec
    broker --> registry
    registry --> queue["Queues, locks and dead letters"]
    registry --> sessions["Sessions"]
    registry --> filters["Topic filters and actions"]
```

## Source map

| Module | Responsibility |
| --- | --- |
| [broker.blood](../broker.blood) | Entry point `serviceblood.broker.main`, TCP listener and dispatch |
| [http_health.blood](../http_health.blood) | HTTP `/health` endpoint on `SB_HEALTH_PORT` |
| [config.blood](../config.blood) | Bounded JSON parsing, ISO 8601 durations and entity validation |
| [amqp_codec.blood](../amqp_codec.blood) | Primitive and composite AMQP values |
| [amqp_transport.blood](../amqp_transport.blood) | Protocol header, frames, connections and sessions |
| [amqp_auth.blood](../amqp_auth.blood) | [Simulated SASL and CBS authentication](simulated-auth.md) |
| [amqp_links.blood](../amqp_links.blood) | [Link credit, transfers and settlement](amqp-links.md) |
| [amqp_management.blood](../amqp_management.blood) | `$management` requests and responses |
| [amqp_txn.blood](../amqp_txn.blood) | Transaction coordinator, declare and discharge |
| [amqp_batch.blood](../amqp_batch.blood) | Service Bus batch envelopes (`0x80013700`) |
| [registry.blood](../registry.blood) | Entity topology, topic routing, dead-letter addresses and forwarding |
| [queue.blood](../queue.blood) | PeekLock, expiry, duplicate detection and dead-lettering |
| [sessions.blood](../sessions.blood) | Exclusive session leases and state |
| [filters.blood](../filters.blood) | Correlation and SQL rule filters and actions |

## Model checking

Blood's `verify` package explores bounded models and replays transitions against
the implementation with `std.sys.Clock.Test`. The results apply within the
model bounds. See [queue bounds and regression traces](queue-model-checking.md).

| Model | States | Edges | Properties checked |
| --- | ---: | ---: | --- |
| [Queue](../queue_model_test.blood) | 2,211 | 18,152 | Exclusive lock ownership, stale-token rejection, permanent completion and exclusive state membership |
| [Sessions](../sessions_model_test.blood) | 5,053 | 41,266 | Exclusive session locks and stale-token rejection for renewal, release and state updates |

`blood-lint.json` suppresses `unwired_export` because the package also exports
library APIs and test helpers that the executable does not call.

Protocol references: [OASIS AMQP 1.0](https://www.oasis-open.org/standard/amqp/)
and [Microsoft's Service Bus AMQP guide](https://learn.microsoft.com/azure/service-bus-messaging/service-bus-amqp-protocol-guide).
