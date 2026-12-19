
# Runtime image
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS base
USER $APP_UID
WORKDIR /app
EXPOSE 8080
EXPOSE 8081

# Build image
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
ARG BUILD_CONFIGURATION=Release
WORKDIR /src

# Copy all repositories
COPY CartService/ ./CartService/
COPY migApp.Shared/ ./migApp.Shared/
COPY migApp.Contracts/ ./migApp.Contracts/

# Restore dependencies
RUN dotnet restore "CartService/CartService.Api/CartService.Api.csproj"

# Publish application
FROM build AS publish
ARG BUILD_CONFIGURATION=Release

RUN dotnet publish "CartService/CartService.Api/CartService.Api.csproj" \
    -c $BUILD_CONFIGURATION \
    --no-restore \
    -o /app/publish \
    /p:UseAppHost=false

# Final image
FROM base AS final
WORKDIR /app
COPY --from=publish /app/publish .
ENTRYPOINT ["dotnet", "CartService.Api.dll"]
