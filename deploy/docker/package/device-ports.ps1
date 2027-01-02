# Lets devices that are set to other ports reach the FaceMarQ that runs on this Windows computer in Docker. Port 8016 goes on working.
# If Windows passes such a port on to another server, this ends: the device then reports to FaceMarQ instead.
#   powershell -ExecutionPolicy Bypass -File device-ports.ps1 -Command 9922 -Heartbeat 9924
#   powershell -ExecutionPolicy Bypass -File device-ports.ps1 -Back          as it was before
param([ValidateRange(0, 65535)][int]$Command, [ValidateRange(0, 65535)][int]$Heartbeat, [switch]$Back, [switch]$Yes, [string]$Project = 'facemarq', [int]$Watch = 300,
  [string]$Rules = 'HKLM:\SYSTEM\CurrentControlSet\Services\PortProxy\v4tov4\tcp',
  [string]$Notes = "$env:ProgramData\FaceMarQ\device-ports.before.txt") # what Windows passed on before; not in the folder of FaceMarQ, so that the way back works without Docker
$ErrorActionPreference = 'Stop'
function Invoke-Docker { # stderr of docker is progress, not failure
  $ErrorActionPreference = 'Continue'
  & docker @args
  if ($LASTEXITCODE) { throw "This did not work: docker $args" }
}
function Test-Docker { $ErrorActionPreference = 'SilentlyContinue'; & docker @args *> $null; $LASTEXITCODE -eq 0 }
function Test-Port([string]$At, [int]$Port) { $c = New-Object Net.Sockets.TcpClient; try { $c.Connect($At, $Port); $true } catch { $false } finally { $c.Close() } }
function Find-Other($Owners) { # the program that has the port already, unless it is Docker
  foreach ($id in @($Owners | Sort-Object -Unique)) { $p = Get-Process -Id $id -ErrorAction SilentlyContinue; if ($p -and $p.ProcessName -notmatch '^(com\.docker|docker|wslrelay|vpnkit)') { return $p.ProcessName } }
}
function Get-Forward { # what Windows passes on, as "address/port=address/port"; read where netsh keeps it, because its words depend on the language
  if (Test-Path $Rules) { $key = Get-Item $Rules; foreach ($name in $key.GetValueNames()) { if ($name -match '^[^/]+/\d+$') { "$name=$($key.GetValue($name))" } } }
}
function Remove-Forward([string]$Rule) {
  $null, $address, $port = [regex]::Match($Rule, '^([^/]+)/(\d+)=').Groups.Value
  netsh interface portproxy delete v4tov4 "listenaddress=$address" "listenport=$port" | Out-Null
  if (@(Get-Forward) -contains $Rule) { throw "Windows did not stop passing port $port on." }
}
function Add-Forward([string]$Rule) {
  $null, $address, $port, $to, $toPort = [regex]::Match($Rule, '^([^/]+)/(\d+)=([^/]+)/(\d+)$').Groups.Value
  netsh interface portproxy add v4tov4 "listenaddress=$address" "listenport=$port" "connectaddress=$to" "connectport=$toPort" | Out-Null
  if (@(Get-Forward) -notcontains $Rule) { throw "Windows does not pass port $port on again. Type: netsh interface portproxy add v4tov4 listenaddress=$address listenport=$port connectaddress=$to connectport=$toPort" }
}
function Wait-FaceMarQ {
  for ($n = 0; -not (Test-Docker compose exec -T web wget -qO- http://server:5080/health); $n++) {
    if ($n -ge 90) { throw 'FaceMarQ did not start. The reason is in: docker compose logs server' }
    Start-Sleep 2
  }
}
function Confirm-Step([string]$Question) { $Yes -or (Read-Host "$Question Type Y and press Enter") -match '^\s*y' }

function Get-Noted { if (Test-Path $Notes) { Get-Content $Notes | Where-Object { $_ -match '^[^/]+/\d+=[^/]+/\d+$' } } }
function Get-Missing { $now = @(Get-Forward); Get-Noted | Where-Object { $now -notcontains $_ } }
$mark = '# Made by device-ports.ps1'
function Get-Folder { # of the FaceMarQ that runs here
  if (-not (Test-Docker info)) { throw 'Docker does not answer. Start Docker Desktop, wait until it says that it is running, and try again.' }
  $id = & docker ps -aq --filter "label=com.docker.compose.project=$Project" --filter label=com.docker.compose.service=server --filter label=com.docker.compose.oneoff=False | Select-Object -First 1
  if (-not $id) { throw 'FaceMarQ is not set up in Docker on this computer.' }
  $folder = ((& docker inspect $id) -join "`n" | ConvertFrom-Json)[0].Config.Labels.'com.docker.compose.project.working_dir'
  if (-not $folder -or -not (Test-Path "$folder\.env")) { throw "The folder of FaceMarQ is gone: $folder" }
  $file = "$folder\compose.override.yaml"
  if ((Test-Path $file) -and (Get-Content $file -TotalCount 1) -ne $mark) { throw "There is a file of your own already: $file. Change the ports there. Nothing was changed." }
  $folder
}

try {
  if ($Back) {
    $forward = @(Get-Noted)
    foreach ($rule in $forward) { Write-Host "Goes to the other server again: $($rule -replace '=', '  ->  ')" }
    if (-not (Confirm-Step 'Close the ports that were opened for devices, and lead them where they went before?')) { throw 'Nothing was changed.' }
    # the other server first: it must get its devices back even when Docker is what is broken
    foreach ($rule in @(Get-Missing)) { Add-Forward $rule }
    try {
      Set-Location (Get-Folder)
      if (Test-Path compose.override.yaml) {
        Remove-Item compose.override.yaml
        Invoke-Docker compose up -d server
        Wait-FaceMarQ
      }
    }
    catch {
      if (-not $forward) { throw }
      Write-Host "`nFaceMarQ itself has a problem: $($_.Exception.Message)" -ForegroundColor Yellow
    }
    if (Test-Path $Notes) { Remove-Item $Notes }
    Write-Host "`nDONE. The ports are as they were before." -ForegroundColor Green
    exit 0
  }

  if (-not ($Command -and $Heartbeat)) { throw 'Give the two ports that are set on the device: -Command and -Heartbeat.' }
  $folder = Get-Folder
  Write-Host "FaceMarQ is in $folder"
  Set-Location $folder
  $file = "$folder\compose.override.yaml" # Docker reads it together with compose.yaml, and updates leave it alone
  $before = if (Test-Path $file) { [IO.File]::ReadAllText($file) }
  $bind = [regex]::Match([IO.File]::ReadAllText("$folder\.env"), '(?m)^FACEMARQ_BIND=[ \t]*([0-9.]+)').Groups[1].Value
  if (-not $bind -or $bind -eq '0.0.0.0') { $bind = '127.0.0.1' }

  $other = Find-Other (Get-NetUDPEndpoint -LocalPort $Heartbeat -ErrorAction SilentlyContinue).OwningProcess
  if ($other) { throw "Another program on this server uses port $Heartbeat (UDP) already: $other. Nothing was changed." }
  $forward = @(Get-Forward | Where-Object { $_ -match "^[^/]+/$Command=" })
  if ($forward) {
    Write-Host "`nThis is why FaceMarQ hears nothing: Windows passes port $Command on to another server.`n" -ForegroundColor Yellow
    foreach ($rule in $forward) { Write-Host "  $($rule -replace '=', '  ->  ')" }
    Write-Host "`nFrom now on the devices on this port will report to FaceMarQ. The other server gets NO new punches from them any more."
    if (-not (Confirm-Step 'Change it?')) { throw 'Nothing was changed.' }
  }
  try {
    if ($forward) {
      # written down first, so that it can be put back even after a power cut; what an earlier run noted for other ports stays
      $null = New-Item -ItemType Directory -Force (Split-Path $Notes)
      [IO.File]::WriteAllLines($Notes, [string[]]@(@(Get-Noted | Where-Object { $_ -notmatch "^[^/]+/$Command=" }) + $forward))
      foreach ($rule in $forward) { Remove-Forward $rule }
    }
    for ($n = 0; $other = Find-Other (Get-NetTCPConnection -State Listen -LocalPort $Command -ErrorAction SilentlyContinue).OwningProcess; $n++) {
      if (-not $forward -or $n -ge 15) { throw "Another program on this server uses port $Command (TCP) already: $other." }
      Start-Sleep 1
    }
    # ports of an earlier run stay open
    $open = @([regex]::Matches("$before", ':(\d+):\$\{FACEMARQ_DEVICE_PORT:-8016\}/(tcp|udp)') | ForEach-Object { "$($_.Groups[1].Value)/$($_.Groups[2].Value)" }) + "$Command/tcp" + "$Heartbeat/udp" | Select-Object -Unique
    $lines = foreach ($port in $open) { $number, $kind = $port -split '/'; '      - "${FACEMARQ_BIND:-0.0.0.0}:' + $number + ':${FACEMARQ_DEVICE_PORT:-8016}/' + $kind + '"' }
    [IO.File]::WriteAllText($file, (@($mark, 'services:', '  server:', '    ports:') + $lines -join "`n") + "`n")
    Write-Host "`nOpening the ports. FaceMarQ starts again. This can take a few minutes; please leave the window open ..."
    Invoke-Docker compose up -d server
    Wait-FaceMarQ
    if (-not (Test-Port $bind $Command)) { throw "Port $Command does not answer." }
  }
  catch {
    $why = $_.Exception.Message
    Write-Host "`nThis did not work. Putting everything back ..." -ForegroundColor Yellow
    # the other server first, also when an earlier run was broken off
    foreach ($rule in @(Get-Missing | Where-Object { $_ -match "^[^/]+/$Command=" })) { try { Add-Forward $rule } catch { $why += " $($_.Exception.Message)" } }
    if (-not (Get-Missing)) { # all is back, so there is nothing to remember for this port
      $rest = @(Get-Noted | Where-Object { $_ -notmatch "^[^/]+/$Command=" })
      if ($rest) { [IO.File]::WriteAllLines($Notes, [string[]]$rest) } elseif (Test-Path $Notes) { Remove-Item $Notes }
    }
    if ($before) { [IO.File]::WriteAllText($file, $before) } elseif (Test-Path $file) { Remove-Item $file }
    try { Invoke-Docker compose up -d server } catch { throw "$why FaceMarQ does not run now either: $($_.Exception.Message)" }
    throw "$why The ports are as they were before."
  }

  if ($Project -eq 'facemarq') {
    foreach ($rule in @("FaceMarQ devices $Command", 'TCP', $Command), @("FaceMarQ devices $Heartbeat", 'UDP', $Heartbeat)) {
      try { if (-not (Get-NetFirewallRule -DisplayName $rule[0] -ErrorAction SilentlyContinue)) { New-NetFirewallRule -DisplayName $rule[0] -Direction Inbound -Protocol $rule[1] -LocalPort $rule[2] -Action Allow | Out-Null } }
      catch { Write-Host "Windows Firewall: $($_.Exception.Message)" -ForegroundColor Yellow }
    }
  }
  Write-Host "`nDONE. Devices on port $Command (TCP) and $Heartbeat (UDP) now reach FaceMarQ." -ForegroundColor Green

  if ($Watch -gt 0) {
    Write-Host "`nNow restart the device. For $([math]::Ceiling($Watch / 60)) minutes this window shows who calls:`n" -ForegroundColor Cyan
    function Get-Calls { $ErrorActionPreference = 'Continue'; & docker compose logs server --no-log-prefix --timestamps --since 10m 2>$null | Where-Object { $_ -match 'Device (at|\S+ is connected)' } }
    $seen = @{}
    $found = $false
    # the test of the port above is not a device
    Start-Sleep 2
    Get-Calls | Where-Object { $_ -match 'said nothing' } | ForEach-Object { $seen[$_] = $true }
    for ($end = (Get-Date).AddSeconds($Watch); (Get-Date) -lt $end; Start-Sleep 3) {
      Get-Calls | ForEach-Object { if (-not $seen[$_]) { $seen[$_] = $found = $true; $null, $text = $_ -split '\s+', 2; Write-Host "$(Get-Date -Format HH:mm:ss)  $text" } }
    }
    if (-not $found) { Write-Host 'No device was seen. Is FaceMarQ up to date (Setup, System, Update)? If it is, the way is blocked before this server: ask your hosting provider to let both ports in, and look at the server address on the device.' -ForegroundColor Yellow }
  }
}
catch { Write-Host "`nNOT FINISHED. $($_.Exception.Message)" -ForegroundColor Yellow; exit 1 }
