# Brings a new version to the FaceMarQ that runs on this Windows computer in Docker. The data stays.
param([string]$Project = 'facemarq')
$ErrorActionPreference = 'Stop'
function Invoke-Docker { # stderr of docker is progress, not failure
  $ErrorActionPreference = 'Continue'
  & docker @args
  if ($LASTEXITCODE) { throw "This did not work: docker $args" }
}
function Test-Docker { $ErrorActionPreference = 'SilentlyContinue'; & docker @args *> $null; $LASTEXITCODE -eq 0 }
try {
  if (-not (Test-Docker info)) { throw 'Docker does not answer. Start Docker Desktop, wait until it says that it is running, and try again.' }
  $id = & docker ps -aq --filter "label=com.docker.compose.project=$Project" --filter label=com.docker.compose.service=web | Select-Object -First 1
  if (-not $id) { throw 'FaceMarQ is not set up in Docker on this computer.' }
  $home_ = ((& docker inspect $id) -join "`n" | ConvertFrom-Json)[0].Config.Labels.'com.docker.compose.project.working_dir'
  if (-not $home_ -or -not (Test-Path "$home_\.env")) { throw "The folder of FaceMarQ is gone: $home_`nBring it back from the recycle bin or a backup. Its file .env holds the password of the database." }
  Write-Host "FaceMarQ is in $home_"
  Set-Location $home_

  Write-Host "`nSaving the database first ..."
  Invoke-Docker compose up -d --wait db
  Invoke-Docker compose exec -T db pg_dump -U facemarq -Fc -f /tmp/before.dump facemarq
  New-Item -ItemType Directory -Force backups | Out-Null
  Invoke-Docker compose cp db:/tmp/before.dump backups/before-update.dump
  Invoke-Docker compose exec -T db rm /tmp/before.dump

  Write-Host "`nLoading the new version ..."
  Invoke-Docker load -q -i "$PSScriptRoot\images.tar.gz"
  if ($Project -eq 'facemarq') { Get-ChildItem "$PSScriptRoot\files" -Force | Copy-Item -Destination $home_ -Force }
  Invoke-Docker compose stop server
  # wishes that came along with this version, one "key=value" on each line; what was chosen on the settings page stays
  if (Test-Path "$PSScriptRoot\settings.txt") {
    foreach ($line in [IO.File]::ReadAllLines("$PSScriptRoot\settings.txt")) {
      $key, $value = $line -split '=', 2
      if ($value) { Invoke-Docker compose run --rm --no-deps -T server default-setting $key.Trim() $value.Trim() | Out-Null }
    }
  }
  # beside the first version, so that the start script never goes back to the old one
  Copy-Item "$PSScriptRoot\images.tar.gz" "$home_\update.tar.gz" -Force
  (Get-Item "$home_\update.tar.gz").LastWriteTime = Get-Date
  Invoke-Docker compose up -d --force-recreate server
  Invoke-Docker compose up -d --remove-orphans
  Invoke-Docker compose restart web
  Write-Host "`nStarting " -NoNewline
  for ($n = 0; -not (Test-Docker compose exec -T web wget -qO- http://server:5080/health); $n++) {
    if ($n -ge 90) { throw 'FaceMarQ did not start. The reason is in: docker compose logs server' }
    Write-Host '.' -NoNewline
    Start-Sleep 2
  }
  Write-Host "`n`nDONE. FaceMarQ is up to date. Press Ctrl+F5 in the browser if you still see the old page." -ForegroundColor Green
}
catch { Write-Host "`nNOT FINISHED. $($_.Exception.Message)" -ForegroundColor Yellow; exit 1 }
