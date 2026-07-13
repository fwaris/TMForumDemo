ARG RUNTIME_PLATFORM=linux/amd64

FROM --platform=$BUILDPLATFORM mcr.microsoft.com/dotnet/sdk:10.0 AS build

WORKDIR /src

COPY Tmf921.IntentManagement.Api/Tmf921.IntentManagement.Api.fsproj Tmf921.IntentManagement.Api/
RUN --mount=type=secret,id=ca_bundle,target=/tmp/ca_bundle.pem \
    if [ -s /tmp/ca_bundle.pem ]; then \
        cp /tmp/ca_bundle.pem /usr/local/share/ca-certificates/local-build-ca.crt \
        && update-ca-certificates; \
    fi \
    && dotnet restore Tmf921.IntentManagement.Api/Tmf921.IntentManagement.Api.fsproj

COPY Tmf921.IntentManagement.Api/ Tmf921.IntentManagement.Api/
RUN dotnet publish Tmf921.IntentManagement.Api/Tmf921.IntentManagement.Api.fsproj \
    --configuration Release \
    --no-restore \
    --output /app/publish \
    /p:UseAppHost=false

FROM --platform=$RUNTIME_PLATFORM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime

ARG FSTAR_VERSION=2025.12.15
ARG FSTAR_SHA256=d175809ba0fbdacad871fa7ba049d966d1c12aee0c52b7c0c35d30a5a649ffd8
ARG OPA_VERSION=1.17.0
ARG OPA_SHA256=e83da46804832578e9d9e1733dffbe4d3b5f8cc9c26eb124da9ceea4abfe189f

ENV ASPNETCORE_URLS=http://+:8080 \
    DOTNET_EnableDiagnostics=0 \
    TMF921_REPO_ROOT=/app \
    OPA_EXE=/opt/opa/opa \
    PATH=/opt/fstar/bin:/opt/opa:$PATH

WORKDIR /app

RUN apt-get update \
    && apt-get install -y --no-install-recommends ca-certificates curl tar \
    && rm -rf /var/lib/apt/lists/*

RUN --mount=type=secret,id=ca_bundle,target=/tmp/ca_bundle.pem \
    if [ -s /tmp/ca_bundle.pem ]; then \
        curl -fsSL --cacert /tmp/ca_bundle.pem \
            "https://github.com/FStarLang/FStar/releases/download/v${FSTAR_VERSION}/fstar-v${FSTAR_VERSION}-Linux-x86_64.tar.gz" \
            -o /tmp/fstar.tar.gz; \
    else \
        curl -fsSL \
            "https://github.com/FStarLang/FStar/releases/download/v${FSTAR_VERSION}/fstar-v${FSTAR_VERSION}-Linux-x86_64.tar.gz" \
            -o /tmp/fstar.tar.gz; \
    fi \
    && echo "${FSTAR_SHA256}  /tmp/fstar.tar.gz" | sha256sum -c - \
    && mkdir -p /opt/fstar \
    && tar -xzf /tmp/fstar.tar.gz -C /opt/fstar --strip-components=2 \
    && rm /tmp/fstar.tar.gz \
    && fstar.exe --version

RUN --mount=type=secret,id=ca_bundle,target=/tmp/ca_bundle.pem \
    mkdir -p /opt/opa \
    && if [ -s /tmp/ca_bundle.pem ]; then \
        curl -fsSL --cacert /tmp/ca_bundle.pem \
            "https://github.com/open-policy-agent/opa/releases/download/v${OPA_VERSION}/opa_linux_amd64_static" \
            -o /opt/opa/opa; \
    else \
        curl -fsSL \
            "https://github.com/open-policy-agent/opa/releases/download/v${OPA_VERSION}/opa_linux_amd64_static" \
            -o /opt/opa/opa; \
    fi \
    && echo "${OPA_SHA256}  /opt/opa/opa" | sha256sum -c - \
    && chmod +x /opt/opa/opa \
    && /opt/opa/opa version

COPY --from=build /app/publish ./
COPY --from=build /src/Tmf921.IntentManagement.Api/FStar ./Tmf921.IntentManagement.Api/FStar
COPY --from=build /src/Tmf921.IntentManagement.Api/FStarDemo ./Tmf921.IntentManagement.Api/FStarDemo
COPY --from=build /src/Tmf921.IntentManagement.Api/Schemas ./Tmf921.IntentManagement.Api/Schemas
COPY --from=build /src/Tmf921.IntentManagement.Api/DemoSchemas ./Tmf921.IntentManagement.Api/DemoSchemas
COPY --from=build /src/Tmf921.IntentManagement.Api/DemoFixtures ./Tmf921.IntentManagement.Api/DemoFixtures
COPY --from=build /src/Tmf921.IntentManagement.Api/PurchasingPolicies ./Tmf921.IntentManagement.Api/PurchasingPolicies
COPY --from=build /src/Tmf921.IntentManagement.Api/PurchasingSchemas ./Tmf921.IntentManagement.Api/PurchasingSchemas

RUN fstar.exe \
    --include /app/Tmf921.IntentManagement.Api/FStar \
    /app/Tmf921.IntentManagement.Api/FStar/TmForumTr292CommonCore.fst

RUN fstar.exe \
    --include /app/Tmf921.IntentManagement.Api/FStar/Purchasing \
    /app/Tmf921.IntentManagement.Api/FStar/Purchasing/VerifiedCloudPurchasing.fst \
    /app/Tmf921.IntentManagement.Api/FStarDemo/Purchasing/VerifiedCloudPurchasing.Success.fst

RUN /opt/opa/opa test /app/Tmf921.IntentManagement.Api/PurchasingPolicies --timeout 20s

EXPOSE 8080

HEALTHCHECK --interval=30s --timeout=5s --start-period=10s --retries=3 \
    CMD curl -fsS http://localhost:8080/health || exit 1

ENTRYPOINT ["dotnet", "Tmf921.IntentManagement.Api.dll"]
