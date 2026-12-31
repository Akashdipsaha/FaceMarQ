# syntax=docker/dockerfile:1
FROM --platform=$BUILDPLATFORM node:26-alpine AS web
WORKDIR /app
COPY package.json package-lock.json ./
RUN npm ci --ignore-scripts
COPY web web
COPY tools tools
COPY docs docs
COPY design design
RUN node tools/get-models.ts && npm run build

FROM --platform=$BUILDPLATFORM mcr.microsoft.com/dotnet/sdk:10.0 AS server
ARG TARGETARCH
ARG VERSION=1.0.0
WORKDIR /app
COPY Directory.Build.props Directory.Packages.props global.json ./
COPY src src
RUN dotnet publish src/FaceMarq.Server -c Release -a $TARGETARCH --self-contained -p:DebugType=none -p:InformationalVersion="$VERSION ($(date +%Y-%m-%d))" -o /out && echo "$VERSION" >/out/version

# .NET comes with the program, so that the Update button renews it too
FROM mcr.microsoft.com/dotnet/runtime-deps:10.0
# procps: run.sh ends a new version that hangs. libgssapi: for reading old records from SQL Server
RUN apt-get update && apt-get install -y --no-install-recommends libgssapi-krb5-2 procps && rm -rf /var/lib/apt/lists/*
WORKDIR /app
COPY --from=server /out .
COPY --from=web /app/web/dist wwwroot
COPY deploy/docker/run.sh /usr/local/bin/facemarq
ENV ASPNETCORE_HTTP_PORTS= FACEMARQ_Urls=http://+:5080 FACEMARQ_Data=/data
RUN mkdir /data && chown app /data && chmod 755 /usr/local/bin/facemarq
VOLUME /data
USER app
EXPOSE 5080 8016 8016/udp
ENTRYPOINT ["facemarq"]
