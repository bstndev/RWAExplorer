# syntax=docker/dockerfile:1

# ---- build -------------------------------------------------------------------------------------
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# Restore first, from the project files only: this layer is reused until a package changes.
# .editorconfig carries the analyzer settings (generated EF migrations are excluded): without it the build fails.
COPY global.json Directory.Build.props Directory.Packages.props .editorconfig ./
COPY src/RwaExplorer.Core/RwaExplorer.Core.csproj src/RwaExplorer.Core/
COPY src/RwaExplorer.Infrastructure/RwaExplorer.Infrastructure.csproj src/RwaExplorer.Infrastructure/
COPY src/RwaExplorer.Web/RwaExplorer.Web.csproj src/RwaExplorer.Web/
RUN dotnet restore src/RwaExplorer.Web/RwaExplorer.Web.csproj

COPY src/ src/
# The shipped database (src/RwaExplorer.Web/seed/*.db) is part of src/ and goes to the publish folder.
RUN dotnet publish src/RwaExplorer.Web/RwaExplorer.Web.csproj \
    --configuration Release --no-restore --output /app/publish /p:UseAppHost=false

# ---- runtime -----------------------------------------------------------------------------------
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final
WORKDIR /app

# /data holds the live SQLite database (plus its WAL and the pre-migration backups).
# It is a volume: the database survives container updates. The "app" user ships with the image.
RUN mkdir /data && chown app:app /data
VOLUME /data

COPY --from=build /app/publish .

ENV ASPNETCORE_HTTP_PORTS=8080 \
    ConnectionStrings__Default="Data Source=/data/rwaexplorer.db"

USER app
EXPOSE 8080
ENTRYPOINT ["dotnet", "RwaExplorer.Web.dll"]
