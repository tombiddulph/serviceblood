#!/usr/bin/env bash
set -euo pipefail
arch=$1
case "$arch" in
  amd64) platform=64bit; sha=c9504e6ff8184b91e8e7266c84ad8538f76347f1e5488e07cb083855883cd9a6 ;;
  arm64) platform=ARM64; sha=fd74c0251b136a68532f1cdbe38c3a52c2da1b4f11b0b81f643babfbc36ca595 ;;
  *) exit 2 ;;
esac

image="serviceblood:$arch"
docker build --provenance=false --label "org.opencontainers.image.source=$GITHUB_SERVER_URL/$GITHUB_REPOSITORY" \
  --label "org.opencontainers.image.revision=$GITHUB_SHA" -t "$image" .
test "$(docker image inspect -f '{{.Architecture}}' "$image")" = "$arch"
cid=$(docker run -d --read-only --cap-drop ALL --security-opt no-new-privileges \
  -p 127.0.0.1::5300 "$image")
trap 'docker rm -f "$cid" >/dev/null' EXIT
curl -fsS --retry 8 --retry-connrefused "http://$(docker port "$cid" 5300/tcp)/health"

mkdir out
docker save "$image" -o out/image.tar
curl -fsSL --retry 3 "https://github.com/aquasecurity/trivy/releases/download/v0.77.0/trivy_0.77.0_Linux-${platform}.tar.gz" -o scanner.tgz
echo "$sha  scanner.tgz" | sha256sum -c -
tar -xzf scanner.tgz trivy
./trivy image --input out/image.tar --format cyclonedx -o out/sbom.json
# Fail closed if the scratch image lost the runtime package metadata.
jq -e 'any(.components[]; .name == "libc6" and (.version | length > 0))' out/sbom.json
./trivy image --input out/image.tar --scanners vuln --severity HIGH,CRITICAL \
  --ignore-unfixed --exit-code 1
cd out
sha256sum image.tar sbom.json > SHA256SUMS
