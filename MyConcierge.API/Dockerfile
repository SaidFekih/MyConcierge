# Image de construction : compile et publie l'API
FROM mcr.microsoft.com/dotnet/sdk:8.0 AS construction
WORKDIR /source
COPY . .
RUN dotnet publish MyConcierge.Presentation/MyConcierge.Presentation.csproj -c Release -o /app

# Image finale : seulement ce qu'il faut pour exécuter l'API
FROM mcr.microsoft.com/dotnet/aspnet:8.0
WORKDIR /app
COPY --from=construction /app .

# L'hébergeur (Render) donne le port à utiliser dans la variable PORT
CMD ["sh", "-c", "ASPNETCORE_URLS=http://+:${PORT:-8080} dotnet MyConcierge.Presentation.dll"]
