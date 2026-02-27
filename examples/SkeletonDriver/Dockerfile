FROM mcr.microsoft.com/dotnet/sdk:9.0 AS build
WORKDIR /src
COPY . .
RUN dotnet publish examples/SkeletonDriver/SkeletonDriver.csproj -c Release -o /app

FROM mcr.microsoft.com/dotnet/aspnet:9.0
WORKDIR /app
COPY --from=build /app .

ENV Driver__SiteId=YOUR_SITE_ID
ENV Driver__DriverId=skeleton-driver
ENV Driver__ApiKey=YOUR_API_KEY
ENV Driver__CloudUrl=https://your-bizenergy-instance.com

ENTRYPOINT ["dotnet", "SkeletonDriver.dll"]
