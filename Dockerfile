# One image with the API and the built UI, served from the same origin (the session cookie needs it).
#   docker build -t categoryapi .
#   docker run --rm -p 8080:8080 --env-file CategoryApi/.env categoryapi
# Locally the cookie is Secure (Production), so sign-in only works behind HTTPS. See docs/plans/deployment.md.

FROM node:24-bookworm-slim AS web
WORKDIR /web
COPY web/package.json web/package-lock.json ./
RUN npm ci
COPY web/ ./
RUN npm run build

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS api
WORKDIR /src
COPY CategoryApi/CategoryApi.csproj CategoryApi/
RUN dotnet restore CategoryApi/CategoryApi.csproj
COPY CategoryApi/ CategoryApi/
RUN dotnet publish CategoryApi/CategoryApi.csproj -c Release -o /app --no-restore

# The Ubuntu image rather than chiseled, because Magick.NET loads native libraries.
FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=api /app ./
COPY --from=web /web/dist ./wwwroot
# Cloud Run's default port. The image's non-root user (APP_UID, 1654) owns nothing here but runs it.
ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080
USER $APP_UID
ENTRYPOINT ["dotnet", "CategoryApi.dll"]
