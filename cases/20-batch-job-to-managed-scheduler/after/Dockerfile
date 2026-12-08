# Build from the case folder:  docker build -f after/Dockerfile -t billing:after .
ARG RUNTIME_TAG=10.0-noble-chiseled-extra
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY after/src/Billing.Nightly/ .
RUN dotnet publish -c Release -o /app

# "chiseled": no shell, no package manager, a non-root user. "extra": with the time zone database, which the
# job needs to know when a day begins in Europe/Berlin.
FROM mcr.microsoft.com/dotnet/runtime:${RUNTIME_TAG}
WORKDIR /app
COPY --from=build /app .
USER $APP_UID
# Exec form: the job is process 1 and receives SIGTERM itself.
ENTRYPOINT ["dotnet", "Billing.Nightly.dll"]
