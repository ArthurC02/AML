ARG SDK=mcr.microsoft.com/dotnet/sdk:10.0
ARG RUNTIME=mcr.microsoft.com/dotnet/aspnet:10.0

FROM ${SDK} AS build
WORKDIR /repo
COPY . .
RUN dotnet restore src/Aml.Api/Aml.Api.csproj --locked-mode \
 && dotnet restore src/Aml.Platform/Aml.Platform.csproj --locked-mode \
 && dotnet publish src/Aml.Api/Aml.Api.csproj -c Release --no-restore -o /out/bank \
 && dotnet publish src/Aml.Platform/Aml.Platform.csproj -c Release --no-restore -o /out/platform

FROM ${RUNTIME} AS runtime
WORKDIR /app
RUN mkdir /data && chown $APP_UID /data
USER $APP_UID

FROM runtime AS bank
ENV Database__ConnectionString="Data Source=/data/aml.db"
COPY --from=build /out/bank .
ENTRYPOINT ["dotnet", "Aml.Api.dll"]

FROM runtime AS platform
ENV Database__ConnectionString="Data Source=/data/aml-platform.db"
COPY --from=build /out/platform .
ENTRYPOINT ["dotnet", "Aml.Platform.dll"]
