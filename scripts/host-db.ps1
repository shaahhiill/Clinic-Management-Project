# Prepares the hosted database: its users, tables and sample data. Run it once before the first deployment, and again after a change to
# the database. The owner's password stays on this computer. The website gets only the two limited users. With -NewPasswords both get a new
# password, and the website stops working until the new values are in Render.
param([switch]$NewDatabase, [switch]$NewPasswords)
$ErrorActionPreference = 'Stop'
$project = Join-Path (Split-Path $PSScriptRoot) 'src\Clinic.Web'
. (Join-Path $PSScriptRoot 'common.ps1')

if (Get-NetTCPConnection -LocalPort 5080 -State Listen -ErrorAction SilentlyContinue) { throw 'Stop the application first (Ctrl+C in its terminal), because it holds the files that this has to build.' }

function New-Secret([int]$Length = 24) {
    $bytes = New-Object byte[] $Length
    $rng = [Security.Cryptography.RandomNumberGenerator]::Create()
    $rng.GetBytes($bytes); $rng.Dispose()
    -join ($bytes | ForEach-Object { $_.ToString('x2') })
}

function Read-Saved([string]$Name) {
    $line = & $Dotnet user-secrets list --project $project | Where-Object { $_.StartsWith("Hosted:$Name = ") }
    if ($line) { $line.Substring("Hosted:$Name = ".Length) }
}

function Save-Secret([string]$Name, [string]$Value) { & $Dotnet user-secrets set "Hosted:$Name" $Value --project $project | Out-Null }

$owner = Read-Saved 'Owner'
if (-not $owner -or $NewDatabase) {
    $secure = Read-Host 'Paste the connection string from Neon (it starts with postgresql://). It is not shown' -AsSecureString
    $text = (New-Object Net.NetworkCredential('', $secure)).Password.Trim().Trim("'", '"')
    if ($text -notmatch '^postgres(ql)?://') { throw 'That is not a connection string. In Neon, choose Connect and copy the whole line that starts with postgresql://.' }
    $uri = [Uri]$text
    $name, $password = $uri.UserInfo.Split(':', 2) | ForEach-Object { [Uri]::UnescapeDataString($_) }
    # The portal needs a connection of its own, which Neon's shared "pooler" address does not give.
    $server = $uri.Host -replace '-pooler\.', '.'
    $base = "Host=$server;Database=$($uri.AbsolutePath.Trim('/'));SSL Mode=VerifyFull"
    $owner = "$base;Username=$name;Password=$password"
    Save-Secret 'Owner' $owner
    Save-Secret 'App' "$base;Username=clinic_app;Password=$(New-Secret);Maximum Pool Size=10"
    Save-Secret 'Portal' "$base;Username=clinic_portal;Password=$(New-Secret);Maximum Pool Size=5"
    Save-Secret 'DemoPassword' "Demo-$(New-Secret 6)"
}
if ($NewPasswords -and -not $NewDatabase) {
    foreach ($name in 'App', 'Portal') { Save-Secret $name ((Read-Saved $name) -replace 'Password=[^;]*', "Password=$(New-Secret)") }
}
$app, $portal, $demo = (Read-Saved 'App'), (Read-Saved 'Portal'), (Read-Saved 'DemoPassword')

$env:ASPNETCORE_ENVIRONMENT = 'Development'
$env:ConnectionStrings__Owner, $env:ConnectionStrings__App, $env:ConnectionStrings__Portal, $env:Demo__Password = $owner, $app, $portal, $demo
try {
    & $Dotnet run --project $project -- prepare
    if ($LASTEXITCODE -ne 0) { throw 'Preparing the database failed. Nothing on the website has changed.' }
    & $Dotnet run --no-build --project $project -- seed
    if ($LASTEXITCODE -ne 0) { throw 'Adding the sample data failed.' }
} finally {
    $env:ConnectionStrings__Owner = $env:ConnectionStrings__App = $env:ConnectionStrings__Portal = $env:Demo__Password = $null
}

Set-Clipboard "ConnectionStrings__App=$app`r`nConnectionStrings__Portal=$portal`r`nDemo__Enabled=true"
Write-Host "`nThe hosted database is ready."
Write-Host 'The values for Render are on the clipboard. Paste them into Render only.'
Write-Host "Password of the demo accounts on the website: $demo"
