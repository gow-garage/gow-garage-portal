# =============================================================================
# Gow Garage — PORTAL. Imagem única: API .NET 10 + front (Vite) em wwwroot.
# Mesmo padrão dos módulos dos grupos; aqui o caminho público é "/" (sem prefixo).
# =============================================================================

# 1) Front — instala a gow-garage-ui (github:<owner>/gow-garage-ui#vX.Y.Z) e builda
FROM node:22-alpine AS front
# git: o npm precisa dele para instalar dependência "github:..."
RUN apk add --no-cache git
WORKDIR /front
COPY frontend/ ./
RUN if [ -f package-lock.json ]; then npm ci; else npm install --no-audit --no-fund; fi \
 && npx vite build --base /

# 2) API — publish do .NET 10
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS api
WORKDIR /src
COPY src/ ./
RUN dotnet publish Api/Api.csproj -c Release -o /app

# 3) Runtime (usuário não-root "app", UID 1654)
FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=api /app ./
COPY --from=front /front/dist ./wwwroot
ENV ASPNETCORE_HTTP_PORTS=8080 \
    ASPNETCORE_ENVIRONMENT=Production \
    Modulo=portal
EXPOSE 8080
USER $APP_UID
ENTRYPOINT ["dotnet", "Api.dll"]
