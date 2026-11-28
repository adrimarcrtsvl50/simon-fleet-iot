# Contexto de build: la carpeta backend/
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

COPY Directory.Build.props ./
COPY src/SimonFleet.Simulator/SimonFleet.Simulator.csproj src/SimonFleet.Simulator/
RUN dotnet restore src/SimonFleet.Simulator/SimonFleet.Simulator.csproj

COPY src/SimonFleet.Simulator/ src/SimonFleet.Simulator/
RUN dotnet publish src/SimonFleet.Simulator/SimonFleet.Simulator.csproj -c Release -o /app --no-restore

FROM mcr.microsoft.com/dotnet/runtime:10.0
WORKDIR /app
COPY --from=build /app ./
USER $APP_UID
ENTRYPOINT ["dotnet", "SimonFleet.Simulator.dll"]
