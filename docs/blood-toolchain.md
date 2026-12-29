# Blood toolchain

The experiment pins release **v0.0.25**, reporting
`blood 0.0.25 (store vintage #e480e909)`. The manifest also pins `0.0.25`;
the installer verifies the release archive against these SHA-256 values from
the release's `SHA256SUMS.txt`:

| Archive | SHA-256 |
| --- | --- |
| `blood-0.0.25-linux-x86_64.tar.gz` | `0c5e90877eda2a174500dbe02f37b35b0c5e771a7e60919b3eb42cb517fd7e84` |
| `blood-0.0.25-linux-arm64.tar.gz` | `68a0dd09f4386ee8a39c4120857e015fc94afa1830ca98341bb7a0fb294b2249` |
| `blood-0.0.25-macos-arm64.tar.gz` | `d480f13c805a11a829297fd5dcc9cb0cef71fbcbbacae87725dd3edaabdbe566` |

## Clean checkout

On Linux x64 (the primary target), install Git, curl, tar, a SHA-256 utility,
Clang 16 or newer and lld using your distribution's package manager. On macOS
ARM64, install the Xcode command-line tools (`xcode-select --install`), Git,
curl and tar. Then:

```sh
git clone https://github.com/tombiddulph/serviceblood.git
cd serviceblood
./scripts/install-blood.sh
export PATH="$PWD/.blood/toolchain/0.0.25:$PATH"
blood --version
blood pkg fetch
blood check --frozen
blood test --frozen
blood lint
./scripts/run-dotnet-roundtrip.sh
```

The installer also recognizes Linux ARM64, but this project has not yet tested
that target. The compiler archive includes its standard library store. `.blood/` is disposable
build state and the local compiler installation. The pinned `verify` test
dependency is fetched by `blood pkg fetch`. CI runs these commands on
GitHub's Linux x64 runner with read-only repository permissions, a SHA-pinned
checkout action and the checksum-verified compiler. The hosted runner image,
Clang and lld are not version-pinned, so this is not a bit-reproducible
native build.

## Capability findings for v0.0.25

`package.blood` declares six host capabilities. The broker reads configuration
from files (`.Fs`) and environment variables (`.Env`), listens for AMQP and
health connections (`.Net`), writes startup and diagnostic messages (`.Stdio`),
tracks deadlines (`.Clock`) and schedules connection work (`.Scheduler`).
It requests no `.Process`, `.Tty`, `.Random` or `.Db` access. These are
Blood compiler checks; keep the same loopback and container restrictions.

These probes were run on macOS ARM64. Linux CI covers the checked-in sanity
tests, not the exploratory networking or verification probes.

### Model checking and properties

`blood test` supports seeded tests (`--seed`, `--seeds`), VM tape fuzzing
(`--fuzz`, `--engine vm`), shrinking and `--replay TOKEN`; see
`blood test -h` and `blood guide testing`. There is no separate model-checking
CLI verb. The first-party `verify` package, added as a test dependency with
`blood pkg add verify --test`, provides `verify.Model<S, A>`,
`verify.spec<M, S, A>(model).explore(.{})`, liveness, conformance,
linearizability, simulation and property drivers. A temporary three-state
model was exhaustively explored and a `verify.property(seed: 494, trials:
200)` tape property passed. The project pins this package as a test dependency.

Exploration is only as complete as the supplied model and bounds. The guide
distinguishes `.Proved`, `.Bounded`, `.Sampled`, `.Violated` and `.Unknown`:
do not treat a bounded or sampled run as an exhaustive proof. `try_*` drivers
return results without asserting success; check the verdict explicitly.

### Replaceable clock

Functions declare `needs { std.sys.Clock }` and tests can provide
`std.sys.Clock.Test`. The checked-in test calls
`std.sys.Clock.Test.advance(std.time.Duration { ns: 42 })` and observes the
new `std.sys.Clock.now()` value without sleeping. `Clock.Fixed` is also
available; `Clock.TestControl` is needed by helpers that drive the test clock.
`blood guide concurrency` describes a separate VM deterministic scheduler and
`std.tasks.SimClock`; its native behavior differs, so do not assume identical
scheduler behavior across engines.

### TCP

`std.sys.Net` exposes the socket service rather than `TcpListener`/`TcpStream`
types. A temporary native test provided `std.sys.Net.Live`, called
`Net.listen(std.sys.SocketAddr.localhost(0), std.sys.ListenOptions {})`,
retrieved the ephemeral port with `Net.local_port`, connected with
`Net.connect(addr, .Some(std.os.Timespec { sec: 2, nsec: 0 }))`, accepted,
sent bytes with `Net.send`, received into `std.bytes.Bytes` with `Net.recv`,
and closed all descriptors with deferred `Net.close_quiet`. The payload
round-tripped. The timeout tested was the connect timeout; read/write timeout
behavior was not verified. Network I/O needs a native test lane, and no AMQP
the official client round trip is covered separately by the runner.
