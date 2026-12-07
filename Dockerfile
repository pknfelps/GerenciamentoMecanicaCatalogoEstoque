# syntax=docker/dockerfile:1

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

COPY src/GerenciamentoMecanicaCatalogoEstoque/GerenciamentoMecanicaCatalogoEstoque.csproj src/GerenciamentoMecanicaCatalogoEstoque/
RUN dotnet restore src/GerenciamentoMecanicaCatalogoEstoque/GerenciamentoMecanicaCatalogoEstoque.csproj

COPY src/ src/
RUN dotnet publish src/GerenciamentoMecanicaCatalogoEstoque/GerenciamentoMecanicaCatalogoEstoque.csproj \
    -c Release -o /app/publish --no-restore -p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app

COPY --from=build /app/publish ./
COPY deploy/certificates/rds-ca.pem ./certificates/rds-ca.pem

ENV ASPNETCORE_HTTP_PORTS=8080 \
    DOTNET_EnableDiagnostics=0
EXPOSE 8080

USER $APP_UID
ENTRYPOINT ["dotnet", "GerenciamentoMecanicaCatalogoEstoque.dll"]
