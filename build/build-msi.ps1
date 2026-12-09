<#
  Genera el instalador MSI.
    .\build\build-msi.ps1                 -> usa la versión del .csproj
    .\build\build-msi.ps1 -Version 1.2.0  -> fuerza una versión (lo usa GitHub Actions con el tag)
  Resultado: artifacts\msi\VisualizadorMD-<versión>-x64.msi
#>
param([string]$Version)
$ErrorActionPreference = 'Stop'

$repo    = Resolve-Path (Join-Path $PSScriptRoot '..')
$csproj  = Join-Path $repo 'src\VisualizadorMD\VisualizadorMD.csproj'
$wixproj = Join-Path $repo 'installer\VisualizadorMD.Installer.wixproj'
$appDir  = Join-Path $repo 'artifacts\publish\win-x64\'

if (-not $Version) { $Version = ([xml](Get-Content $csproj)).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1 }
if ($Version -notmatch '^\d+\.\d+\.\d+$') { throw "Versión inválida '$Version' (se espera x.y.z)" }
Write-Host "==> Versión $Version"

if (Test-Path $appDir) { Remove-Item $appDir -Recurse -Force }

Write-Host '==> Publicando la app (autocontenida, win-x64)'
dotnet publish $csproj -c Release -r win-x64 --self-contained true -p:Version=$Version -o $appDir --nologo
if ($LASTEXITCODE) { throw 'dotnet publish falló' }

Write-Host '==> Generando el MSI'
dotnet build $wixproj -c Release -p:Version=$Version -p:AppDir=$appDir --nologo
if ($LASTEXITCODE) { throw 'La generación del MSI falló' }

$msi = Join-Path $repo "artifacts\msi\VisualizadorMD-$Version-x64.msi"
Write-Host "==> Listo: $msi ($([math]::Round((Get-Item $msi).Length / 1MB, 1)) MB)"
