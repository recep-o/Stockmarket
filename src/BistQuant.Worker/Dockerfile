# Stage 1: Build
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# Keep restore and publish in one layer to limit SDK snapshots on VFS builders.
COPY . .
RUN --mount=type=secret,id=proxy_ca,target=/run/secrets/proxy_ca \
    if [ -f /run/secrets/proxy_ca ]; then export SSL_CERT_FILE=/run/secrets/proxy_ca; fi; \
    dotnet restore "src/BistQuant.Worker/BistQuant.Worker.csproj" && \
    dotnet publish "src/BistQuant.Worker/BistQuant.Worker.csproj" -c Release --no-restore -o /app/publish /p:UseAppHost=false

# Stage 2: Runtime
FROM mcr.microsoft.com/dotnet/runtime:10.0 AS runtime
WORKDIR /app

ENV DOTNET_ENVIRONMENT=Production

COPY --from=build --chown=app:app /app/publish .
RUN mkdir -p /app/data/marketdata /app/Logs && chown -R app:app /app/data /app/Logs
USER app
ENTRYPOINT ["dotnet", "BistQuant.Worker.dll"]
