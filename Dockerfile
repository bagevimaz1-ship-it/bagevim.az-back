# Build stage
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

COPY ["Bagevim.Api.csproj", "./"]
RUN dotnet restore "Bagevim.Api.csproj"

COPY . .
RUN dotnet publish "Bagevim.Api.csproj" -c Release -o /app/publish /p:UseAppHost=false

# Runtime stage
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final
WORKDIR /app
COPY --from=build /app/publish .

# Render dynamically sets PORT env variable (default 10000 or 5000)
ENV ASPNETCORE_ENVIRONMENT=Production
ENV PORT=10000
EXPOSE 10000

ENTRYPOINT ["dotnet", "Bagevim.Api.dll"]
