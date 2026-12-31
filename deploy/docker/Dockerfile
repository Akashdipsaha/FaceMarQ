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
WORKDIR /app
COPY Directory.Build.props Directory.Packages.props global.json ./
COPY src src
RUN dotnet publish src/FaceMarq.Server -c Release -a $TARGETARCH --self-contained false -o /out

FROM mcr.microsoft.com/dotnet/aspnet:10.0
# reading old records from SQL Server needs this library
RUN apt-get update && apt-get install -y --no-install-recommends libgssapi-krb5-2 && rm -rf /var/lib/apt/lists/*
WORKDIR /app
COPY --from=server /out .
COPY --from=web /app/web/dist wwwroot
ENV ASPNETCORE_HTTP_PORTS= FACEMARQ_Urls=http://+:5080 FACEMARQ_Data=/data
RUN mkdir /data && chown app /data
VOLUME /data
USER app
EXPOSE 5080 8016 8016/udp
ENTRYPOINT ["dotnet", "FaceMarq.Server.dll"]
