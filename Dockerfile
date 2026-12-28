FROM debian:trixie-slim AS builder
RUN apt-get update && apt-get install -y --no-install-recommends \
    ca-certificates clang curl git lld && rm -rf /var/lib/apt/lists/*
WORKDIR /src
COPY scripts/install-blood.sh scripts/
RUN sed -i 's/\r$//' scripts/install-blood.sh && ./scripts/install-blood.sh
ENV PATH="/src/.blood/toolchain/0.0.25:${PATH}"
COPY *.blood package.lock LICENSE ./
RUN blood pkg fetch && blood build --frozen --opt=3 --lto=full \
    serviceblood.broker.main -o /serviceblood

# Preserve the loader path chosen by the linker on both amd64 and arm64.
RUN set -eu; \
    mkdir /rootfs; \
    ldd /serviceblood > /deps; \
    if grep -q 'not found' /deps; then cat /deps; exit 1; fi; \
    cp -L --parents $(awk '$2 == "=>" {print $3} $1 ~ /^\// {print $1}' /deps) /rootfs; \
    cp --parents /usr/share/doc/libc6/copyright /usr/share/common-licenses/LGPL-2.1 /rootfs; \
    cp /serviceblood /src/LICENSE /rootfs/

FROM scratch
COPY --from=builder /rootfs/ /
USER 65532:65532
ENV SB_HOST=0.0.0.0 SB_CONTAINER_BIND=true SB_PORT=5672 SB_HEALTH_PORT=5300
EXPOSE 5672 5300
ENTRYPOINT ["/serviceblood"]
