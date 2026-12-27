# See https://aka.ms/customizecontainer to learn how to customize your debug container and how Visual Studio uses this Dockerfile to build your images for faster debugging.

# This stage is used when running from VS in fast mode (Default for Debug configuration)
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS base
USER $APP_UID
WORKDIR /app
EXPOSE 8080
EXPOSE 8081
# We log in to Postgres with a password; without this the driver looks for a Kerberos library the image lacks.
ENV PGGSSENCMODE=disable


# This stage is used to build the service project
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
ARG BUILD_CONFIGURATION=Release
WORKDIR /src
COPY ["Knjigoteka.WebAPI/Knjigoteka.WebAPI.csproj", "Knjigoteka.WebAPI/"]
RUN dotnet restore "./Knjigoteka.WebAPI/Knjigoteka.WebAPI.csproj"
COPY . .
WORKDIR "/src/Knjigoteka.WebAPI"
RUN dotnet build "./Knjigoteka.WebAPI.csproj" -c $BUILD_CONFIGURATION -o /app/build

# This stage is used to publish the service project to be copied to the final stage
FROM build AS publish
ARG BUILD_CONFIGURATION=Release
RUN dotnet publish "./Knjigoteka.WebAPI.csproj" -c $BUILD_CONFIGURATION -o /app/publish /p:UseAppHost=false

# This stage is used in production or when running from VS in regular mode (Default when not using the Debug configuration)
FROM base AS final
WORKDIR /app
COPY --from=publish /app/publish .
ENTRYPOINT ["dotnet", "Knjigoteka.WebAPI.dll"]