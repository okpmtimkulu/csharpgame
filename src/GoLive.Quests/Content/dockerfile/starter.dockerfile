FROM mcr.microsoft.com/dotnet/sdk
WORKDIR /app

COPY . .
RUN dotnet publish Kestrel.Bank.csproj -c Release -o out

ENV BANK_DB_PASSWORD=Kestrel123!
EXPOSE 8080
ENTRYPOINT dotnet out/Kestrel.Bank.dll
