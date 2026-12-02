# Build from the case folder:  docker build -f after/Dockerfile -t dispatch:after .
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY after/src/Dispatch.Worker/ .
RUN dotnet publish -c Release -o /app

# "chiseled": no shell, no package manager, a non-root user. "extra": with the culture data (ICU), which the worker
# needs to read and write German numbers. The worker has no HTTP endpoint, so the plain runtime image is enough.
FROM mcr.microsoft.com/dotnet/runtime:10.0-noble-chiseled-extra
WORKDIR /app
COPY --from=build /app .
USER $APP_UID
# Exec form: the worker is process 1 and receives SIGTERM itself.
ENTRYPOINT ["dotnet", "Dispatch.Worker.dll"]
