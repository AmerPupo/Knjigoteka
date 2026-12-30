# Deployed on its own, so it is built from this folder alone.
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY . .
RUN dotnet publish -c Release -o /app

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
EXPOSE 8080
ENV ASPNETCORE_URLS=http://+:8080/
# We log in to Postgres with a password; without this the driver looks for a Kerberos library the image lacks.
ENV PGGSSENCMODE=disable
COPY --from=build /app .
USER $APP_UID
ENTRYPOINT ["dotnet", "Knjigoteka.EmailService.dll"]
