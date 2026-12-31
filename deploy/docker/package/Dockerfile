# The program is built outside; this only puts it into an image. tools/package-docker.sh uses it
# .NET comes with the program, so that the Update button renews it too
FROM mcr.microsoft.com/dotnet/runtime-deps:10.0
# procps: run.sh ends a new version that hangs. libgssapi: for reading old records from SQL Server
RUN apt-get update && apt-get install -y --no-install-recommends libgssapi-krb5-2 procps && rm -rf /var/lib/apt/lists/*
WORKDIR /app
COPY app .
COPY run.sh /usr/local/bin/facemarq
ENV ASPNETCORE_HTTP_PORTS= FACEMARQ_Urls=http://+:5080 FACEMARQ_Data=/data
RUN mkdir /data && chown app /data && chmod 755 /usr/local/bin/facemarq
VOLUME /data
USER app
EXPOSE 5080 8016 8016/udp
ENTRYPOINT ["facemarq"]
