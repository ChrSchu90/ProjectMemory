# ------------------------------------------------------------
# Build
# ------------------------------------------------------------

FROM --platform=${BUILDPLATFORM} mcr.microsoft.com/dotnet/sdk:10.0-alpine3.24@sha256:044eb0d119adb0b9f8a2a9ad039742d61aa70ff17a8e9d67648464250da0193e AS build

ARG TARGETARCH
ARG TARGETVARIANT
ARG APP_VERSION

WORKDIR /src
COPY . .

RUN dotnet publish \
    source/ProjectMemory/ProjectMemory.csproj \
    -p:DebugType=embedded \
    -p:GenerateDocumentationFile=false \
    -p:Version="${APP_VERSION}" \
    -c Release \
    -a "${TARGETARCH}" \
    --verbosity n \
    --self-contained true \
    -o /app/publish




# ------------------------------------------------------------
# Runtime
# ------------------------------------------------------------

FROM alpine:3.25@sha256:69447917796609cfd4bc55d0e4989e311549510ca3c5ee4eb768e25dce5f78bc AS final

ARG RIPGREP_VERSION=16.0.0
ARG GIT_MIN_VERSION=2.54.1

# Install required tools, dotnet dependencies etc.
RUN apk add --upgrade --no-cache \
        ca-certificates-bundle \
        curl \
        "git>=${GIT_MIN_VERSION}" \
        libgcc \
        libssl3 \
        libstdc++ \
        zlib \
    && /usr/bin/git --version \
    && mkdir -p /app /data \
    && chmod 0777 /data

# ToDo: If ripgrep 15.2.0 is released in stable repo use the default alpine repository instead.
# Install specific ripgrep (https://github.com/BurntSushi/ripgrep) version for search
RUN apk add --no-cache \
        --repository https://dl-cdn.alpinelinux.org/alpine/edge/community \
        "ripgrep=${RIPGREP_VERSION}-r0" \
    && /usr/bin/rg --version \
    && /usr/bin/rg --pcre2-version

WORKDIR /app

COPY --from=build /app/publish/ ./

ENV \
    DOTNET_RUNNING_IN_CONTAINER=true \
    DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=true \
    ProjectMemory__DataDirectory=/data \
    ProjectMemory__McpUrl=http://0.0.0.0:8000 \
    ProjectMemory__WebInterfaceUrl=http://0.0.0.0:8080

HEALTHCHECK --interval=30s --timeout=35s --start-period=30s --retries=3 \
    CMD url="${ProjectMemory__McpUrl%/}"; \
        curl --fail --silent --show-error --noproxy '*' --max-time 30 \
        "http://127.0.0.1:${url##*:}/health/ready" > /dev/null

EXPOSE 8000
VOLUME ["/data"]
ENTRYPOINT ["./ProjectMemory"]
