FROM mcr.microsoft.com/dotnet/sdk:9.0 AS build
WORKDIR /src

COPY FoodOrder.Contracts/FoodOrder.Contracts.csproj FoodOrder.Contracts/
COPY FoodOrder.Data/FoodOrder.Data.csproj FoodOrder.Data/
COPY Kitchen.Worker/Kitchen.Worker.csproj Kitchen.Worker/
RUN dotnet restore Kitchen.Worker/Kitchen.Worker.csproj

COPY FoodOrder.Contracts/ FoodOrder.Contracts/
COPY FoodOrder.Data/ FoodOrder.Data/
COPY Kitchen.Worker/ Kitchen.Worker/
RUN dotnet publish Kitchen.Worker/Kitchen.Worker.csproj -c Release -o /app/publish --no-restore

FROM mcr.microsoft.com/dotnet/runtime:9.0
WORKDIR /app
COPY --from=build /app/publish .
ENTRYPOINT ["dotnet", "Kitchen.Worker.dll"]
