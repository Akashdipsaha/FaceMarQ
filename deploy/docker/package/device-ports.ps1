# Lets devices that are set to other ports reach the FaceMarQ that runs on this Windows computer in Docker. Port 8016 goes on working.
#   powershell -ExecutionPolicy Bypass -File device-ports.ps1 -Command 9922 -Heartbeat 9924
param([Parameter(Mandatory)][ValidateRange(1, 65535)][int]$Command, [Parameter(Mandatory)][ValidateRange(1, 65535)][int]$Heartbeat, [string]$Project = 'facemarq', [int]$Watch = 300)
$ErrorActionPreference = 'Stop'
function Invoke-Docker { # stderr of docker is progress, not failure
  $ErrorActionPreference = 'Continue'
  & docker @args
  if ($LASTEXITCODE) { throw "This did not work: docker $args" }
}
function Test-Docker { $ErrorActionPreference = 'SilentlyContinue'; & docker @args *> $null; $LASTEXITCODE -eq 0 }
function Test-Port([int]$Port) { $c = New-Object Net.Sockets.TcpClient; try { $c.Connect('127.0.0.1', $Port); $true } catch { $false } finally { $c.Close() } }
function Find-Other($Owners) { # the program that has the port already, unless it is Docker
  foreach ($id in @($Owners | Sort-Object -Unique)) { $p = Get-Process -Id $id -ErrorAction SilentlyContinue; if ($p -and $p.ProcessName -notmatch '^(com\.docker|docker|wslrelay|vpnkit)') { return $p.ProcessName } }
}
try {
  if (-not (Test-Docker info)) { throw 'Docker does not answer. Start Docker Desktop, wait until it says that it is running, and try again.' }
  $id = & docker ps -aq --filter "label=com.docker.compose.project=$Project" --filter label=com.docker.compose.service=server --filter label=com.docker.compose.oneoff=False | Select-Object -First 1
  if (-not $id) { throw 'FaceMarQ is not set up in Docker on this computer.' }
  $home_ = ((& docker inspect $id) -join "`n" | ConvertFrom-Json)[0].Config.Labels.'com.docker.compose.project.working_dir'
  if (-not $home_ -or -not (Test-Path "$home_\.env")) { throw "The folder of FaceMarQ is gone: $home_" }
  Write-Host "FaceMarQ is in $home_"
  Set-Location $home_

  $other = Find-Other (Get-NetTCPConnection -State Listen -LocalPort $Command -ErrorAction SilentlyContinue).OwningProcess
  if ($other) { throw "Another program on this server uses port $Command (TCP) already: $other. Nothing was changed." }
  $other = Find-Other (Get-NetUDPEndpoint -LocalPort $Heartbeat -ErrorAction SilentlyContinue).OwningProcess
  if ($other) { throw "Another program on this server uses port $Heartbeat (UDP) already: $other. Nothing was changed." }

  # Docker reads this file together with compose.yaml, and updates leave it alone
  $file = "$home_\compose.override.yaml"
  $mark = '# Made by device-ports.ps1'
  if ((Test-Path $file) -and (Get-Content $file -TotalCount 1) -ne $mark) { throw "There is a file of your own already: $file. Add the ports there. Nothing was changed." }
  $before = if (Test-Path $file) { [IO.File]::ReadAllText($file) }
  [IO.File]::WriteAllText($file, @"
$mark
services:
  server:
    ports:
      - "`${FACEMARQ_BIND:-0.0.0.0}:${Command}:`${FACEMARQ_DEVICE_PORT:-8016}/tcp"
      - "`${FACEMARQ_BIND:-0.0.0.0}:${Heartbeat}:`${FACEMARQ_DEVICE_PORT:-8016}/udp"

"@)
  Write-Host "`nOpening the ports. FaceMarQ starts again ..."
  try { Invoke-Docker compose up -d server }
  catch {
    if ($before) { [IO.File]::WriteAllText($file, $before) } else { Remove-Item $file }
    Invoke-Docker compose up -d server
    throw 'Docker could not open the ports. FaceMarQ runs as before.'
  }
  for ($n = 0; -not (Test-Docker compose exec -T web wget -qO- http://server:5080/health); $n++) {
    if ($n -ge 90) { throw 'FaceMarQ did not start. The reason is in: docker compose logs server' }
    Start-Sleep 2
  }
  if (-not (Test-Port $Command)) { throw "Port $Command does not answer." }

  if ($Project -eq 'facemarq') {
    foreach ($rule in @("FaceMarQ devices $Command", 'TCP', $Command), @("FaceMarQ devices $Heartbeat", 'UDP', $Heartbeat)) {
      try { if (-not (Get-NetFirewallRule -DisplayName $rule[0] -ErrorAction SilentlyContinue)) { New-NetFirewallRule -DisplayName $rule[0] -Direction Inbound -Protocol $rule[1] -LocalPort $rule[2] -Action Allow | Out-Null } }
      catch { Write-Host "Windows Firewall: $($_.Exception.Message)" -ForegroundColor Yellow }
    }
  }
  Write-Host "`nDONE. FaceMarQ now listens on port $Command (TCP) and $Heartbeat (UDP) too." -ForegroundColor Green

  if ($Watch -gt 0) {
    Write-Host "`nNow restart the device. For $([math]::Ceiling($Watch / 60)) minutes this window shows who calls:`n" -ForegroundColor Cyan
    $seen = @{}
    for ($end = (Get-Date).AddSeconds($Watch); (Get-Date) -lt $end; Start-Sleep 3) {
      $ErrorActionPreference = 'Continue'
      & docker compose logs server --no-log-prefix --timestamps --since 10m 2>$null | Where-Object { $_ -match 'Device (at|\S+ is connected)' } | ForEach-Object {
        if (-not $seen[$_]) { $seen[$_] = $true; $null, $text = $_ -split '\s+', 2; Write-Host "$(Get-Date -Format HH:mm:ss)  $text" }
      }
    }
    if ($seen.Count -eq 0) { Write-Host 'No device was seen. Is FaceMarQ up to date (Setup, System, Update)? If it is, the way is blocked before this server: ask your hosting provider to let both ports in, and look at the server address on the device.' -ForegroundColor Yellow }
  }
}
catch { Write-Host "`nNOT FINISHED. $($_.Exception.Message)" -ForegroundColor Yellow; exit 1 }
