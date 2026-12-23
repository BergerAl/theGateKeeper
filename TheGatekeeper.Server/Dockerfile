# See https://aka.ms/customizecontainer to learn how to customize your debug container and how Visual Studio uses this Dockerfile to build your images for faster debugging.

# This stage is used when running from VS in fast mode (Default for Debug configuration)
FROM mcr.microsoft.com/dotnet/aspnet:10.0-alpine AS base
WORKDIR /app
# Non-root users cannot bind ports below 1024, so the app listens on 8080.
ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080

# This stage is used to build the service project
FROM mcr.microsoft.com/dotnet/sdk:11.0 AS build
ARG BUILD_CONFIGURATION=Release
ARG NODE_MAJOR=22
ARG TYPEGEN_VERSION=7.0.0

# Install Node.js for the frontend build
RUN apt-get update \
    && apt-get install -y --no-install-recommends curl gnupg ca-certificates \
    && curl -fsSL https://deb.nodesource.com/setup_${NODE_MAJOR}.x | bash - \
    && apt-get install -y --no-install-recommends nodejs \
    && rm -rf /var/lib/apt/lists/* \
    && node --version && npm --version

# TypeGen generates the frontend types from the contracts; keep the tool on the version of the TypeGen package.
RUN dotnet tool install -g dotnet-typegen --version ${TYPEGEN_VERSION}
ENV PATH="$PATH:/root/.dotnet/tools"

WORKDIR /app
COPY ["TheGatekeeper.Server/TheGateKeeper.Server.csproj", "TheGatekeeper.Server/"]
COPY ["TheGatekeeper.Contracts/TheGatekeeper.Contracts.csproj", "TheGatekeeper.Contracts/"]
RUN dotnet restore "TheGatekeeper.Server/TheGateKeeper.Server.csproj"
# .dockerignore keeps secrets, build output and node_modules out of this copy.
COPY . .
RUN dotnet build "TheGatekeeper.Contracts/TheGatekeeper.Contracts.csproj" -c $BUILD_CONFIGURATION
RUN dotnet-typegen generate -p "TheGatekeeper.Contracts"

# This stage is used to publish the service project to be copied to the final stage
FROM build AS publish
ARG BUILD_CONFIGURATION=Release
RUN dotnet publish "TheGatekeeper.Server/TheGateKeeper.Server.csproj" \
    -c $BUILD_CONFIGURATION -o /app/publish /p:UseAppHost=false

# This stage is used in production or when running from VS in regular mode (Default when not using the Debug configuration)
FROM base AS final
WORKDIR /app
COPY --from=publish /app/publish .
USER $APP_UID
HEALTHCHECK --interval=30s --timeout=5s --start-period=30s --retries=3 \
    CMD wget -qO- http://127.0.0.1:8080/api/health/live > /dev/null || exit 1
ENTRYPOINT ["dotnet", "TheGateKeeper.Server.dll"]
