#Requires -Version 5.1
<#
.SYNOPSIS
    Compila, prueba y publica los binarios de Cloud Modz Optimizer.

.DESCRIPTION
    Ejecuta la secuencia completa en este orden y se detiene en el primer fallo:
      1. Compilación de la solución en Release, sin avisos.
      2. Pruebas del cliente (src/CloudModz.Tests).
      3. Pruebas del servidor (server/CloudModz.Server.Tests).
      4. Publicación del cliente en dist/CloudModzOptimizer.exe.
      5. Publicación del actualizador en dist/updater/CloudModzUpdater.exe.
      6. Impresión de tamaños y SHA-256 de cada binario.

.PARAMETER SkipTests
    Publica sin ejecutar las pruebas. No se recomienda para una release.

.EXAMPLE
    .\scripts\publicar.ps1
#>
[CmdletBinding()]
param([switch]$SkipTests)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$dotnet = Join-Path $env:ProgramFiles 'dotnet\dotnet.exe'
if (-not (Test-Path -LiteralPath $dotnet)) { $dotnet = 'dotnet' }

function Invoke-Step([string]$title, [scriptblock]$action) {
    Write-Host ""
    Write-Host "== $title" -ForegroundColor Cyan
    & $action
    if ($LASTEXITCODE -ne 0) { throw "$title falló con código $LASTEXITCODE." }
}

Push-Location $root
try {
    Invoke-Step 'Compilando la solución (Release)' {
        & $dotnet build CloudModzOptimizer.slnx -c Release -v q --nologo -nodeReuse:false
    }

    if (-not $SkipTests) {
        Invoke-Step 'Pruebas del cliente' {
            & $dotnet run --project src\CloudModz.Tests\CloudModz.Tests.csproj -c Release --no-build
        }
        Invoke-Step 'Pruebas del servidor' {
            & $dotnet test server\CloudModz.Server.Tests\CloudModz.Server.Tests.csproj -c Release --no-build --nologo
        }
    }

    Invoke-Step 'Publicando el cliente' {
        & $dotnet publish src\CloudModz.App\CloudModz.App.csproj -c Release -r win-x64 --self-contained true `
            -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
            -p:EnableCompressionInSingleFile=true -p:DebugType=none -o dist
    }

    Invoke-Step 'Publicando el actualizador' {
        & $dotnet publish src\CloudModz.Updater\CloudModz.Updater.csproj -c Release -r win-x64 --self-contained true `
            -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
            -p:PublishTrimmed=false -p:DebugType=none -o dist\updater
    }

    Remove-Item -LiteralPath (Join-Path $root 'dist\diagnostico.txt') -Force -ErrorAction SilentlyContinue

    Write-Host ""
    Write-Host "== Binarios publicados" -ForegroundColor Cyan
    Get-ChildItem -Path (Join-Path $root 'dist') -Recurse -File -Filter *.exe | ForEach-Object {
        $hash = (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash
        "{0,-24} {1,12:N0} bytes  {2}" -f $_.Name, $_.Length, $hash
    }
}
finally {
    Pop-Location
}
