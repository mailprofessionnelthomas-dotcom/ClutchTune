<#
.SYNOPSIS
    Construit TuneOptimization.exe (un seul fichier, rien à installer) et, en option, le teste dans Windows Sandbox.

.EXAMPLE
    .\build.ps1                 # crée dist\TuneOptimization.exe
    .\build.ps1 -Detect         # + analyse en lecture seule de CE PC (aucune modification)
    .\build.ps1 -Sandbox        # + autotest complet dans Windows Sandbox (applique tout, annule tout, vérifie)
    .\build.ps1 -Version 1.2.0  # numéro de version
#>
param(
    [string]$Version = "1.0.0",
    [switch]$Detect,
    [switch]$Sandbox
)

$ErrorActionPreference = "Stop"
$root = $PSScriptRoot
$dist = Join-Path $root "dist"
$env:DOTNET_CLI_TELEMETRY_OPTOUT = "1"
$env:DOTNET_NOLOGO = "1"

$dotnet = (Get-Command dotnet -ErrorAction SilentlyContinue).Source
if (-not $dotnet) { $dotnet = "C:\Program Files\dotnet\dotnet.exe" }
if (-not (Test-Path $dotnet)) { throw "SDK .NET 10 introuvable : winget install Microsoft.DotNet.SDK.10" }

Write-Host "== Publication de TuneOptimization $Version" -ForegroundColor Cyan
& $dotnet publish (Join-Path $root "src\TuneOptimization\TuneOptimization.csproj") -c Release -r win-x64 -o $dist -p:Version=$Version
if ($LASTEXITCODE -ne 0) { throw "La compilation a échoué." }
Get-ChildItem $dist -Exclude "TuneOptimization.exe" | Remove-Item -Recurse -Force
$exe = Join-Path $dist "TuneOptimization.exe"
Write-Host ("OK : {0} ({1:0.0} Mo)" -f $exe, ((Get-Item $exe).Length / 1MB)) -ForegroundColor Green

if ($Detect) {
    # Analyse en lecture seule : la build Debug ne demande pas l'élévation
    & $dotnet build (Join-Path $root "src\TuneOptimization\TuneOptimization.csproj") -c Debug | Out-Null
    $out = Join-Path $root "autotest-detect"
    Remove-Item $out -Recurse -Force -ErrorAction SilentlyContinue
    $debugExe = Join-Path $root "src\TuneOptimization\bin\Debug\net10.0-windows\win-x64\TuneOptimization.exe"
    $p = Start-Process $debugExe -ArgumentList "--detect", "`"$out`"" -Wait -PassThru
    Write-Host "Analyse terminée (code $($p.ExitCode)) : $out\rapport.txt" -ForegroundColor Cyan
}

if ($Sandbox) {
    $sandboxExe = Join-Path $env:SystemRoot "System32\WindowsSandbox.exe"
    if (-not (Test-Path $sandboxExe)) {
        throw "Windows Sandbox n'est pas activé. Active la virtualisation dans le BIOS (VT-x / SVM), puis en admin : Enable-WindowsOptionalFeature -Online -FeatureName Containers-DisposableClientVM -All, et redémarre."
    }
    $results = Join-Path $root "autotest-sandbox"
    Remove-Item $results -Recurse -Force -ErrorAction SilentlyContinue
    New-Item -ItemType Directory -Path $results | Out-Null
    $wsb = Join-Path $env:TEMP "tuneoptimization-autotest.wsb"
    @"
<Configuration>
  <Networking>Enable</Networking>
  <MappedFolders>
    <MappedFolder><HostFolder>$dist</HostFolder><SandboxFolder>C:\TuneOptimization</SandboxFolder><ReadOnly>true</ReadOnly></MappedFolder>
    <MappedFolder><HostFolder>$results</HostFolder><SandboxFolder>C:\Resultats</SandboxFolder><ReadOnly>false</ReadOnly></MappedFolder>
  </MappedFolders>
  <LogonCommand>
    <Command>powershell.exe -NoProfile -ExecutionPolicy Bypass -Command "Start-Process C:\TuneOptimization\TuneOptimization.exe -ArgumentList '--selftest','C:\Resultats' -Verb RunAs -Wait"</Command>
  </LogonCommand>
</Configuration>
"@ | Set-Content -Path $wsb -Encoding UTF8
    Write-Host "== Autotest dans Windows Sandbox (fenêtre séparée, quelques minutes)" -ForegroundColor Cyan
    Start-Process $sandboxExe -ArgumentList "`"$wsb`""
    $report = Join-Path $results "rapport.txt"
    $deadline = (Get-Date).AddMinutes(30)
    while (-not (Test-Path $report) -and (Get-Date) -lt $deadline) { Start-Sleep -Seconds 10 }
    Start-Sleep -Seconds 5
    if (Test-Path $report) {
        Get-Content $report -Encoding UTF8 | Select-Object -Last 40
        Write-Host "Rapport complet : $report" -ForegroundColor Cyan
    } else {
        Write-Warning "Pas de rapport après 30 minutes : regarde la fenêtre Windows Sandbox."
    }
}
