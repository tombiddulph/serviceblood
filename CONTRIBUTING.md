# Contributing to ServiceBlood

Small fixes, documentation improvements and examples of SDK behavior are
welcome. For a larger change, open an issue describing the local development
scenario first. Use the [private reporting process](SECURITY.md) for security
concerns.

## Run the checks

Install the stable .NET 11 SDK and the [native prerequisites](docs/blood-toolchain.md).
From the repository root:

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

The last two scripts start fresh brokers on ephemeral loopback ports and
stop them on exit. No Azure account is needed. Use synthetic messages and
dummy credentials throughout.

## Prepare your pull request

1. Fork the repository and create a branch from `main`. Keep the change focused.
2. For a bug, include a regression test. For behavior visible to clients,
   extend the relevant [SDK parity suite](tests/dotnet-parity/README.md).
   For queue invariants, review the [model bounds](docs/queue-model-checking.md).
3. Preserve loopback defaults, parser limits and diagnostic redaction. Explain
   any changes to configuration or permissions.
4. List the checks you ran and any you skipped. For documentation changes,
   verify the affected links and examples. For performance claims, include the
   [workload, hardware, revision and error counts](docs/benchmarks.md).

Please follow our [community guidelines](CODE_OF_CONDUCT.md).
