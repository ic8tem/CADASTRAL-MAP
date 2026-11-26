# Compilazione di CADASTRAL-MAP e creazione dell'installatore
# Requisiti: .NET 10 SDK, Inno Setup 6 (https://jrsoftware.org/isdl.php)
# Uso (PowerShell, dalla cartella del progetto):  .\build.ps1 -Version 1.0.15

param([string]$Version = "1.0.15")
$ErrorActionPreference = "Stop"
Set-Location $PSScriptRoot

# .NET 10 SDK: se manca lo installa con winget
function Test-Sdk10 { try { return [bool]((& dotnet --list-sdks 2>$null) -match '^10\.') } catch { return $false } }
if (-not (Test-Sdk10)) {
    Write-Host "== Manca il .NET 10 SDK: lo installo con winget (serve qualche minuto)" -ForegroundColor Yellow
    winget install --id Microsoft.DotNet.SDK.10 -e --accept-source-agreements --accept-package-agreements
    $env:Path = [Environment]::GetEnvironmentVariable("Path", "Machine") + ";" + [Environment]::GetEnvironmentVariable("Path", "User")
    if (-not (Test-Sdk10)) { throw "Il .NET 10 SDK non risulta installato. Installalo da https://dotnet.microsoft.com/download/dotnet/10.0 e riprova." }
}
$env:DOTNET_CLI_UI_LANGUAGE = "it"

Write-Host "== 1/4 Collaudo del nucleo di calcolo" -ForegroundColor Cyan
dotnet run --project tests\CadastralMap.Tests -c Release -- "$PSScriptRoot\tests\out"
if ($LASTEXITCODE -ne 0) { throw "Il collaudo del nucleo non è riuscito." }

Write-Host "== 2/4 Compilazione (win-x64, .NET incluso)" -ForegroundColor Cyan
if (Test-Path publish) { Remove-Item publish -Recurse -Force }
dotnet publish src\CadastralMap.App\CadastralMap.App.csproj -c Release -r win-x64 --self-contained true -p:Version=$Version -o publish
if ($LASTEXITCODE -ne 0) { throw "Compilazione non riuscita." }

Write-Host "== 3/4 Programma d'installazione Microsoft WebView2" -ForegroundColor Cyan
New-Item -ItemType Directory -Force installer\redist | Out-Null
$wv = "installer\redist\MicrosoftEdgeWebview2Setup.exe"
if (-not (Test-Path $wv)) {
    Invoke-WebRequest "https://go.microsoft.com/fwlink/p/?LinkId=2124703" -OutFile $wv
}

Write-Host "== 4/4 Installatore Inno Setup" -ForegroundColor Cyan
function Find-Iscc {
    @("${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe", "$env:ProgramFiles\Inno Setup 6\ISCC.exe", "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe") |
        Where-Object { Test-Path $_ } | Select-Object -First 1
}
$iscc = Find-Iscc
if (-not $iscc) {
    Write-Host "Inno Setup 6 non trovato: lo installo con winget..." -ForegroundColor Yellow
    winget install --id JRSoftware.InnoSetup -e --accept-source-agreements --accept-package-agreements
    $iscc = Find-Iscc
}
if (-not $iscc) { throw "Inno Setup 6 non trovato: installalo da https://jrsoftware.org/isdl.php e rilancia build.bat" }
& $iscc "/DMyAppVersion=$Version" installer\CadastralMap.iss
if ($LASTEXITCODE -ne 0) { throw "Creazione dell'installatore non riuscita." }

Write-Host ""
Write-Host "Fatto: installer\Output\CADASTRAL-MAP-Setup-$Version.exe" -ForegroundColor Green
