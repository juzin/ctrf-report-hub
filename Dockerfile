# syntax=docker/dockerfile:1

FROM mcr.microsoft.com/dotnet/sdk:11.0 AS build
WORKDIR /src
COPY global.json Directory.Build.props Directory.Packages.props CtrfHub.slnx ./
COPY src/CtrfHub.Core/CtrfHub.Core.csproj src/CtrfHub.Core/
COPY src/CtrfHub.Infrastructure/CtrfHub.Infrastructure.csproj src/CtrfHub.Infrastructure/
COPY src/CtrfHub.Web/CtrfHub.Web.csproj src/CtrfHub.Web/
COPY src/CtrfHub.Api/CtrfHub.Api.csproj src/CtrfHub.Api/
RUN dotnet restore src/CtrfHub.Api/CtrfHub.Api.csproj
COPY src/ src/
RUN dotnet publish src/CtrfHub.Api/CtrfHub.Api.csproj -c Release -o /app --no-restore \
    && mkdir -p /data/blobs

# Chiseled image: no shell, no package manager, runs as the non-root "app" user (uid 1654).
FROM mcr.microsoft.com/dotnet/aspnet:11.0-resolute-chiseled AS final
WORKDIR /app
COPY --from=build /app .
COPY --from=build --chown=1654:1654 /data /data
ENV ASPNETCORE_HTTP_PORTS=8080 \
    BLOB_PATH=/data/blobs
EXPOSE 8080
VOLUME ["/data"]
ENTRYPOINT ["dotnet", "CtrfHub.Api.dll"]
