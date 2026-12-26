$ClinicDev = Join-Path $env:LOCALAPPDATA 'ClinicDev'
$PgBin = Join-Path $ClinicDev 'pgsql18\pgsql\bin'
$PgData = Join-Path $ClinicDev 'pgdata'
$PgPort = 5433
$Dotnet = Join-Path $env:LOCALAPPDATA 'Microsoft\dotnet\dotnet.exe'
$env:DOTNET_ROOT = Split-Path $Dotnet
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
