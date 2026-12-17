FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

COPY src/CallCenter.Contracts/CallCenter.Contracts.csproj src/CallCenter.Contracts/
COPY src/CallCenter.Realtime/CallCenter.Realtime.csproj src/CallCenter.Realtime/
COPY src/CallCenter.PbxEdge/CallCenter.PbxEdge.csproj src/CallCenter.PbxEdge/
COPY src/CallCenter.Core/CallCenter.Core.csproj src/CallCenter.Core/
RUN dotnet restore src/CallCenter.Core/CallCenter.Core.csproj

COPY src/ src/
RUN dotnet publish src/CallCenter.Core/CallCenter.Core.csproj -c Release -o /app/publish /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final
WORKDIR /app
COPY --from=build /app/publish .

ENV ASPNETCORE_URLS=http://+:8080
EXPOSE 8080
ENTRYPOINT ["dotnet", "CallCenter.Core.dll"]
