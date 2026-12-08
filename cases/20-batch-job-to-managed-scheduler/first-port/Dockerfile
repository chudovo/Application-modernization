# Build from the case folder:  docker build -f first-port/Dockerfile -t billing:first-port .
ARG RUNTIME_TAG=10.0
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY first-port/src/Billing.Nightly/ .
RUN dotnet publish -c Release -o /app

FROM mcr.microsoft.com/dotnet/runtime:${RUNTIME_TAG}
WORKDIR /app
COPY --from=build /app .
ENTRYPOINT ["dotnet", "Billing.Nightly.dll"]
