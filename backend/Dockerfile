FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

COPY src/CallCenter.Api/CallCenter.Api.csproj src/CallCenter.Api/
RUN dotnet restore src/CallCenter.Api/CallCenter.Api.csproj

COPY src/ src/
RUN dotnet publish src/CallCenter.Api/CallCenter.Api.csproj -c Release -o /app/publish /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final
WORKDIR /app
COPY --from=build /app/publish .

ENV ASPNETCORE_URLS=http://+:8080
EXPOSE 8080
ENTRYPOINT ["dotnet", "CallCenter.Api.dll"]
