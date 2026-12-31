# The program is built outside; this only puts it into an image. tools/package-docker.sh uses it
FROM mcr.microsoft.com/dotnet/aspnet:10.0
# reading old records from SQL Server needs this library
RUN apt-get update && apt-get install -y --no-install-recommends libgssapi-krb5-2 && rm -rf /var/lib/apt/lists/*
WORKDIR /app
COPY app .
ENV ASPNETCORE_HTTP_PORTS= FACEMARQ_Urls=http://+:5080 FACEMARQ_Data=/data
RUN mkdir /data && chown app /data
VOLUME /data
USER app
EXPOSE 5080 8016 8016/udp
ENTRYPOINT ["dotnet", "FaceMarq.Server.dll"]
