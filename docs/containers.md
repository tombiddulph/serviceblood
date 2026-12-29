# Linux container releases

The **Linux containers** workflow builds AMD64 and ARM64 images on native
runners. Relevant pull requests and manual dispatches test registry publication
twice against an ephemeral loopback registry. Only stable `vX.Y.Z` tag pushes
matching `package.blood` can publish to GHCR.

## Run a published version

Check the [package page](https://github.com/tombiddulph/serviceblood/pkgs/container/serviceblood)
for available versions first. The first GHCR publication may require the owner
to set the package visibility to public. The examples below require a published
version in `VERSION` (without `v`).

```sh
image="ghcr.io/tombiddulph/serviceblood:${VERSION:?set VERSION first}"
gh attestation verify "oci://$image" --repo tombiddulph/serviceblood
docker run --rm --read-only --cap-drop ALL --security-opt no-new-privileges \
  -p 127.0.0.1:5672:5672 -p 127.0.0.1:5300:5300 "$image"
```

The default queue is `orders`. Check `curl -fsS http://127.0.0.1:5300/health`
from a second terminal. This plaintext emulator is for trusted local use with
synthetic messages only. For a custom configuration see [Compose](native-binaries.md).

## Release checks

Each runner starts the restricted image, checks health, saves the tested image
and generates a CycloneDX inventory with a checksum-pinned Trivy release.
The scan requires Debian `libc6` metadata and blocks fixable HIGH and CRITICAL
findings. The inventory covers detected packages; Trivy does not audit Blood
source or prove the application is vulnerability-free.

The publishing job verifies the transferred files, pushes build-specific
staging tags and combines their digests into a versioned index. A retry must
match both architecture digests. If the version conflicts, investigate before
publishing a new version. The workflow signs index provenance and attests the
individual inventories. Check that all steps passed before announcing the image.
Use the verified digest for reproducible deployments.
