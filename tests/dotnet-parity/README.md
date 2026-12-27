# .NET SDK emulator parity

This executable exercises `Azure.Messaging.ServiceBus` 7.21.0 against a **local, disposable** broker configured with `Config.parity.json`. It sends and consumes real messages, including dead letters, schedules, sessions, and transactions. Start with an empty topology and do not run it concurrently with other clients. A failed suite may leave messages or session state behind; reset the broker before retrying.

```powershell
dotnet build tests/dotnet-parity/ParitySuite.csproj
dotnet run --project tests/dotnet-parity/ParitySuite.csproj -- --host 127.0.0.1 --amqp-port 5672 --health-port 5300 --suite all
```

`--host` accepts only `127.0.0.1` or `localhost`; the AMQP port defaults to 5672. `--health-port` is optional and the health check is skipped by `all` if omitted. Choose `--suite all`, `core`, `batch`, `topics`, `management`, `ttl`, `dedup`, `forward`, `sessions`, `transactions`, or `health`. The health suite requires `--health-port`. Output has one PASS/FAIL per executed suite; exit code 1 means a suite failed, 2 means invalid arguments. Waits and SDK retries are bounded. The connection uses the emulator's dummy `SAS_KEY_VALUE` credentials.

For Service Bus Lite, set `SERVICEBUSLITE_CONFIG_PATH` to the absolute path of `Config.parity.json`, optionally set `SERVICEBUSLITE_AMQP_PORT` and `SERVICEBUSLITE_ADMIN_PORT`, and start a fresh in-memory broker. For the official emulator, mount this file as its Config.json and use its documented startup procedure. Ensure its ports and requested entity settings are supported by the emulator version under test. The 5-second locks and 2-second TTLs are deliberate timing requirements, so run on an otherwise idle machine.
