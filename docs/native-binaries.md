# Native binaries

This project is experimental and for local use only, not production. Release
archives target Linux x86-64 and Linux ARM64. The historical v0.2.0
release also includes macOS ARM64. For newer macOS builds, maintainers can
run **Actions → Native releases → Run workflow** with `include_macos` enabled.
Download `release-macos-arm64` from that run; this does not publish a release.
For new Linux releases, verify provenance with
`gh attestation verify "$archive" --repo tombiddulph/serviceblood`.

Optimized
(`--opt=3 --lto=full`) full-emulator native binaries observed at parity were
**1.48 MB** (`1,550,744` bytes on Linux x86-64, `libc.so.6` only) and
**1.28 MB** (`1,345,099` bytes on macOS ARM64, `libSystem.B.dylib` only). Sizes can vary.

## Download and verify

Choose a published tag and target, for example:

```sh
(
set -e
version=0.3.0
target=linux-arm64 # or linux-x86_64
base="https://github.com/tombiddulph/serviceblood/releases/download/v${version}"
archive="serviceblood-${version}-${target}.tar.gz"
curl -fLO "$base/$archive"
curl -fLO "$base/SHA256SUMS.txt"
# Verify only the archive you downloaded:
grep "  ${archive}$" SHA256SUMS.txt > selected.SHA256SUMS
test -s selected.SHA256SUMS
shasum -a 256 -c selected.SHA256SUMS # on Linux: sha256sum -c selected.SHA256SUMS
tar -xzf "$archive"
)
```

On macOS, Gatekeeper may block an unsigned binary downloaded from the internet.
After verifying its checksum and origin, use Finder's Open confirmation or
remove its quarantine attribute with `xattr -d com.apple.quarantine ./serviceblood`.

Run `SB_HOST=127.0.0.1 SB_PORT=5672 ./serviceblood`. The default queue is
`orders`; `SB_QUEUE` selects another queue. The `READY` line reports the
listening port. Without `SB_PORT`, the broker selects an ephemeral port.

## Container and configuration integration

The `Dockerfile` copies the broker and its dynamically linked dependencies from
the Debian builder into a `scratch` image. Rebuild with `--pull --no-cache` to
pick up Debian library security updates. The runtime has no shell or in-image
healthcheck utility. Ensure UID 65532 can read the mounted configuration.
`docker compose up --build` mounts the bundled [Config.json](../Config.json)
read-only at `/config/Config.json`, creating the `orders` queue. Set
`SERVICEBLOOD_CONFIG` to an existing file on the host to override it.
Both host ports bind to loopback by default. Compose drops all Linux
capabilities, disables privilege escalation and uses a read-only root filesystem.
`SB_CONFIG_PATH=/config/Config.json` selects the configuration file, and
`curl -f http://127.0.0.1:5300/health` checks readiness. Standalone users can
also set `SB_CONFIG_PATH=/path/to/Config.json`. Non-loopback broker binding
requires `SB_CONTAINER_BIND=true`; `SB_HEALTH_PORT` controls the health port.

The installer verifies the pinned Blood compiler, and the build uses frozen
dependencies. Runner images, compiler dependencies and archive metadata are
not pinned, so builds are not guaranteed bit-for-bit reproducible.
