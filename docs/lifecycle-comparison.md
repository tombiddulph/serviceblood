# Lifecycle comparison

This black-box suite uses `Azure.Messaging.ServiceBus` 7.21.0 against a fresh, empty local queue. It records observations, including failures, rather than declaring a broker conformant merely because the command completes. Use synthetic data only. The queue and its dead-letter subqueue must be empty and dedicated to the run; an unexpected message can affect later cases. Both brokers must use a 5-second lock and maximum delivery count 3. The harness cannot configure or verify those settings via management APIs. No real credentials are used. Only `localhost` and `127.0.0.1` are accepted.

## Capture and compare

Requires the .NET 11 SDK. Build with `dotnet build tests/lifecycle-compare/LifecycleCompare.csproj`. Start a fresh ServiceBus Lite instance with the following config (set `SERVICEBUSLITE_CONFIG_PATH` to its absolute path, and optionally `SERVICEBUSLITE_AMQP_PORT` and `SERVICEBUSLITE_ADMIN_PORT` to unused ports):

```json
{"UserConfig":{"Namespaces":[{"Name":"sbemulatorns","Queues":[{"Name":"orders","Properties":{"LockDuration":"PT5S","MaxDeliveryCount":3}}]}]}}
```

For example, with its AMQP listener on port 25672:

```sh
dotnet run --project tests/lifecycle-compare/LifecycleCompare.csproj -- --host 127.0.0.1 --port 25672 --queue orders --lock-seconds 5 --max-delivery-count 3 --name lite --output-json lite.json
```

Stop Lite after the run. Save the same JSON above as `lifecycle.json` in the
repository root. The default queue has a different delivery limit, so use
this file for both brokers. With the [pinned Blood toolchain](blood-toolchain.md),
start a fresh broker:

```sh
blood build --frozen serviceblood.broker.main -o .blood/lifecycle-broker
SB_HOST=127.0.0.1 SB_PORT=25673 SB_CONFIG_PATH="$PWD/lifecycle.json" .blood/lifecycle-broker
```

Wait for `READY`, then in another terminal run the same client command with
`--port 25673 --name blood --output-json blood.json`. Stop the broker
afterwards. ServiceBlood supports `MaxDeliveryCount` and `/$deadletterqueue`
addressing. Use a fresh broker if a case fails or leaves messages behind.

```sh
dotnet run --project tests/lifecycle-compare/LifecycleCompare.csproj -- --compare lite.json blood.json
```

Comparison ignores the broker label and compares each case independently in step order. It chooses the shortest prefix ending in a difference, breaking equal-length ties by case name, and prints both prefixes and the differing fields. Exit codes: 0 for matching traces or a completed capture, 1 for a difference, 2 for invalid input or execution failure. A capture exit code of 0 means observations were written, not that all expected semantics passed. Compare traces from the same harness version and configuration. IDs and lock tokens become per-case symbolic values; timestamps become an in-range flag. Bodies, counts, settlement outcomes and error reasons remain visible. Timeout and unsupported DLQ access are recorded as observations and must not be mistaken for proof of an empty DLQ.

## Observed dead-letter lock difference

With the configuration above, a .NET 11 run on macOS ARM64 against ServiceBlood
at `5a47513` matched the saved Lite trace except for the broker name and two
`locked_until_in_range` flags. Both dead-letter receives (`ValidationFailed`
and `MaxDeliveryCountExceeded`) reported `true` on ServiceBlood and `false`
in the Lite trace. Both brokers completed those messages. The comparison
returns 1 for this difference. The normalized flags alone cannot establish
why the timestamps differed or which behavior matches Azure.

## Verified Lite baseline

[The checked-in trace](../tests/lifecycle-compare/servicebus-lite-baseline.json) was captured on Windows with a fresh in-memory local ServiceBus Lite checkout, lock duration `PT5S`, maximum delivery count 3, and the pinned client. Completion stayed absent after lock expiry; abandonment redelivered the same binary body and ID with count 2; expired-token completion returned `MessageLockLost`, followed by redelivery at count 2. Explicit dead-lettering yielded `ValidationFailed`, and after three abandons the fourth main-queue receive was empty and the DLQ reason was `MaxDeliveryCountExceeded`. DLQ receives reported `locked_until_in_range: false` in this run; the trace preserves that observation rather than treating it as a successful lock check. DLQ reads and completion succeeded. This is one observed run, not a universal claim about Lite versions.

For disputes, use the published [Microsoft settlement semantics](https://learn.microsoft.com/azure/service-bus-messaging/message-transfers-locks-settlement) and [dead-letter queue semantics](https://learn.microsoft.com/azure/service-bus-messaging/service-bus-dead-letter-queues): abandoned or expired locks increment delivery count, and exceeding the configured maximum moves the message to the DLQ with `MaxDeliveryCountExceeded`. A comparison exposes disagreement; it does not itself determine which implementation is correct.
