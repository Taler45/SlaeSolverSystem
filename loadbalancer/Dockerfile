FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY loadbalancer/ loadbalancer/
RUN dotnet publish loadbalancer/LoadBalancer.API/LoadBalancer.API.csproj -c Release -o /app

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app/loadbalancer/LoadBalancer.API
COPY --from=build /app .
COPY frontend/ /app/frontend/
ENV ASPNETCORE_URLS=http://+:8080
ENTRYPOINT ["dotnet", "LoadBalancer.API.dll"]