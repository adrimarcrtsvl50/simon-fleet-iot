# Contexto de build: la carpeta backend/
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# Primero solo los .csproj: la capa de restore se reutiliza mientras no cambien las dependencias.
COPY Directory.Build.props ./
COPY src/SimonFleet.Core/SimonFleet.Core.csproj src/SimonFleet.Core/
COPY src/SimonFleet.Api/SimonFleet.Api.csproj src/SimonFleet.Api/
RUN dotnet restore src/SimonFleet.Api/SimonFleet.Api.csproj

COPY src/SimonFleet.Core/ src/SimonFleet.Core/
COPY src/SimonFleet.Api/ src/SimonFleet.Api/
RUN dotnet publish src/SimonFleet.Api/SimonFleet.Api.csproj -c Release -o /app --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app ./
ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080
# Usuario sin privilegios que ya traen las imágenes oficiales de .NET.
USER $APP_UID
ENTRYPOINT ["dotnet", "SimonFleet.Api.dll"]
