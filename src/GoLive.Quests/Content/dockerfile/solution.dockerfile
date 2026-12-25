FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# Packages change rarely, so they get their own layer.
COPY Kestrel.Bank.csproj .
RUN dotnet restore

COPY . .
RUN dotnet publish --no-restore -c Release -o /app

# No shell and no package manager. The extra in "extra" is ICU, which the SQL Server driver needs.
FROM mcr.microsoft.com/dotnet/aspnet:10.0-noble-chiseled-extra
WORKDIR /app
COPY --from=build /app .
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["dotnet", "Kestrel.Bank.dll"]
