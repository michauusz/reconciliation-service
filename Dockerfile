# One file for all images, because they share most of the build. Choose one with --target: api, worker or sample-data.

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS source
WORKDIR /source

# Only what the restore needs: as long as no package changes, Docker reuses this step.
COPY global.json Directory.Build.props Directory.Packages.props .editorconfig ./
COPY src/Reconciliation.Domain/*.csproj src/Reconciliation.Domain/
COPY src/Reconciliation.Application/*.csproj src/Reconciliation.Application/
COPY src/Reconciliation.Infrastructure/*.csproj src/Reconciliation.Infrastructure/
COPY src/Reconciliation.Hosting/*.csproj src/Reconciliation.Hosting/
COPY src/Reconciliation.Api/*.csproj src/Reconciliation.Api/
COPY src/Reconciliation.Worker/*.csproj src/Reconciliation.Worker/
COPY tools/Reconciliation.DataGenerator/*.csproj tools/Reconciliation.DataGenerator/
RUN dotnet restore src/Reconciliation.Api \
 && dotnet restore src/Reconciliation.Worker \
 && dotnet restore tools/Reconciliation.DataGenerator

COPY src src
COPY tools tools

FROM source AS publish-api
RUN dotnet publish src/Reconciliation.Api --configuration Release --no-restore --output /app

FROM source AS publish-worker
RUN dotnet publish src/Reconciliation.Worker --configuration Release --no-restore --output /app

FROM source AS publish-sample-data
RUN dotnet publish tools/Reconciliation.DataGenerator --configuration Release --no-restore --output /app

# The images that run contain ASP.NET Core, but no SDK and no source code, and they do not run as root.
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
USER $APP_UID

FROM runtime AS api
COPY --from=publish-api /app .
ENTRYPOINT ["dotnet", "Reconciliation.Api.dll"]

FROM runtime AS worker
COPY --from=publish-worker /app .
ENTRYPOINT ["dotnet", "Reconciliation.Worker.dll"]

FROM runtime AS sample-data
COPY --from=publish-sample-data /app .
ENTRYPOINT ["dotnet", "Reconciliation.DataGenerator.dll"]
