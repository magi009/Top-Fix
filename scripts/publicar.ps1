# Publica una versión nueva de Top-Fix en GitHub Releases (magi009/Top-Fix).
# Los usuarios que instalaron Top-Fix con el instalador la reciben solos, por actualización automática.
#
# Requisitos (una sola vez):
#   - .NET 8 SDK
#   - vpk:  dotnet tool install -g vpk
#   - Un token de GitHub con permiso "Contents: write" sobre magi009/Top-Fix
#
# Uso (desde la carpeta raíz del proyecto):
#   $env:GITHUB_TOKEN = "tu_token"
#   .\scripts\publicar.ps1 -Version 1.1.4
#
# La versión debe ser MAYOR que la última publicada; si no, nadie recibe la actualización.

param(
    [Parameter(Mandatory = $true)][string]$Version,
    [string]$Token = $env:GITHUB_TOKEN
)

$ErrorActionPreference = "Stop"
$Repo = "https://github.com/magi009/Top-Fix"

if (-not $Token) { throw "Falta el token: define `$env:GITHUB_TOKEN o pasa -Token." }

Set-Location (Join-Path $PSScriptRoot "..")
if (Test-Path publish)  { Remove-Item publish -Recurse -Force }

Write-Host "1/4 Compilando Top-Fix $Version..." -ForegroundColor Cyan
dotnet publish src/TopFix/TopFix.csproj -c Release -r win-x64 --self-contained true -p:Version=$Version -o publish
if ($LASTEXITCODE -ne 0) { throw "La compilación falló." }

Write-Host "2/4 Bajando la versión anterior (para generar actualizaciones pequeñas)..." -ForegroundColor Cyan
vpk download github --repoUrl $Repo --token $Token
# Si todavía no hay ninguna release, este paso no encuentra nada y se sigue igual.

Write-Host "3/4 Empaquetando instalador y actualización..." -ForegroundColor Cyan
vpk pack --packId TopFix --packVersion $Version --packDir publish --mainExe TopFix.exe --packTitle "Top-Fix" --icon src/TopFix/icon.ico
if ($LASTEXITCODE -ne 0) { throw "El empaquetado falló." }

Write-Host "4/4 Publicando en GitHub Releases..." -ForegroundColor Cyan
vpk upload github --repoUrl $Repo --token $Token --publish --releaseName "Top-Fix $Version" --tag "v$Version"
if ($LASTEXITCODE -ne 0) { throw "La subida falló." }

Write-Host "Listo. Instalador para repartir: Releases\TopFix-win-Setup.exe" -ForegroundColor Green
