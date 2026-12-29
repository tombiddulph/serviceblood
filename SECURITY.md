# Security policy

[Report a vulnerability privately](https://github.com/tombiddulph/serviceblood/security/advisories/new).
Keep suspected vulnerabilities out of public issues, discussions and pull requests.

Include the release or commit, OS and architecture, how you ran the broker,
the impact and a minimal reproduction using synthetic data. Remove credentials,
connection strings, raw packet captures and private infrastructure details.
If possible, say whether the latest release is affected.

Examples include unexpected network exposure, sensitive data in diagnostics,
or malformed messages that crash the broker or exhaust resources.

## Intended use

ServiceBlood is an in-memory emulator for trusted local development and testing.
AMQP traffic is plaintext and [authentication is simulated](docs/simulated-auth.md).
Use dummy credentials. Keep both AMQP and health ports bound to loopback on
the host, including when publishing container ports. Never use production data.
