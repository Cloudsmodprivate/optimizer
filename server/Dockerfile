# Cloud Modz Server — imagen Linux para Render.
# El cliente es WPF (solo Windows); el servidor es ASP.NET Core y corre en Linux sin cambios.
# Build multi-etapa: compila con el SDK y la imagen final solo lleva el runtime de ASP.NET Core.

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# Contexto de compilación = raíz del repositorio (ver render.yaml: dockerContext).
# Se copian primero los archivos de compilación para aprovechar la caché de capas de Docker.
# Directory.Packages.props es obligatorio: las versiones de los paquetes están centralizadas ahí y sin él
# `dotnet restore` falla con NU1008 (no se definen versiones en los PackageReference).
COPY Directory.Build.props Directory.Packages.props CloudModzOptimizer.slnx ./
COPY server/CloudModz.Server/CloudModz.Server.csproj server/CloudModz.Server/
RUN dotnet restore server/CloudModz.Server/CloudModz.Server.csproj -r linux-x64

COPY server/CloudModz.Server/ server/CloudModz.Server/
# RID linux-x64 explícito: así el nativo de SQLite (libe_sqlite3.so) queda en la raíz de la publicación
# en lugar de en runtimes/*, donde el cargador de ensamblados no lo encontraría.
RUN dotnet publish server/CloudModz.Server/CloudModz.Server.csproj \
        -c Release \
        -r linux-x64 \
        --self-contained false \
        --no-restore \
        -o /app/publish \
        /p:UseAppHost=false \
        /p:DebugType=none

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app

# El runtime de .NET incluye la cultura completa; sin ICU, InvariantGlobalization=false falla al arrancar.
ENV DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=false \
    ASPNETCORE_ENVIRONMENT=Production \
    ASPNETCORE_HTTP_PORTS=8080 \
    DOTNET_NOLOGO=1 \
    DOTNET_CLI_TELEMETRY_OPTOUT=1 \
    CLOUDMODZ_DATA_DIR=/app/data

COPY --from=build /app/publish ./

# La carpeta de datos debe existir y pertenecer al usuario sin privilegios antes de bajar de root:
# /var no es escribible por APP_UID y crear el directorio en tiempo de ejecución da UnauthorizedAccessException.
# Con disco persistente en Render basta montarlo en /app/data (ver render.yaml).
RUN mkdir -p /app/data && chown -R $APP_UID:$APP_UID /app/data

# Render enruta al contenedor por el puerto 8080 → déjalo fijo y sin privilegios.
EXPOSE 8080
USER $APP_UID
ENTRYPOINT ["dotnet", "CloudModz.Server.dll"]
