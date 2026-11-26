FROM mcr.microsoft.com/dotnet/sdk:10.0 AS builder

# set the working dir
WORKDIR /src

# copy the project files first so the restore layer is cached
COPY src/Crave.Analytics.Common/Crave.Analytics.Common.csproj src/Crave.Analytics.Common/
COPY src/Crave.Analytics.Infrastructure/Crave.Analytics.Infrastructure.csproj src/Crave.Analytics.Infrastructure/
COPY src/Crave.Analytics.Api/Crave.Analytics.Api.csproj src/Crave.Analytics.Api/

# restore what is in the NuGet packages needed by the app
RUN dotnet restore src/Crave.Analytics.Api/Crave.Analytics.Api.csproj

COPY . .

RUN dotnet publish src/Crave.Analytics.Api/Crave.Analytics.Api.csproj -c Release -o /app/publish

# stage 2

FROM mcr.microsoft.com/dotnet/aspnet:10.0

ENV ASPNETCORE_ENVIRONMENT=production

WORKDIR /app

# copy the published output from the builder stage
COPY --from=builder /app/publish .

EXPOSE 5000

USER app

ENTRYPOINT ["dotnet", "Crave.Analytics.Api.dll"]
