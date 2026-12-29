# ServiceBlood

[![CI](https://github.com/tombiddulph/serviceblood/actions/workflows/ci.yml/badge.svg)](https://github.com/tombiddulph/serviceblood/actions/workflows/ci.yml)
[![Release](https://img.shields.io/github/v/release/tombiddulph/serviceblood)](https://github.com/tombiddulph/serviceblood/releases/latest)
[![BloodPkg](https://bloodpkg.org/badge/tombiddulph/serviceblood.svg)](https://bloodpkg.org/pkg/tombiddulph/serviceblood/)

ServiceBlood is a lightweight **Azure Service Bus emulator** for local development
and integration tests. It speaks AMQP 1.0 and runs as a single native process
written in [Blood](https://blood-lang.org/). You can use the official .NET SDK
without an Azure account or a database.

**1.28–1.48 MiB native binary · 2.06–2.94 MiB idle RAM** in [macOS ARM64 and Linux x86-64 benchmarks](docs/benchmarks.md).

## Run with Docker

Start the broker with an empty `orders` queue on AMD64 or ARM64:

```sh
docker run --rm --read-only --cap-drop ALL --security-opt no-new-privileges \
  -p 127.0.0.1:5672:5672 -p 127.0.0.1:5300:5300 \
  ghcr.io/tombiddulph/serviceblood:0.3.0
```

Leave it running. In a second terminal, check that the broker is ready:

```sh
curl -fsS http://127.0.0.1:5300/health
# {"status":"healthy"}
```

**Local use only.** Messages live in memory and disappear when the broker
stops. Traffic is plaintext and authentication is simulated. Keep both ports
on loopback and use dummy credentials. [Security policy](SECURITY.md)

## Send and receive a message

With the .NET 11 SDK, save this as `hello.cs` in an empty directory:

```csharp
#:package Azure.Messaging.ServiceBus@7.21.0

using Azure.Messaging.ServiceBus;

const string connectionString =
    "Endpoint=sb://127.0.0.1:5672;" +
    "SharedAccessKeyName=RootManageSharedAccessKey;" +
    "SharedAccessKey=SAS_KEY_VALUE;" +
    "UseDevelopmentEmulator=true;";

await using var client = new ServiceBusClient(connectionString);
await using var sender = client.CreateSender("orders");
await using var receiver = client.CreateReceiver("orders");

await sender.SendMessageAsync(new ServiceBusMessage("Hello from ServiceBlood!"));
var message = await receiver.ReceiveMessageAsync(TimeSpan.FromSeconds(5))
    ?? throw new TimeoutException("No message arrived on orders.");
await receiver.CompleteMessageAsync(message);
Console.WriteLine(message.Body);
```

```sh
dotnet run --file hello.cs
# Hello from ServiceBlood!
```

Press **Ctrl+C** in the Docker terminal to stop the broker.

## Other ways to run

| Goal | How |
| --- | --- |
| Run without Docker | [Download and verify a Linux binary](docs/native-binaries.md). macOS ARM64 builds are available on demand. |
| Configure queues and topics | From a checkout, edit [Config.json](Config.json) and run `docker compose up --build`. See the [configuration guide](docs/config-format.md). |
| Try the Aspire demo | From a checkout, run `bash samples/aspire/run.sh` with .NET 11 and the [native build tools](docs/blood-toolchain.md). Compare sender and receiver IDs in the dashboard. |

## What’s covered

CI runs [10 suites](tests/dotnet-parity/README.md) against the official
`Azure.Messaging.ServiceBus` client. They cover message settlement, batching,
topics and filters, management operations, expiry, duplicate detection,
forwarding, sessions, local transactions and health checks.

See [protocol support](docs/protocol-requirements.md) and [observed behavior
differences](docs/lifecycle-comparison.md) before relying on a specific scenario.

## Explore the project

- **How it works:** [Architecture](docs/architecture.md) · [AMQP links](docs/amqp-links.md) · [Simulated authentication](docs/simulated-auth.md)
- **Testing and performance:** [Queue model checking](docs/queue-model-checking.md) · [Benchmarks](docs/benchmarks.md)
- **Distribution:** [Container verification](docs/containers.md) · [Release notes](docs/releases/v0.3.0.md)
- **Development:** [Build, test and contribute](CONTRIBUTING.md) · [Roadmap](ROADMAP.md) · [MIT license](LICENSE)

ServiceBlood is an independent project, separate from [ServiceBus Lite](https://github.com/tombiddulph/servicebus-lite) and unaffiliated with Microsoft.
