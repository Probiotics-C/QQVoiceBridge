# Rebuild QQVoiceBridge and refresh the "发布" folder.
# Usage:  powershell -ExecutionPolicy Bypass -File build.ps1

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$proj = Join-Path $root 'src\QQVoiceBridge\QQVoiceBridge.csproj'
$out  = Join-Path $root ([char]0x53D1 + [char]0x5E03)

Write-Host '==> stop running instance' -ForegroundColor Cyan
Get-Process QQVoiceBridge -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Milliseconds 500

Write-Host '==> build (Release)' -ForegroundColor Cyan
& dotnet build $proj -c Release --nologo
if ($LASTEXITCODE -ne 0) { throw 'build failed' }

$binDir = Join-Path $root 'src\QQVoiceBridge\bin\Release\net9.0-windows'

Write-Host '==> copy to release folder' -ForegroundColor Cyan
New-Item -ItemType Directory -Force -Path $out | Out-Null
Get-ChildItem $binDir -File | Where-Object {
    $_.Extension -eq '.exe' -or $_.Extension -eq '.dll' -or $_.Extension -eq '.json'
} | Copy-Item -Destination $out -Force

Write-Host ''
Write-Host ('done: ' + $out) -ForegroundColor Green
Get-ChildItem $out | Select-Object Name, Length | Format-Table -AutoSize
