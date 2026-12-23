# Build context is the repository root: the image needs TheGatekeeper.Contracts and nginx/ as well.

# Generates the TypeScript types from the contracts.
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS types
# Keep the tool on the version of the TypeGen package in TheGatekeeper.Contracts.csproj.
ARG TYPEGEN_VERSION=7.0.0
RUN dotnet tool install -g dotnet-typegen --version ${TYPEGEN_VERSION}
ENV PATH="$PATH:/root/.dotnet/tools"
WORKDIR /src
COPY ["TheGatekeeper.Contracts/TheGatekeeper.Contracts.csproj", "TheGatekeeper.Contracts/"]
RUN dotnet restore "TheGatekeeper.Contracts/TheGatekeeper.Contracts.csproj"
COPY ["TheGatekeeper.Contracts/", "TheGatekeeper.Contracts/"]
RUN dotnet build "TheGatekeeper.Contracts/TheGatekeeper.Contracts.csproj" -c Release --no-restore
# Writes to /src/thegatekeeperfrontend/types (outputPath in tgconfig.json).
RUN dotnet-typegen generate -p "TheGatekeeper.Contracts"

FROM node:22-slim AS build
ENV NEXT_TELEMETRY_DISABLED=1
WORKDIR /app
COPY ["thegatekeeperfrontend/package.json", "thegatekeeperfrontend/package-lock.json", "./"]
RUN npm ci
COPY ["thegatekeeperfrontend/", "./"]
COPY --from=types /src/thegatekeeperfrontend/types ./types
RUN npm run build

# Runs as UID 101, which cannot bind ports below 1024, so nginx listens on 8080.
FROM nginxinc/nginx-unprivileged:1.30-alpine AS final
COPY nginx/conf/default.conf /etc/nginx/conf.d/default.conf
COPY --from=build /app/out /usr/share/nginx/html
RUN nginx -t
EXPOSE 8080
HEALTHCHECK --interval=30s --timeout=5s --start-period=5s --retries=3 \
    CMD wget -qO- http://127.0.0.1:8080/ > /dev/null || exit 1
