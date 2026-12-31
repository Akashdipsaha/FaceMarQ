<#
.SYNOPSIS
  Runs FaceMarq on Windows. Everything it needs is in this folder; nothing is downloaded.

.EXAMPLE
  .\facemarq.ps1 check
  Looks whether this computer is ready and says what to do if it is not. Changes nothing.

.EXAMPLE
  .\facemarq.ps1 start
  Tries FaceMarq on this computer only. No administrator rights needed. Opens http://localhost:5080

.EXAMPLE
  .\facemarq.ps1 install
  Installs it for the whole network as two Windows services that start with the computer. Run PowerShell as administrator.
  What was entered while trying it with "start" is taken along.
  -Name lists every name or address people will type in the browser. Without it, the name and addresses of this computer are used.

.EXAMPLE
  .\facemarq.ps1 backup -To E:\Backups
  Copies the database, photos and key. Stops FaceMarq for about a minute; terminals keep their punches meanwhile.
  With -Daily, Windows does this every night at 02:30 and keeps the last 14 copies.

.EXAMPLE
  .\facemarq.ps1 restore -From E:\Backups\facemarq-2026-12-31-0230
  Goes back to a backup. The present data is kept beside it under another name.

.NOTES
  stop       ends what "start" began
  status     shows whether FaceMarq is running
  uninstall  removes the services and firewall rules. The data folder stays.
#>
param(
  [Parameter(Mandatory, Position = 0)][ValidateSet('check', 'start', 'stop', 'install', 'uninstall', 'backup', 'restore', 'status')][string]$Action,
  [string[]]$Name,
  [string]$Folder = "$env:SystemDrive\FaceMarq",
  [int]$Port = 443,
  [int]$TerminalPort = 8000,
  [int]$HeartbeatPort = 8001,
  [int]$DatabasePort = 5433,
  [string]$To,
  [string]$From,
  [switch]$Daily,
  [switch]$NoBrowser
)
$ErrorActionPreference = 'Stop'
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$installed = Get-Service FaceMarq -ErrorAction SilentlyContinue
$root = $here
if ($Action -in 'install') { $root = $Folder }
elseif ($Action -ne 'start' -and $installed) { $root = (Get-ItemProperty 'HKLM:\SOFTWARE\FaceMarq' -ErrorAction SilentlyContinue).Folder }
$data = Join-Path $root 'data'
$pg = Join-Path $root 'postgres\bin'
$exe = Join-Path $root 'server\FaceMarq.Server.exe'
$given = $PSBoundParameters

function Invoke-Checked([string]$File, [string[]]$Arguments) {
  & $File @Arguments | Out-Host
  if ($LASTEXITCODE -ne 0) { throw "$(Split-Path -Leaf $File) stopped with code $LASTEXITCODE" }
}

function Assert-Admin {
  $me = New-Object Security.Principal.WindowsPrincipal ([Security.Principal.WindowsIdentity]::GetCurrent())
  if (-not $me.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) { throw 'This needs administrator rights. Right-click the Start button, choose "Terminal (Admin)" or "PowerShell (Admin)", go to this folder and try again.' }
}

function New-Secret {
  $bytes = New-Object byte[] 24
  $rng = [Security.Cryptography.RandomNumberGenerator]::Create()
  $rng.GetBytes($bytes)
  $rng.Dispose()
  [Convert]::ToBase64String($bytes) -replace '[+/=]', 'x'
}

# Creates the database files once, with a password only this installation knows
function Initialize-Database {
  $secret = Join-Path $data 'database.txt'
  if (Test-Path (Join-Path $data 'db\PG_VERSION')) { return (Get-Content $secret -Raw).Trim() }
  New-Item -ItemType Directory -Force $data | Out-Null
  $password = New-Secret
  [IO.File]::WriteAllText($secret, $password)
  Invoke-Checked "$pg\initdb.exe" @('-D', "$data\db", '-U', 'facemarq', '-E', 'UTF8', '--locale=C', '-A', 'scram-sha-256', "--pwfile=$secret")
  $password
}

# The database keeps the port it was given first
function Get-DatabasePort {
  $file = Join-Path $data 'database-port.txt'
  if (Test-Path $file) { return [int](Get-Content $file -Raw) }
  $n = $DatabasePort
  while (-not (Test-PortFree $n)) { $n++ }
  New-Item -ItemType Directory -Force $data | Out-Null
  [IO.File]::WriteAllText($file, "$n")
  $n
}

function Get-Connection([string]$Password) { "Host=127.0.0.1;Port=$DatabasePort;Database=facemarq;Username=facemarq;Password=$Password" }

function Test-PortFree([int]$Number, [switch]$Udp) {
  if ($Udp) { return -not (Get-NetUDPEndpoint -LocalPort $Number -ErrorAction SilentlyContinue) }
  -not (Get-NetTCPConnection -LocalPort $Number -State Listen -ErrorAction SilentlyContinue)
}

function Wait-Server([string]$Address) {
  $end = (Get-Date).AddMinutes(5)
  while ((Get-Date) -lt $end) {
    try { if ((Invoke-WebRequest "$Address/health" -UseBasicParsing -TimeoutSec 2).StatusCode -eq 200) { Write-Host ''; return } } catch { }
    Write-Host '.' -NoNewline
    Start-Sleep -Seconds 1
  }
  $log = if ($installed -or $Action -eq 'install') { 'Event Viewer, Windows Logs, Application' } else { "$data\server.log and $data\server-errors.log" }
  throw "FaceMarq did not answer at $Address. The reason is in: $log"
}

# The addresses this computer has in the network
function Get-Addresses {
  Get-NetIPAddress -AddressFamily IPv4 -ErrorAction SilentlyContinue |
    Where-Object { $_.IPAddress -notmatch '^(127|169\.254)\.' -and $_.InterfaceAlias -notmatch 'vEthernet|WSL|Docker|VirtualBox|VMware' } | Select-Object -ExpandProperty IPAddress
}

# A port somebody asked for has to be free. Without a wish the next one in the list is taken.
function Select-Port([string]$Parameter, [int]$Wanted, [int]$Other, [switch]$Udp) {
  if (Test-PortFree $Wanted -Udp:$Udp) { return $Wanted }
  if ($given.ContainsKey($Parameter) -or -not (Test-PortFree $Other -Udp:$Udp)) { throw "Port $Wanted is used by another program. Choose another one, for example: -$Parameter $($Other + 10)" }
  Write-Host "Port $Wanted is used by another program, so FaceMarq takes $Other." -ForegroundColor Yellow
  $Other
}

function Set-DataAccess {
  icacls $data /inheritance:r /grant '*S-1-5-32-544:(OI)(CI)F' '*S-1-5-18:(OI)(CI)F' /Q | Out-Null
  icacls $data /grant 'NT SERVICE\FaceMarq:(OI)(CI)M' /Q | Out-Null
  icacls "$data\db" /grant '*S-1-5-20:(OI)(CI)F' /T /Q | Out-Null
}

# Windows marks files from a download or an e-mail and then asks about each program
function Unlock-Files { Get-ChildItem $here -Recurse -File -Include *.exe, *.dll, *.ps1, *.cmd | Unblock-File -ErrorAction SilentlyContinue }

function Assert-Complete {
  foreach ($f in 'server\FaceMarq.Server.exe', 'server\wwwroot\index.html', 'postgres\bin\postgres.exe', 'postgres\share') {
    if (-not (Test-Path (Join-Path $here $f))) { throw "$f is missing. Copy the whole FaceMarq folder again. If it came as a zip file, right-click it, choose 'Extract All' and start from the extracted folder." }
  }
}

switch ($Action) {
  'check' {
    $script:bad = 0
    function Show([bool]$Good, [string]$What, [string]$Help) {
      if ($Good) { Write-Host '  OK    ' -ForegroundColor Green -NoNewline; Write-Host $What }
      else { $script:bad++; Write-Host '  LOOK  ' -ForegroundColor Yellow -NoNewline; Write-Host $What; Write-Host "        $Help" -ForegroundColor DarkGray }
    }
    $os = Get-CimInstance Win32_OperatingSystem
    $disk = Get-PSDrive ($here.Substring(0, 1))
    Write-Host ''
    Write-Host "Is $env:COMPUTERNAME ready for FaceMarq?"
    Show ([Environment]::Is64BitOperatingSystem -and [Environment]::OSVersion.Version.Build -ge 17763) $os.Caption 'FaceMarq needs 64-bit Windows 10, Windows 11, or Windows Server 2019 or newer.'
    Show ($os.TotalVisibleMemorySize -gt 3.5MB) ('{0:N0} GB of memory' -f ($os.TotalVisibleMemorySize / 1MB)) 'At least 4 GB are needed.'
    Show ($disk.Free -gt 20GB) ('{0:N0} GB free on drive {1}' -f ($disk.Free / 1GB), $disk.Name) 'At least 20 GB should be free.'
    $whole = $true; try { Assert-Complete } catch { $whole = $false; $why = $_.Exception.Message }
    Show $whole 'FaceMarq folder complete' $why
    if ($installed) { Write-Host '  FaceMarq is installed here. Its ports are in use by itself.' }
    else {
      Show (Test-PortFree 5080) 'Port 5080 for this computer' 'Another program uses it, or FaceMarq is already running. FaceMarq cannot do without this port.'
      Show (Test-PortFree $Port) "Port $Port for browsers" 'Often IIS or another website. The installer takes 5443 by itself, and the address then ends in :5443'
      Show (Test-PortFree $TerminalPort) "Port $TerminalPort for wall terminals" 'Often the old attendance software. The installer takes 8100 by itself; enter that number on the terminals.'
      Show (Test-PortFree $HeartbeatPort -Udp) "Port $HeartbeatPort for the heartbeat of wall terminals" 'Often the old attendance software. The installer takes 8101 by itself; enter that number on the terminals.'
    }
    $ip = @(Get-Addresses)
    Show ($ip.Count -gt 0) "Address in the network: $($ip -join ', ')" 'Connect the computer to the network.'
    $changing = @(Get-NetIPAddress -AddressFamily IPv4 -ErrorAction SilentlyContinue | Where-Object { $_.IPAddress -in $ip -and $_.PrefixOrigin -eq 'Dhcp' })
    Show ($changing.Count -eq 0) 'Fixed address in the network' 'The router gives this address and may change it one day. Ask your network person for a fixed address (a DHCP reservation) before terminals are pointed here.'
    Show ((Get-TimeZone).BaseUtcOffset.TotalMinutes -eq 330) "Time zone: $((Get-TimeZone).Id)" 'For India this should be India Standard Time.'
    Write-Host ''
    if ($script:bad) { Write-Host "$($script:bad) to look at. The lines above say what to do." -ForegroundColor Yellow } else { Write-Host 'Everything is ready.' -ForegroundColor Green }
  }

  'start' {
    if ($installed) { throw 'FaceMarq is installed as a service on this computer already. Open it in the browser.' }
    Assert-Complete
    Unlock-Files
    if (-not (Test-PortFree 5080)) {
      $up = $false
      try { $up = (Invoke-WebRequest 'http://localhost:5080/health' -UseBasicParsing -TimeoutSec 3).Content -eq 'ok' } catch { }
      if (-not $up) { throw 'Another program uses port 5080. End it, or restart the computer, and try again.' }
    }
    $DatabasePort = Get-DatabasePort
    Write-Host 'Starting FaceMarq. The first time takes about a minute.'
    $password = Initialize-Database
    & "$pg\pg_ctl.exe" -D "$data\db" status | Out-Null
    if ($LASTEXITCODE -ne 0) {
      # its own window-less process, so that closing this window does not end the database
      $db = Start-Process "$pg\pg_ctl.exe" -ArgumentList "-D `"$data\db`" -l `"$data\database.log`" -o `"-p $DatabasePort -c listen_addresses=127.0.0.1`" -w start" -WindowStyle Hidden -PassThru
      # not -Wait: that would also wait for the database, which goes on running
      [void]$db.Handle
      $db.WaitForExit()
      if ($db.ExitCode -ne 0) { throw "The database did not start. The reason is in $data\database.log" }
    }
    if (Test-PortFree 5080) {
      [Environment]::SetEnvironmentVariable('FACEMARQ_ConnectionStrings__Default', (Get-Connection $password), 'Process')
      [Environment]::SetEnvironmentVariable('FACEMARQ_Data', $data, 'Process')
      $p = Start-Process $exe -WindowStyle Hidden -PassThru -RedirectStandardOutput "$data\server.log" -RedirectStandardError "$data\server-errors.log"
      Set-Content "$data\server.pid" $p.Id
    }
    Wait-Server 'http://localhost:5080'
    if (-not $NoBrowser) { Start-Process 'http://localhost:5080' }
    Write-Host 'FaceMarq is running at http://localhost:5080 (this computer only). End it with: .\facemarq.ps1 stop'
  }

  'stop' {
    if ($installed) { Stop-Service FaceMarq; Stop-Service FaceMarqDatabase; Write-Host 'Stopped.'; return }
    if (Test-Path "$data\server.pid") {
      $p = Get-Process -Id (Get-Content "$data\server.pid") -ErrorAction SilentlyContinue
      if ($p -and $p.Path -eq $exe) { Stop-Process -Id $p.Id }
      Remove-Item "$data\server.pid"
    }
    & "$pg\pg_ctl.exe" -D "$data\db" stop -m fast | Out-Null
    Write-Host 'Stopped. The data stays in the data folder.'
  }

  'status' {
    if ($installed) { Get-Service FaceMarq, FaceMarqDatabase | Format-Table Name, Status, StartType -AutoSize }
    else {
      $up = $false
      try { $up = (Invoke-WebRequest 'http://localhost:5080/health' -UseBasicParsing -TimeoutSec 3).StatusCode -eq 200 } catch { }
      if ($up) { 'Running at http://localhost:5080' } else { 'Not running' }
    }
  }

  'install' {
    Assert-Admin
    Assert-Complete
    Unlock-Files
    if (-not $Name) { $Name = @($env:COMPUTERNAME) + @(Get-Addresses) }
    # what was entered while trying FaceMarq with "start" comes along
    if (Test-Path "$here\data\server.pid") { & $MyInvocation.MyCommand.Path stop }
    if (-not $installed) {
      if (-not (Test-PortFree 5080)) { throw 'Port 5080 is used by another program. FaceMarq needs it on this computer.' }
      $Port = Select-Port Port $Port 5443
      $TerminalPort = Select-Port TerminalPort $TerminalPort 8100
      $HeartbeatPort = Select-Port HeartbeatPort $HeartbeatPort 8101 -Udp
    }
    # updating: the same command again replaces the program and keeps the data
    else {
      Write-Host 'FaceMarq is installed already. The program is replaced, the data and settings stay.'
      Stop-Service FaceMarq; Stop-Service FaceMarqDatabase
    }
    New-Item -ItemType Directory -Force $root | Out-Null
    if ($here -ne $root) {
      if (-not (Test-Path "$data\db") -and (Test-Path "$here\data\db")) {
        Write-Host 'Bringing along what you entered while trying FaceMarq.'
        robocopy "$here\data" $data /E /XF server.pid *.log /NFL /NDL /NJH /NJS /NP | Out-Null
        if ($LASTEXITCODE -ge 8) { throw "Copying the data to $data failed" }
      }
      foreach ($part in 'server', 'postgres', 'guides') {
        robocopy "$here\$part" "$root\$part" /MIR /XF appsettings.Local.json /R:5 /W:2 /NFL /NDL /NJH /NJS /NP | Out-Null
        if ($LASTEXITCODE -ge 8) { throw "Copying $part to $root failed" }
      }
      Copy-Item "$here\facemarq.ps1" $root -Force
    }
    $DatabasePort = Get-DatabasePort
    $password = Initialize-Database

    if (-not $installed) {
      Invoke-Checked "$pg\pg_ctl.exe" @('register', '-N', 'FaceMarqDatabase', '-U', 'NT AUTHORITY\NetworkService', '-D', "$data\db", '-S', 'auto', '-o', "-p $DatabasePort -c listen_addresses=127.0.0.1")
      New-Service -Name FaceMarq -DisplayName 'FaceMarq' -Description 'Face attendance: web application and terminal link' -BinaryPathName "`"$exe`"" -StartupType Automatic -DependsOn FaceMarqDatabase | Out-Null
      foreach ($order in @('config', 'FaceMarq', 'obj=', 'NT SERVICE\FaceMarq'), @('failure', 'FaceMarq', 'reset=', '86400', 'actions=', 'restart/5000/restart/30000/restart/60000')) { Invoke-Checked "$env:SystemRoot\System32\sc.exe" $order }
      New-Item -Force 'HKLM:\SOFTWARE\FaceMarq' | Out-Null
      Set-ItemProperty 'HKLM:\SOFTWARE\FaceMarq' Folder $root
    }
    Set-DataAccess
    icacls "$root\server" /grant 'NT SERVICE\FaceMarq:(OI)(CI)RX' /Q | Out-Null

    # cameras and location only work over https, so the server gets its own certificate
    $pfx = Join-Path $data 'https.pfx'
    if (-not (Test-Path $pfx)) {
      $names = @($Name) + 'localhost' | Select-Object -Unique
      $list = ($names | ForEach-Object { if ($_ -as [Net.IPAddress]) { "IPAddress=$_" } else { "DNS=$_" } }) -join '&'
      $cert = New-SelfSignedCertificate -Subject "CN=FaceMarq on $env:COMPUTERNAME" -TextExtension "2.5.29.17={text}$list", '2.5.29.19={text}CA=true&pathlength=0' -KeyUsage DigitalSignature, CertSign, KeyEncipherment -NotAfter (Get-Date).AddMonths(24) -CertStoreLocation Cert:\LocalMachine\My
      $key = New-Secret
      Export-PfxCertificate -Cert $cert -FilePath $pfx -Password (ConvertTo-SecureString $key -AsPlainText -Force) | Out-Null
      Export-Certificate -Cert $cert -FilePath (Join-Path $root 'FaceMarq certificate.cer') | Out-Null
      Import-Certificate -FilePath (Join-Path $root 'FaceMarq certificate.cer') -CertStoreLocation Cert:\LocalMachine\Root | Out-Null
      Remove-Item "Cert:\LocalMachine\My\$($cert.Thumbprint)"
      $settings = @{
        Data = $data
        ConnectionStrings = @{ Default = (Get-Connection $password) }
        Link = @{ Enabled = $true; Port = $TerminalPort; UdpPort = $HeartbeatPort }
        Kestrel = @{ Endpoints = @{ Local = @{ Url = 'http://127.0.0.1:5080' }; Https = @{ Url = "https://*:$Port"; Certificate = @{ Path = $pfx; Password = $key } } } }
      }
      [IO.File]::WriteAllText("$root\server\appsettings.Local.json", ($settings | ConvertTo-Json -Depth 6))
      icacls "$root\server\appsettings.Local.json" /inheritance:r /grant '*S-1-5-32-544:F' '*S-1-5-18:F' 'NT SERVICE\FaceMarq:R' /Q | Out-Null
    }

    if (-not (Get-NetFirewallRule -Group FaceMarq -ErrorAction SilentlyContinue)) {
      New-NetFirewallRule -Group FaceMarq -DisplayName 'FaceMarq web' -Direction Inbound -Protocol TCP -LocalPort $Port -Action Allow | Out-Null
      New-NetFirewallRule -Group FaceMarq -DisplayName 'FaceMarq terminals' -Direction Inbound -Protocol TCP -LocalPort $TerminalPort -Action Allow | Out-Null
      New-NetFirewallRule -Group FaceMarq -DisplayName 'FaceMarq terminal heartbeat' -Direction Inbound -Protocol UDP -LocalPort $HeartbeatPort -Action Allow | Out-Null
    }
    Start-Service FaceMarqDatabase
    # Windows gives a service 30 seconds to start, and a new database can take longer
    Invoke-Checked $exe @('prepare')
    Start-Service FaceMarq
    Wait-Server 'http://localhost:5080'
    $now = Get-Content "$root\server\appsettings.Local.json" -Raw | ConvertFrom-Json
    $web = ([uri]($now.Kestrel.Endpoints.Https.Url -replace '\*', 'x')).Port
    $suffix = if ($web -eq 443) { '' } else { ":$web" }
    $ip = @(Get-Addresses)[0]
    $card = @"
FaceMarq on $env:COMPUTERNAME

On this computer        http://localhost:5080
On all other computers  https://$(if ($given.ContainsKey('Name')) { $Name[0] } else { $ip })$suffix
On the wall terminals   Server IP $ip   Command port $($now.Link.Port)   Heartbeat port $($now.Link.UdpPort)
On a tablet             https://$(if ($given.ContainsKey('Name')) { $Name[0] } else { $ip })$suffix/kiosk

Certificate for other computers and tablets
  $root\FaceMarq certificate.cer
Keep a copy of this file in a safe place. Faces and identity numbers cannot be read without it
  $data\facemarq.key
"@
    [IO.File]::WriteAllText("$root\My FaceMarq addresses.txt", $card)
    Write-Host ''
    Write-Host 'FaceMarq is installed and starts with the computer.' -ForegroundColor Green
    Write-Host ''
    Write-Host $card
    Write-Host ''
    Write-Host "These lines are also in $root\My FaceMarq addresses.txt"
    if (-not $NoBrowser) { Start-Process 'http://localhost:5080' }
  }

  'uninstall' {
    Assert-Admin
    if (-not $installed) { throw 'FaceMarq is not installed as a service here.' }
    Stop-Service FaceMarq, FaceMarqDatabase -Force
    sc.exe delete FaceMarq | Out-Null
    Invoke-Checked "$pg\pg_ctl.exe" @('unregister', '-N', 'FaceMarqDatabase')
    Remove-NetFirewallRule -Group FaceMarq
    Remove-Item 'HKLM:\SOFTWARE\FaceMarq'
    Unregister-ScheduledTask 'FaceMarq backup' -Confirm:$false -ErrorAction SilentlyContinue
    Write-Host "Removed. All data is still in $data. Delete that folder yourself when you no longer need it."
  }

  'backup' {
    if (-not $To) { throw 'Say where the copy should go: -To E:\Backups' }
    if ($installed) { Assert-Admin }
    New-Item -ItemType Directory -Force $To | Out-Null
    if ($Daily) {
      if (-not $installed) { throw 'Daily backups need FaceMarq to be installed first.' }
      $what = New-ScheduledTaskAction -Execute 'powershell.exe' -Argument "-NoProfile -ExecutionPolicy Bypass -File `"$root\facemarq.ps1`" backup -To `"$To`""
      $when = New-ScheduledTaskTrigger -Daily -At '02:30'
      Register-ScheduledTask 'FaceMarq backup' -Action $what -Trigger $when -User 'SYSTEM' -RunLevel Highest -Settings (New-ScheduledTaskSettingsSet -StartWhenAvailable) -Force | Out-Null
      Write-Host "Windows now copies FaceMarq to $To every night at 02:30. Making the first copy now."
    }
    $target = Join-Path $To ("facemarq-" + (Get-Date -Format 'yyyy-MM-dd-HHmm'))
    & $MyInvocation.MyCommand.Path stop
    try {
      robocopy $data $target /E /COPY:DT /XF server.pid *.log /R:2 /W:2 /NFL /NDL /NJH /NJS /NP | Out-Null
      if ($LASTEXITCODE -ge 8) { throw 'Copying failed. The backup is not complete.' }
    }
    finally {
      if ($installed) { Start-Service FaceMarqDatabase; Start-Service FaceMarq } else { & $MyInvocation.MyCommand.Path start -NoBrowser }
    }
    # only copies this script made itself
    Get-ChildItem $To -Directory | Where-Object Name -Match '^facemarq-\d{4}-\d\d-\d\d-\d{4}$' | Sort-Object Name -Descending | Select-Object -Skip 14 | Remove-Item -Recurse -Force
    Write-Host "Backup finished: $target"
  }

  'restore' {
    if (-not $From -or -not (Test-Path "$From\db\PG_VERSION") -or -not (Test-Path "$From\facemarq.key")) { throw 'Say which backup, for example: -From E:\Backups\facemarq-2026-12-31-0230. It has to contain the folder db and the file facemarq.key.' }
    if ($installed) { Assert-Admin }
    & $MyInvocation.MyCommand.Path stop
    $old = "$data-before-" + (Get-Date -Format 'yyyy-MM-dd-HHmm')
    if (Test-Path $data) { Rename-Item $data $old }
    robocopy $From $data /E /COPY:DT /R:2 /W:2 /NFL /NDL /NJH /NJS /NP | Out-Null
    if ($LASTEXITCODE -ge 8) { throw "Copying failed. The data from before is in $old" }
    if ($installed) {
      # the password of the database and the certificate belong to the backup, so the settings have to match it
      $file = "$root\server\appsettings.Local.json"
      $now = Get-Content $file -Raw | ConvertFrom-Json
      $now.ConnectionStrings.Default = $now.ConnectionStrings.Default -replace 'Password=[^;]*$', "Password=$((Get-Content "$data\database.txt" -Raw).Trim())"
      [IO.File]::WriteAllText($file, ($now | ConvertTo-Json -Depth 6))
      if (Test-Path "$old\https.pfx") { Copy-Item "$old\https.pfx" $data -Force }
      Set-DataAccess
      Start-Service FaceMarqDatabase; Start-Service FaceMarq
      Wait-Server 'http://localhost:5080'
    }
    else { & $MyInvocation.MyCommand.Path start -NoBrowser }
    Write-Host "Restored from $From. The data from before is in $old"
  }
}
