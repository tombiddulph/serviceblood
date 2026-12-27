# .NET black-box scenario

Requires .NET 8 SDK or later and a pre-created, empty queue. Run `dotnet run --project tests/dotnet-client/Scenario.csproj`. The program uses a fixed dummy SAS key, plaintext AMQP TCP and an overall deadline. It accepts only `127.0.0.1` and `localhost` as hosts. Do not point it at a shared or populated queue.

| Environment variable | Default | Meaning |
| --- | --- | --- |
| `SB_HOST` | `127.0.0.1` | Loopback host only |
| `SB_PORT` | `5672` | AMQP port |
| `SB_QUEUE` | `orders` | Pre-created empty queue |
| `SB_LOCK_SECONDS` | `5` | Maximum configured queue lock in seconds (1–120) |

Configure the queue lock to match `SB_LOCK_SECONDS`. The scenario checks the first binary message and its ID, completes it, waits until its reported lock expiry plus one second, and attempts a three-second receive. It then sends another binary message, checks its ID, body and delivery count of 1, abandons it, and checks that the redelivery has the same ID and body and delivery count 2. It completes that delivery and checks again for an unexpected message. The client uses unique IDs but intentionally fails on any unexpected message; this is why the queue must be empty. The deadline and individual receives are bounded. These cases do not prove that an uncompleted delivery expires and redelivers.

For a local ServiceBus Lite checkout, build its tool and use a fresh in-memory instance with a config like:

```json
{"UserConfig":{"Namespaces":[{"Name":"sbemulatorns","Queues":[{"Name":"orders","Properties":{"LockDuration":"PT5S"}}]}]}}
```

Set `SERVICEBUSLITE_CONFIG_PATH` to that file and `SERVICEBUSLITE_AMQP_PORT` and `SERVICEBUSLITE_ADMIN_PORT` to available loopback ports before starting the tool. Set `SB_PORT` to the AMQP port, run the scenario, and stop the tool afterwards. ServiceBus Lite is an independent baseline, not part of this project.
