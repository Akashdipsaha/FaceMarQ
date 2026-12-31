# Starts FaceMarQ on a Windows computer with Docker Desktop. Run it again after copying a new version: the data stays.
param([string]$Address)
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
function Invoke-Docker { # stderr of docker is progress, not failure
  $ErrorActionPreference = 'Continue'
  & docker @args
  if ($LASTEXITCODE) { throw "This did not work: docker $args" }
}
function Test-Docker { $ErrorActionPreference = 'SilentlyContinue'; & docker @args *> $null; $LASTEXITCODE -eq 0 }
function Get-Value($name) { (Select-String -Path .env -Pattern "^$name=(.*)$").Matches[0].Groups[1].Value.Trim() }
function Save-Env($text) { [IO.File]::WriteAllText("$PSScriptRoot\.env", $text, (New-Object Text.UTF8Encoding $false)) }
try {
  if (-not (Get-Command docker -ErrorAction SilentlyContinue)) { throw 'Docker is not installed on this computer. Install Docker Desktop first.' }
  if (-not (Test-Docker info)) { throw 'Docker does not answer. Start Docker Desktop, wait until it says that it is running, and try again.' }
  if ((& docker info --format '{{.OSType}}') -ne 'linux') { throw 'Docker is set to Windows containers. Right-click its sign beside the clock and choose "Switch to Linux containers".' }

  if ($Address -or -not (Test-Path .env)) {
    if (-not $Address) {
      $guess = (Get-NetIPConfiguration | Where-Object { $_.IPv4DefaultGateway } | Select-Object -First 1).IPv4Address.IPAddress
      $Address = Read-Host "Address or name of this computer, as people type it into the browser [$guess]"
      if (-not $Address) { $Address = $guess }
    }
    if ($Address -notmatch '^[A-Za-z0-9.-]+$') { throw "This is not an address: `"$Address`". Enter only the number or the name, for example 192.0.2.10." }
    if (Test-Path .env) { $text = [IO.File]::ReadAllText("$PSScriptRoot\.env") } else {
      # the volume has the password of its first start; a new one would lock FaceMarQ out
      if (Test-Docker volume inspect facemarq_db) { throw 'FaceMarQ has run here before, but its file .env is missing. Copy it into this folder from the old one.' }
      $bytes = New-Object byte[] 24
      [Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($bytes)
      $secret = -join ($bytes | ForEach-Object { $_.ToString('x2') })
      $text = [IO.File]::ReadAllText("$PSScriptRoot\.env.example") -replace '(?m)^FACEMARQ_DB_PASSWORD=.*$', "FACEMARQ_DB_PASSWORD=$secret"
    }
    Save-Env ($text -replace "`r", '' -replace '(?m)^FACEMARQ_HOST=.*$', "FACEMARQ_HOST=$Address")
  }
  $name = Get-Value FACEMARQ_HOST; $web = Get-Value FACEMARQ_WEB_PORT; $device = Get-Value FACEMARQ_DEVICE_PORT

  Write-Host "`nLoading FaceMarQ (about a minute) ..."
  # an update lies beside the first version; the newest is loaded last and counts
  Get-ChildItem *.tar.gz | Sort-Object LastWriteTime | ForEach-Object { Invoke-Docker load -q -i $_.Name }
  New-Item -ItemType Directory -Force backups, certs | Out-Null
  Invoke-Docker compose up -d --wait db

  if (Test-Path my-data\database.dump) {
    $tables = Invoke-Docker compose exec -T db psql -U facemarq -Atc "select count(*) from pg_tables where schemaname not in ('pg_catalog','information_schema')"
    if ("$tables".Trim() -eq '0') {
      Write-Host "`nBringing in the data that came along ..."
      # the database last and in one piece: if anything breaks off, the next start does all of it again
      Invoke-Docker compose run --rm --no-deps -T --user root -v "${PSScriptRoot}\my-data:/from:ro" --entrypoint sh server -c 'tar xf /from/files.tar -C /data && chown -R app /data && chmod 600 /data/facemarq.key'
      # copied as files: a pipe of PowerShell would spoil them
      Invoke-Docker compose cp my-data/database.dump db:/tmp/database.dump
      Invoke-Docker compose exec -T db pg_restore -U facemarq -d facemarq --no-owner --exit-on-error --single-transaction /tmp/database.dump
      Invoke-Docker compose exec -T db rm /tmp/database.dump
    }
    else { Write-Host "`nThere is data on this computer already, so the folder my-data was not used." }
  }

  Invoke-Docker compose up -d --remove-orphans
  # a new Caddyfile or certificate is read only at a start
  Invoke-Docker compose restart web
  Write-Host "`nStarting " -NoNewline
  for ($n = 0; -not (Test-Docker compose exec -T web wget -qO- http://server:5080/health); $n++) {
    if ($n -ge 90) { throw 'FaceMarQ did not start. The reason is in: docker compose logs server' }
    Write-Host '.' -NoNewline
    Start-Sleep 2
  }
  $null = Test-Docker compose cp web:/data/caddy/pki/authorities/local/root.crt 'FaceMarQ certificate.crt'
  $card = @"
FaceMarQ
  In the browser      https://${name}:$web
  Tablets as kiosks   https://${name}:$web/kiosk
  On the devices      Server IP $name   Command port $device   Heartbeat port $device
"@
  $card | Out-File 'FaceMarQ addresses.txt' -Encoding utf8
  Write-Host "`n`n$card"
  if ((& docker compose exec -T web wget -qO- http://server:5080/api/auth/state) -match '"needsSetup":true') {
    $code = & docker compose logs server | Select-String 'first account: ([A-Z0-9]+)' | Select-Object -Last 1
    Write-Host "`nOpen the first address and create your administrator account. Setup code: $($code.Matches[0].Groups[1].Value)"
  }
  if (Test-Path my-data) { Write-Host "`nSign in and check that everything is there. Then delete the folder my-data, here and on the stick: it holds the key to the faces." }
}
catch { Write-Host "`n$($_.Exception.Message)" -ForegroundColor Yellow; exit 1 }
