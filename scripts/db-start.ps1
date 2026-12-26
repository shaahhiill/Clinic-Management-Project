# Starts the local PostgreSQL server if it is not already running.
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'common.ps1')
& "$PgBin\pg_ctl.exe" status -D $PgData | Out-Null
if ($LASTEXITCODE -ne 0) {
    # Do not use Start-Process -Wait here: it also waits for the server, which never exits.
    $starter = Start-Process -FilePath "$PgBin\pg_ctl.exe" -ArgumentList "start -w -D `"$PgData`" -l `"$ClinicDev\postgres.log`"" -WindowStyle Hidden -PassThru
    $starter.WaitForExit()
    & "$PgBin\pg_isready.exe" -h 127.0.0.1 -p $PgPort
    if ($LASTEXITCODE -ne 0) { throw "PostgreSQL did not start. See $ClinicDev\postgres.log" }
}
