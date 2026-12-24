# The website and the manager on Linux. Build with the repository's main folder as the context:
#   docker build -f Docker/Dockerfile --target website -t torch2-website .
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY . .
# Shown by the programs, like the version of Build.ps1. Empty means 1.0.0.
ARG Torch2Version
RUN dotnet publish Torch2.Web/Torch2.Web.csproj -c Release -o /out/website \
 && dotnet publish Torch2.Manager/Torch2.Manager.csproj -c Release -o /out/manager

FROM mcr.microsoft.com/dotnet/runtime:10.0 AS manager
RUN install -d -o $APP_UID -g $APP_UID /data
ENV TORCH2_MANAGER_HOME=/data
WORKDIR /app
COPY --from=build /out/manager .
COPY LICENSE THIRD-PARTY-NOTICES.md LGPL-2.1.txt ./
USER $APP_UID
VOLUME /data
ENTRYPOINT ["./Torch2.Manager"]

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS website
RUN install -d -o $APP_UID -g $APP_UID /data
# HOME is where ASP.NET keeps the keys that logins are signed with. The empty HTTP_PORTS lets TORCH2_WEB_PORT count,
# because the base image sets it to 8080.
ENV TORCH2_HOME=/data \
    TORCH2_LOG_DIRECTORY=/data/Logs \
    TORCH2_HTTPS_REDIRECT=false \
    ASPNETCORE_HTTP_PORTS= \
    HOME=/data
WORKDIR /app
COPY --from=build /out/website .
COPY LICENSE THIRD-PARTY-NOTICES.md LGPL-2.1.txt ./
USER $APP_UID
VOLUME /data
EXPOSE 7076
ENTRYPOINT ["./Torch2.Web"]
