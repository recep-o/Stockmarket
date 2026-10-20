# Stage 1: Build
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# Copy project files for dependency caching
COPY ["src/BistQuant.Domain/BistQuant.Domain.csproj", "src/BistQuant.Domain/"]
COPY ["src/BistQuant.Application/BistQuant.Application.csproj", "src/BistQuant.Application/"]
COPY ["src/BistQuant.Infrastructure/BistQuant.Infrastructure.csproj", "src/BistQuant.Infrastructure/"]
COPY ["src/BistQuant.API/BistQuant.API.csproj", "src/BistQuant.API/"]

RUN --mount=type=secret,id=proxy_ca,target=/run/secrets/proxy_ca \
    if [ -f /run/secrets/proxy_ca ]; then export SSL_CERT_FILE=/run/secrets/proxy_ca; fi; \
    dotnet restore "src/BistQuant.API/BistQuant.API.csproj"

# Copy full source and publish
COPY . .
WORKDIR "/src/src/BistQuant.API"
RUN dotnet publish "BistQuant.API.csproj" -c Release --no-restore -o /app/publish /p:UseAppHost=false

# Stage 2: Runtime
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
RUN --mount=type=secret,id=proxy_ca,target=/run/secrets/proxy_ca \
    if [ -f /run/secrets/proxy_ca ]; then export CURL_CA_BUNDLE=/run/secrets/proxy_ca; fi; \
    apt-get update && apt-get install -y --no-install-recommends curl && rm -rf /var/lib/apt/lists/*

EXPOSE 8080
ENV ASPNETCORE_URLS=http://+:8080
ENV ASPNETCORE_ENVIRONMENT=Production

COPY --from=build --chown=app:app /app/publish .
RUN mkdir -p /app/data/marketdata /app/Logs && chown -R app:app /app/data /app/Logs
USER app
ENTRYPOINT ["dotnet", "BistQuant.API.dll"]
