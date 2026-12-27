# Native binaries

This project is experimental and for local use only, not production. Release
archives target Linux x86-64, Linux ARM64 and macOS ARM64. Native binaries
observed during development were approximately 815 KB (Linux x86-64) and
635 KB (macOS ARM64); sizes can vary.

## Download and verify

Choose a published tag and target, for example:

```sh
version=0.1.0
target=macos-arm64 # or linux-x86_64, linux-arm64
base="https://github.com/tombiddulph/servicebus-blood/releases/download/v${version}"
archive="servicebus-blood-${version}-${target}.tar.gz"
curl -fLO "$base/$archive"
curl -fLO "$base/SHA256SUMS.txt"
# Verify only the archive you downloaded:
grep "  ${archive}$" SHA256SUMS.txt > selected.SHA256SUMS
test -s selected.SHA256SUMS
shasum -a 256 -c selected.SHA256SUMS # on Linux: sha256sum -c selected.SHA256SUMS
tar -xzf "$archive"
```

On macOS, Gatekeeper may block an unsigned binary downloaded from the internet.
After verifying its checksum and origin, use Finder's Open confirmation or
remove its quarantine attribute with `xattr -d com.apple.quarantine ./servicebus-blood`.

Run `SB_HOST=127.0.0.1 SB_PORT=5672 ./servicebus-blood`. The default queue is
`orders`; `SB_QUEUE` selects another queue. The `READY` line reports the
listening port. Without `SB_PORT`, the broker selects an ephemeral port.

## Container and configuration integration

The provided `Dockerfile` uses a non-root distroless runtime; it has no shell or
in-image healthcheck utility. `docker compose up --build` expects an official
emulator `Config.json` in the working directory and mounts it read-only at
`/config/Config.json`. Both host ports bind to loopback by default. Once the
broker integrates container binding, configuration loading and health serving,
`SB_CONFIG_PATH=/config/Config.json` selects that file and
`curl -f http://127.0.0.1:5300/health` checks readiness. Standalone users will
likewise be able to set `SB_CONFIG_PATH=/path/to/Config.json`.

**Current limitation:** on the current main branch those integrations are not
wired into the broker. It rejects `SB_HOST=0.0.0.0`, ignores `SB_CONFIG_PATH`
and does not serve `/health`; consequently this container configuration will
not start successfully until the corresponding broker changes land.

The installer verifies the pinned Blood compiler, and the build uses frozen
dependencies. Runner images, compiler dependencies and archive metadata are
not pinned, so builds are not guaranteed bit-for-bit reproducible.
