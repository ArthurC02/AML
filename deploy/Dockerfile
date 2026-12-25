# The two hosts of the split (docs/feature/system-overview.md#deployment), built from one context: the repository root.
#   docker build -f deploy/Dockerfile --target bank     -t aml-bank .
#   docker build -f deploy/Dockerfile --target platform -t aml-platform .
# global.json is not in the context (.dockerignore), so the image's own SDK builds.
# The base image tags float: each build takes the current 10.0 patch release, so rebuild to take its security fixes. They
# are not pinned by digest; nothing here rebuilds them on a schedule (CI builds both to show that they build, and publishes neither).
ARG SDK=mcr.microsoft.com/dotnet/sdk:10.0
ARG RUNTIME=mcr.microsoft.com/dotnet/aspnet:10.0

FROM ${SDK} AS build
WORKDIR /repo
COPY . .
# The lock files decide every package version, as in CI.
RUN dotnet restore src/Aml.Api/Aml.Api.csproj --locked-mode \
 && dotnet restore src/Aml.Platform/Aml.Platform.csproj --locked-mode \
 && dotnet publish src/Aml.Api/Aml.Api.csproj -c Release --no-restore -o /out/bank \
 && dotnet publish src/Aml.Platform/Aml.Platform.csproj -c Release --no-restore -o /out/platform

FROM ${RUNTIME} AS runtime
# The image's unprivileged user; the hosts listen on 8080 (the image's default).
USER $APP_UID
WORKDIR /app

# On-premises: Cases, the list index, comparison, decision, the Case report. Its database is a file under /data (a volume).
FROM runtime AS bank
USER root
RUN mkdir /data && chown $APP_UID /data
USER $APP_UID
ENV Database__ConnectionString="Data Source=/data/aml.db"
COPY --from=build /out/bank .
ENTRYPOINT ["dotnet", "Aml.Api.dll"]

# The public-data platform: reads public text and keeps nothing of a readText request; it keeps the received pages (public
# data, readUrls) and their fetch jobs in its own database, a file under /data (a volume). The rest of its file system is read-only.
FROM runtime AS platform
USER root
RUN mkdir /data && chown $APP_UID /data
USER $APP_UID
ENV Database__ConnectionString="Data Source=/data/aml-platform.db"
COPY --from=build /out/platform .
ENTRYPOINT ["dotnet", "Aml.Platform.dll"]
