# ---- build ----
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY NbaPredictor.slnx ./
COPY src/NbaPredictor.Core/NbaPredictor.Core.csproj src/NbaPredictor.Core/
COPY src/NbaPredictor.Api/NbaPredictor.Api.csproj src/NbaPredictor.Api/
RUN dotnet restore src/NbaPredictor.Api/NbaPredictor.Api.csproj
COPY src/NbaPredictor.Core/ src/NbaPredictor.Core/
COPY src/NbaPredictor.Api/ src/NbaPredictor.Api/
RUN dotnet publish src/NbaPredictor.Api/NbaPredictor.Api.csproj -c Release -o /app --no-restore

# ---- run ----
FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app ./
# trained model + historical CSVs; copied onto the volume at start-up (newer files win)
COPY data/*.csv data/*.json /app/seed/
COPY deploy/entrypoint.sh /entrypoint.sh
RUN chmod 0755 /entrypoint.sh && mkdir -p /data

ENV ASPNETCORE_ENVIRONMENT=Production \
    API_URLS=http://0.0.0.0:8080 \
    NBA_DATA_DIR=/data \
    NBA_SEED_DIR=/app/seed \
    DOTNET_gcServer=0 \
    DOTNET_GCHeapHardLimitPercent=0x4B \
    DOTNET_CLI_TELEMETRY_OPTOUT=1
EXPOSE 8080
# starts as root only to fix volume ownership, then drops to the image's non-root "app" user
ENTRYPOINT ["/entrypoint.sh"]
