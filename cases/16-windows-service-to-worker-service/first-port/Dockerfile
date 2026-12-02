# The first port in the default runtime image. Kept in the repository because the tests are run against it too,
# to show what fails. Build from the case folder:  docker build -f first-port/Dockerfile -t dispatch:first-port .
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY first-port/src/Dispatch.Worker/ .
RUN dotnet publish -c Release -o /app

FROM mcr.microsoft.com/dotnet/runtime:10.0
WORKDIR /app
COPY --from=build /app .
ENTRYPOINT ["dotnet", "Dispatch.Worker.dll"]
