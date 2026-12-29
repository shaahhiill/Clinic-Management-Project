# Starts everything for development: database, server (http://localhost:5080) and screens (http://localhost:5173).
# Open http://localhost:5173. Ctrl+C stops the server and screens; db-stop.ps1 stops the database.
param([switch]$Seed)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
. (Join-Path $PSScriptRoot 'common.ps1')
& (Join-Path $PSScriptRoot 'db-start.ps1')

Import-EnvFile (Join-Path $root '.env')
$env:ASPNETCORE_ENVIRONMENT = 'Development'
$web = Join-Path $root 'src\Clinic.Web'
$command = if ($Seed) { 'seed' } else { 'migrate' }
& $Dotnet run --project $web -- $command
if ($LASTEXITCODE -ne 0) { throw 'Preparing the database failed.' }

$server = Start-Process -FilePath $Dotnet -ArgumentList "run --no-build --project `"$web`"" -NoNewWindow -PassThru
try { npm --prefix (Join-Path $root 'web') run dev }
finally { if (-not $server.HasExited) { taskkill /PID $server.Id /T /F | Out-Null } }
