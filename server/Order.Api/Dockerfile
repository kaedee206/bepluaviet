FROM mcr.microsoft.com/dotnet/sdk:9.0 AS build
WORKDIR /src

COPY FoodOrder.Contracts/FoodOrder.Contracts.csproj FoodOrder.Contracts/
COPY FoodOrder.Data/FoodOrder.Data.csproj FoodOrder.Data/
COPY Order.Api/Order.Api.csproj Order.Api/
RUN dotnet restore Order.Api/Order.Api.csproj

COPY FoodOrder.Contracts/ FoodOrder.Contracts/
COPY FoodOrder.Data/ FoodOrder.Data/
COPY Order.Api/ Order.Api/
RUN dotnet publish Order.Api/Order.Api.csproj -c Release -o /app/publish --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:9.0
WORKDIR /app
COPY --from=build /app/publish .
ENV ASPNETCORE_URLS=http://+:8080
EXPOSE 8080
ENTRYPOINT ["dotnet", "Order.Api.dll"]
