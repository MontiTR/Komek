# ---------- build ----------
FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src
COPY HelpApp.csproj ./
RUN dotnet restore
COPY . .
RUN dotnet publish HelpApp.csproj -c Release -o /app --no-restore /p:UseAppHost=false

# ---------- runtime ----------
FROM mcr.microsoft.com/dotnet/aspnet:8.0 AS final
WORKDIR /app
RUN apt-get update && apt-get install -y --no-install-recommends curl && rm -rf /var/lib/apt/lists/* \
    && mkdir -p /data && chown app:app /data
COPY --from=build --chown=app:app /app .
USER app
ENV ASPNETCORE_ENVIRONMENT=Production \
    PORT=8080 \
    DB_PATH=/data/komek.db \
    DOTNET_gcServer=0
VOLUME ["/data"]
EXPOSE 8080
HEALTHCHECK --interval=30s --timeout=5s --start-period=20s --retries=3 CMD curl -fs http://localhost:8080/health || exit 1
ENTRYPOINT ["dotnet", "HelpApp.dll"]
