#Requires -Version 5.1
<#
.SYNOPSIS
    Publica una versión de Cloud Modz Optimizer como GitHub Release verificable.

.DESCRIPTION
    Empaqueta los binarios publicados, calcula sus hashes y crea la release en el repositorio
    configurado con el cuerpo en el formato que lee el servidor:

        Version: 1.2.0
        SHA256: <hash del paquete CloudModzOptimizer.exe>

    El servidor usa la última release publicada y no borrador; el cliente descarga solo a través
    del servidor para que el token de GitHub nunca salga del servidor.

.PARAMETER Version
    Versión SemVer de la release (por ejemplo 1.1.0).

.PARAMETER Notes
    Ruta de un archivo con las notas de la versión. Si no se indica, se genera un cuerpo mínimo.

.PARAMETER Draft
    Crea la release como borrador (no visible para los clientes).

.PARAMETER Prerelease
    Marca la release como preliminar.

.EXAMPLE
    .\scripts\crear-release.ps1 -Version 1.1.0 -Notes docs\novedades-1.1.0.md
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [ValidatePattern('^\d+\.\d+\.\d+([-.][0-9A-Za-z.-]+)?$')]
    [string]$Version,

    [string]$Notes,
    [switch]$Draft,
    [switch]$Prerelease
)

$ErrorActionPreference = 'Stop'
$repo = 'Cloudsmodprivate/optimizer'
$root = Split-Path -Parent $PSScriptRoot

function Assert-Tool([string]$name) {
    if (-not (Get-Command $name -ErrorAction SilentlyContinue)) {
        throw "Falta la herramienta '$name' en el PATH."
    }
}

Assert-Tool 'git'
Assert-Tool 'gh'

$appExe = Join-Path $root 'dist\CloudModzOptimizer.exe'
$updaterExe = Join-Path $root 'dist\updater\CloudModzUpdater.exe'
foreach ($file in @($appExe, $updaterExe)) {
    if (-not (Test-Path -LiteralPath $file)) {
        throw "No existe $file. Publica antes con scripts\publicar.ps1."
    }
}

$stage = Join-Path ([System.IO.Path]::GetTempPath()) ('cloudmodz-release-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $stage -Force | Out-Null

try {
    $appTarget = Join-Path $stage 'CloudModzOptimizer.exe'
    $updaterTarget = Join-Path $stage 'CloudModzUpdater.exe'
    Copy-Item -LiteralPath $appExe -Destination $appTarget -Force
    Copy-Item -LiteralPath $updaterExe -Destination $updaterTarget -Force

    $appHash = (Get-FileHash -LiteralPath $appTarget -Algorithm SHA256).Hash
    $updaterHash = (Get-FileHash -LiteralPath $updaterTarget -Algorithm SHA256).Hash
    $appSize = (Get-Item -LiteralPath $appTarget).Length
    $updaterSize = (Get-Item -LiteralPath $updaterTarget).Length

    $sums = Join-Path $stage 'SHA256SUMS.txt'
    Set-Content -LiteralPath $sums -Encoding ASCII -Value @(
        "$appHash  CloudModzOptimizer.exe"
        "$updaterHash  CloudModzUpdater.exe"
    )

    $body = if ($Notes -and (Test-Path -LiteralPath $Notes)) {
        Get-Content -LiteralPath $Notes -Raw -Encoding UTF8
    } else {
        "## Cloud Modz Optimizer $Version`n`n- Actualización publicada desde el repositorio oficial."
    }

    $body = @"
Version: $Version
SHA256: $appHash
UpdaterSHA256: $updaterHash

$($body.Trim())
"@

    Write-Host "Versión: $Version" -ForegroundColor Cyan
    Write-Host "  CloudModzOptimizer.exe $appSize bytes  SHA256 $appHash"
    Write-Host "  CloudModzUpdater.exe   $updaterSize bytes  SHA256 $updaterHash"

    $args = @(
        'release', 'create', "v$Version",
        $appTarget, $updaterTarget, $sums,
        '--repo', $repo,
        '--title', "Cloud Modz Optimizer $Version",
        '--notes', $body
    )
    if ($Draft) { $args += '--draft' }
    if ($Prerelease) { $args += '--prerelease' }

    & gh @args
    if ($LASTEXITCODE -ne 0) { throw "gh release create terminó con código $LASTEXITCODE." }

    Write-Host "Release v$Version publicada en https://github.com/$repo/releases" -ForegroundColor Green
}
finally {
    Remove-Item -LiteralPath $stage -Recurse -Force -ErrorAction SilentlyContinue
}
