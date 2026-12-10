FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

COPY JobRadar.csproj ./
RUN dotnet restore JobRadar.csproj

COPY Program.cs appsettings.json ./
COPY Pages/ Pages/
COPY Services/ Services/
COPY wwwroot/ wwwroot/
RUN dotnet publish JobRadar.csproj --configuration Release --no-restore --output /out -p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
ENV ASPNETCORE_HTTP_PORTS=10000
EXPOSE 10000

COPY --from=build /out/ ./
RUN mkdir -p App_Data && chown "$APP_UID" App_Data
USER $APP_UID
ENTRYPOINT ["dotnet", "JobRadar.dll"]
