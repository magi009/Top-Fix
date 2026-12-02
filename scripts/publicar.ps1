# Prepara una versión probada de Top-Fix como borrador privado para los usuarios.
# El borrador no aparece en el feed de actualizaciones. El administrador lo publica desde Top-Fix Admin
# después de instalarlo y verificarlo.
#
# Requisitos:
#   - .NET 8 SDK
#   - vpk: dotnet tool install -g vpk
#   - GitHub CLI: gh auth login
#   - GITHUB_TOKEN con Contents: write (se usa para crear el borrador de release)
#
# Uso:
#   $env:GITHUB_TOKEN = "tu_token"
#   .\scripts\publicar.ps1 -Version 1.1.4

param(
    [Parameter(Mandatory = $true)][string]$Version,
    [string]$Token = $env:GITHUB_TOKEN
)

$ErrorActionPreference = "Stop"
$OwnerRepo = "magi009/Top-Fix"
$RepoUrl = "https://github.com/$OwnerRepo"

if ($Version -notmatch '^\d+\.\d+\.\d+(\.\d+)?$') { throw "Usa una versión como 1.2.3." }
if (-not $Token) { throw "Falta GITHUB_TOKEN para descargar el feed previo de Velopack." }
if (-not (Get-Command gh -ErrorAction SilentlyContinue)) { throw "Instala GitHub CLI y ejecuta gh auth login." }

Set-Location (Join-Path $PSScriptRoot "..")
if (Test-Path publish) { Remove-Item publish -Recurse -Force }

Write-Host "1/5 Ejecutando pruebas de Top-Fix..." -ForegroundColor Cyan
dotnet test tests/TopFix.Tests/TopFix.Tests.csproj -c Release
if ($LASTEXITCODE -ne 0) { throw "Las pruebas fallaron; no se creó ningún release." }

Write-Host "2/5 Compilando Top-Fix $Version..." -ForegroundColor Cyan
dotnet publish src/TopFix/TopFix.csproj -c Release -r win-x64 --self-contained true -p:Version=$Version -o publish
if ($LASTEXITCODE -ne 0) { throw "La compilación falló." }

Write-Host "3/5 Bajando el feed actual de Velopack (si existe)..." -ForegroundColor Cyan
$ExistingRelease = gh release list --repo $OwnerRepo --exclude-drafts --limit 1
if ($LASTEXITCODE -ne 0) { throw "No se pudo consultar GitHub Releases." }
if ($ExistingRelease) {
    vpk download github --repoUrl $RepoUrl --token $Token
    if ($LASTEXITCODE -ne 0) { throw "No se pudo descargar el feed existente." }
}
else {
    Write-Host "No hay una versión publicada: se preparará el primer feed." -ForegroundColor Yellow
}

Write-Host "4/5 Empaquetando instalador y actualización..." -ForegroundColor Cyan
vpk pack --packId TopFix --packVersion $Version --packDir publish --mainExe TopFix.exe --packTitle "Top-Fix" --icon src/TopFix/icon.ico
if ($LASTEXITCODE -ne 0) { throw "El empaquetado falló." }

$Assets = @(Get-ChildItem -Path Releases -File | ForEach-Object { $_.FullName })
if ($Assets.Count -eq 0) { throw "No se encontraron assets de Velopack en Releases." }

Write-Host "5/5 Creando borrador v$Version (todavía no se distribuye a usuarios)..." -ForegroundColor Cyan
$env:GH_TOKEN = $Token
gh release create "v$Version" @Assets --repo $OwnerRepo --draft --title "Top-Fix $Version" --notes "Versión candidata. Publicar desde Top-Fix Admin después de probarla."
if ($LASTEXITCODE -ne 0) { throw "No se pudo crear el borrador." }

Write-Host "Borrador creado. Instala y prueba Releases\TopFix-win-Setup.exe; luego publícalo desde Top-Fix Admin." -ForegroundColor Green
