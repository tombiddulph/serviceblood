FROM debian:trixie-slim AS builder
RUN apt-get update && apt-get install -y --no-install-recommends \
    ca-certificates clang curl git lld && rm -rf /var/lib/apt/lists/*
WORKDIR /src
COPY . .
RUN sed -i 's/\r$//' scripts/install-blood.sh && ./scripts/install-blood.sh
ENV PATH="/src/.blood/toolchain/0.0.25:${PATH}"
RUN blood pkg fetch && blood build --frozen --opt=3 --lto=full \
    serviceblood.broker.main -o /serviceblood

FROM gcr.io/distroless/base-debian13:nonroot
COPY --from=builder /serviceblood /serviceblood
ENV SB_HOST=0.0.0.0 SB_CONTAINER_BIND=true SB_PORT=5672 SB_HEALTH_PORT=5300
EXPOSE 5672 5300
ENTRYPOINT ["/serviceblood"]
