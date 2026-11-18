# Build context is the repository root:  docker build -f src/api/Dockerfile .
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY Directory.Build.props ./
COPY src/api/BrewTrack.Api/BrewTrack.Api.csproj src/api/BrewTrack.Api/
RUN dotnet restore src/api/BrewTrack.Api/BrewTrack.Api.csproj
COPY src/api src/api
RUN dotnet publish src/api/BrewTrack.Api/BrewTrack.Api.csproj -c Release -o /app --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app .

# Where import takes its automatic backup. A named volume is mounted here, so it survives container rebuilds.
RUN mkdir -p /data/backups && chown app /data/backups

ENV ASPNETCORE_URLS=http://+:8080 \
    Backup__Directory=/data/backups \
    DOTNET_EnableDiagnostics=0
USER app
EXPOSE 8080
ENTRYPOINT ["dotnet", "BrewTrack.Api.dll"]
