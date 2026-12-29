#!/usr/bin/env bash
set -euo pipefail

if [[ ${1:-} == --local ]]; then
  name=localhost:5000/serviceblood
  version=0.0.0
else
  [[ $# == 0 && $GITHUB_EVENT_NAME == push && $GITHUB_REF =~ ^refs/tags/v[0-9]+\.[0-9]+\.[0-9]+$ ]] ||
    { echo 'Expected a stable version tag push' >&2; exit 1; }
  version=${GITHUB_REF#refs/tags/v}
  grep -Fxq "    version: \"$version\"" package.blood
  name="ghcr.io/${GITHUB_REPOSITORY,,}"
  docker login ghcr.io -u "$GITHUB_ACTOR" --password-stdin <<<"$GH_TOKEN"
fi

declare -A digests
refs=()
for arch in amd64 arm64; do
  dir="images/image-$arch"
  (cd "$dir" && sha256sum -c SHA256SUMS)
  docker load -i "$dir/image.tar"
  test "$(docker image inspect -f '{{.Os}}/{{.Architecture}}' "serviceblood:$arch")" = "linux/$arch"
  staging="$name:build-$GITHUB_RUN_ID-$GITHUB_RUN_ATTEMPT-$arch"
  docker tag "serviceblood:$arch" "$staging"
  docker push "$staging"
  digest=$(docker buildx imagetools inspect "$staging" --format '{{json .Manifest}}' | jq -er .digest)
  [[ $digest =~ ^sha256:[a-f0-9]{64}$ ]]
  digests[$arch]=$digest
  refs+=("$name@$digest")
  echo "$arch=$digest" >> "$GITHUB_OUTPUT"
done

ref="$name:$version"
inspect() { docker buildx imagetools inspect "$ref" --format '{{json .Manifest}}'; }
if ! index=$(inspect 2>inspect.err); then
  # Only a missing tag permits creation. Authentication and network errors abort.
  if ! grep -Fq "$ref: not found" inspect.err; then
    cat inspect.err >&2
    exit 1
  fi
  docker buildx imagetools create -t "$ref" "${refs[@]}"
  index=$(inspect)
fi
digest=$(jq -er --arg amd "${digests[amd64]}" --arg arm "${digests[arm64]}" '
  select((.manifests | length) == 2)
  | select(any(.manifests[]; .platform.os == "linux" and .platform.architecture == "amd64" and .digest == $amd))
  | select(any(.manifests[]; .platform.os == "linux" and .platform.architecture == "arm64" and .digest == $arm))
  | .digest' <<<"$index") || { echo "Conflicting or incomplete index: $ref" >&2; exit 1; }
[[ $digest =~ ^sha256:[a-f0-9]{64}$ ]]
echo "name=$name" >> "$GITHUB_OUTPUT"
echo "digest=$digest" >> "$GITHUB_OUTPUT"
echo "Verified $ref ($digest)"
