FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS base
WORKDIR /app
EXPOSE 8080
ENV ASPNETCORE_URLS=http://+:8080/
# We log in to Postgres with a password; without this the driver looks for a Kerberos library the image lacks.
ENV PGGSSENCMODE=disable

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY . .

FROM build AS publish
RUN dotnet publish "Knjigoteka.WebAPI/Knjigoteka.WebAPI.csproj" -c Release -o /app

FROM base AS final
WORKDIR /app
COPY --from=publish /app .
COPY Knjigoteka.WebAPI/wwwroot ./wwwroot

ENTRYPOINT ["dotnet", "Knjigoteka.WebAPI.dll"]