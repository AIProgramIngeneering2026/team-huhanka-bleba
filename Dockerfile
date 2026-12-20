# Build stage
FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src

COPY ["GrafanaReports.API/GrafanaReports.API.csproj", "GrafanaReports.API/"]
COPY ["GrafanaReports.Application/GrafanaReports.Application.csproj", "GrafanaReports.Application/"]
COPY ["GrafanaReports.Domain/GrafanaReports.Domain.csproj", "GrafanaReports.Domain/"]
COPY ["GrafanaReports.Infrastructure/GrafanaReports.Infrastructure.csproj", "GrafanaReports.Infrastructure/"]
COPY ["GrafanaReports.Worker/GrafanaReports.Worker.csproj", "GrafanaReports.Worker/"]

RUN dotnet restore "GrafanaReports.API/GrafanaReports.API.csproj"

COPY . .
WORKDIR /src/GrafanaReports.API
RUN dotnet build "GrafanaReports.API.csproj" -c Release -o /app/build

# Publish stage
FROM build AS publish
RUN dotnet publish "GrafanaReports.API.csproj" -c Release -o /app/publish \
    -p:UseAppHost=false

# Worker publish
WORKDIR /src/GrafanaReports.Worker
RUN dotnet publish "GrafanaReports.Worker.csproj" -c Release -o /app/worker_publish \
    -p:UseAppHost=false

# Runtime stage
# API и Worker лежат в разных каталогах: у них разные наборы зависимостей,
# и в одном каталоге более старые сборки одного и того же Assembly
# заменяли более новые у другого приложения (FileNotFoundException при старте).
FROM mcr.microsoft.com/dotnet/aspnet:8.0 AS final
WORKDIR /app

COPY --from=publish /app/publish /app/api
COPY --from=publish /app/worker_publish /app/worker

EXPOSE 8080

ENV ASPNETCORE_URLS=http://+:8080
ENV ASPNETCORE_ENVIRONMENT=Production

# Run the API by default; override with docker-compose command for Worker
# (Worker: "dotnet", "/app/worker/GrafanaReports.Worker.dll")
ENTRYPOINT ["dotnet", "/app/api/GrafanaReports.API.dll"]
