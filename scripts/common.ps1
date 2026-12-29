$ClinicDev = Join-Path $env:LOCALAPPDATA 'ClinicDev'
$PgBin = Join-Path $ClinicDev 'pgsql18\pgsql\bin'
$PgData = Join-Path $ClinicDev 'pgdata'
$PgPort = 5433
$Dotnet = Join-Path $env:LOCALAPPDATA 'Microsoft\dotnet\dotnet.exe'
$env:DOTNET_ROOT = Split-Path $Dotnet
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'

# Reads NAME=value lines into this process only. Empty values are skipped, so they never hide a .NET user secret.
function Import-EnvFile($Path) {
    if (-not (Test-Path $Path)) { return }
    foreach ($line in Get-Content $Path) {
        if ($line -match '^\s*([A-Za-z_]\w*)\s*=\s*(.*\S)\s*$') { Set-Item "env:$($Matches[1])" $Matches[2] }
    }
}
