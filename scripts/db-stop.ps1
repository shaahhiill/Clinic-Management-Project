# Stops the local PostgreSQL server started by db-start.ps1.
. (Join-Path $PSScriptRoot 'common.ps1')
& "$PgBin\pg_ctl.exe" stop -D $PgData -m fast
