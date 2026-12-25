# The web client. Angular writes its output to ../GoLive.Api/wwwroot.
FROM node:22-bookworm-slim AS web
WORKDIR /src/golive-web
COPY src/golive-web/package.json src/golive-web/package-lock.json ./
RUN npm ci --no-audit --no-fund
COPY src/golive-web .
RUN npm run build

# The API. Packages change rarely, so they get their own layer.
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /repo
COPY Directory.Build.props Directory.Packages.props ./
COPY src/GoLive.Api/GoLive.Api.csproj src/GoLive.Api/
COPY src/GoLive.Bank/GoLive.Bank.csproj src/GoLive.Bank/
COPY src/GoLive.InternalSystems/GoLive.InternalSystems.csproj src/GoLive.InternalSystems/
COPY src/GoLive.Quests/GoLive.Quests.csproj src/GoLive.Quests/
COPY src/GoLive.Studio/GoLive.Studio.csproj src/GoLive.Studio/
RUN dotnet restore src/GoLive.Api
COPY src src
COPY --from=web /src/GoLive.Api/wwwroot src/GoLive.Api/wwwroot
RUN dotnet publish src/GoLive.Api --no-restore -c Release -o /app && mkdir /data

# No shell and no package manager. "extra" adds ICU, which the SQL Server driver needs.
FROM mcr.microsoft.com/dotnet/aspnet:10.0-noble-chiseled-extra
WORKDIR /app
COPY --from=build /app .
COPY --from=build --chown=1654:1654 /data /data
ENV Urls=http://+:8080 GoLive__Data=/data DOTNET_EnableDiagnostics=0
USER 1654
VOLUME /data
EXPOSE 8080
ENTRYPOINT ["dotnet", "GoLive.Api.dll"]
