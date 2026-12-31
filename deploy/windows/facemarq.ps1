<#
.SYNOPSIS
  Runs FaceMarQ on Windows. Everything it needs is in this folder; nothing is downloaded.

.EXAMPLE
  .\facemarq.ps1 check
  Looks whether this computer is ready and says what to do if it is not. Changes nothing.

.EXAMPLE
  .\facemarq.ps1 start
  Tries FaceMarQ on this computer only. No administrator rights needed. Opens http://localhost:8014

.EXAMPLE
  .\facemarq.ps1 install
  Installs it for the whole network as two Windows services that start with the computer. Run PowerShell as administrator.
  What was entered while trying it with "start" is taken along.
  -Name lists every name or address people will type in the browser, the most used first. Without it, the name and addresses of this computer are used.
  The same command again replaces the program with the one in this folder. Data, names and ports stay as they are.
  -NewCertificate makes a new certificate: after 24 months, or when the address of the server has changed.

.EXAMPLE
  .\facemarq.ps1 backup -To E:\Backups
  Copies the database, photos and key. Stops FaceMarQ for about a minute; devices keep their punches meanwhile.
  With -Daily, Windows does this every night at 02:30 and keeps the last 14 copies.

.EXAMPLE
  .\facemarq.ps1 restore -From E:\Backups\facemarq-2026-12-31-0230
  Goes back to a backup. The present data is kept beside it under another name.

.NOTES
  start      starts it, also after it was installed
  stop       ends it until the next start
  status     shows whether FaceMarQ is running
  uninstall  removes the services and firewall rules. The data folder stays.
#>
param(
  [Parameter(Mandatory, Position = 0)][ValidateSet('check', 'start', 'stop', 'install', 'uninstall', 'backup', 'restore', 'status')][string]$Action,
  [string[]]$Name,
  [string]$Folder,
  [int]$Port = 443,
  [Alias("TerminalPort")][int]$DevicePort = 8016,
  [int]$HeartbeatPort = 8016,
  [int]$DatabasePort = 5433,
  [string]$To,
  [string]$From,
  [switch]$Daily,
  [switch]$NewCertificate,
  [switch]$NoBrowser,
  # "stop" from the trial folder must never end the installed FaceMarQ
  [switch]$Trial,
  # the window of a double-click stays open until somebody has read it
  [switch]$Pause
)
$ErrorActionPreference = 'Stop'
# only the message matters to the person in front of the window
trap {
  Write-Host ''
  Write-Host $_.Exception.Message -ForegroundColor Red
  if ($_.FullyQualifiedErrorId -ne $_.Exception.Message) { Write-Host "(facemarq.ps1, line $($_.InvocationInfo.ScriptLineNumber))" -ForegroundColor DarkGray }
  if ($Pause) { Write-Host ''; [void](Read-Host 'Press Enter to close this window') }
  exit 1
}

$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$installed = Get-Service FaceMarQ -ErrorAction SilentlyContinue
$given = $PSBoundParameters
$web = 'http://127.0.0.1:8014' # "localhost" costs two seconds each time, because Windows asks for the IPv6 address first

# Where it was installed. The service knows it too, should the entry in the registry be missing.
function Get-InstalledFolder {
  $entry = (Get-ItemProperty 'HKLM:\SOFTWARE\FaceMarQ' -ErrorAction SilentlyContinue).Folder
  if ($entry) { return $entry }
  $path = (Get-CimInstance Win32_Service -Filter "Name='FaceMarQ'").PathName
  if ($path -match '^"?(.+)\\server\\FaceMarQ\.Server\.exe') { return $Matches[1] }
  throw 'FaceMarQ is installed, but its folder was not found. Install it again with 3 Install FaceMarQ.'
}

$root = $here
if ($Action -eq 'install' -or $installed) {
  $root = if ($installed) { Get-InstalledFolder } else { "$env:SystemDrive\FaceMarQ" }
  if ($Action -eq 'install' -and $Folder) {
    $wanted = [IO.Path]::GetFullPath($Folder).TrimEnd('\')
    if ($wanted -match '^[A-Za-z]:$') { throw 'Choose a folder and not a whole drive, for example: -Folder D:\FaceMarQ' }
    if ($installed -and $wanted -ne $root) { throw "FaceMarQ is installed in $root already. Leave out -Folder to update it there." }
    $root = $wanted
  }
}
$data = Join-Path $root 'data'
$pg = Join-Path $root 'postgres\bin'
$exe = Join-Path $root 'server\FaceMarq.Server.exe'
$settingsFile = Join-Path $root 'server\appsettings.Local.json'

function Invoke-Checked([string]$File, [string[]]$Arguments) {
  & $File @Arguments | Out-Host
  if ($LASTEXITCODE -ne 0) { throw "$(Split-Path -Leaf $File) stopped with code $LASTEXITCODE" }
}

# Long technical output goes to a file and is shown only when something went wrong
function Invoke-Quiet([string]$File, [string[]]$Arguments, [string]$Log) {
  $ErrorActionPreference = 'Continue'
  $said = & $File @Arguments 2>&1 | ForEach-Object { "$_" }
  $code = $LASTEXITCODE
  [IO.File]::WriteAllLines($Log, [string[]]@($said))
  if ($code -ne 0) {
    $said | Select-Object -Last 15 | Out-Host
    throw "$(Split-Path -Leaf $File) stopped with code $code. Everything it said is in $Log"
  }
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
  # initdb gives up its administrator rights, so the person running this needs access in their own name for a moment
  $me = '*' + [Security.Principal.WindowsIdentity]::GetCurrent().User.Value
  if ($Action -eq 'install') { icacls $data /grant "${me}:(OI)(CI)F" /Q | Out-Null }
  try { Invoke-Quiet "$pg\initdb.exe" @('-D', "$data\db", '-U', 'facemarq', '-E', 'UTF8', '--locale=C', '-A', 'scram-sha-256', "--pwfile=$secret") "$data\database-setup.log" }
  finally { if ($Action -eq 'install') { icacls $data /remove:g $me /Q | Out-Null } }
  $password
}

function Read-Settings { if (Test-Path $settingsFile) { Get-Content $settingsFile -Raw | ConvertFrom-Json } }

# The database keeps the port it was given first
function Get-DatabasePort {
  $file = Join-Path $data 'database-port.txt'
  $now = if ($Action -ne 'start') { Read-Settings }
  if ($now.ConnectionStrings.Default -match 'Port=(\d+)') { $n = [int]$Matches[1] }
  elseif (Test-Path $file) { return [int](Get-Content $file -Raw) }
  else {
    $n = $DatabasePort
    while (-not (Test-PortFree $n)) { $n++ }
  }
  New-Item -ItemType Directory -Force $data | Out-Null
  [IO.File]::WriteAllText($file, "$n")
  $n
}

function Get-Connection([string]$Password) { "Host=127.0.0.1;Port=$DatabasePort;Database=facemarq;Username=facemarq;Password=$Password" }

function Test-PortFree([int]$Number, [switch]$Udp) {
  if ($Udp) { return -not (Get-NetUDPEndpoint -LocalPort $Number -ErrorAction SilentlyContinue) }
  -not (Get-NetTCPConnection -LocalPort $Number -State Listen -ErrorAction SilentlyContinue)
}

function Test-Server { try { (Invoke-WebRequest "$web/health" -UseBasicParsing -TimeoutSec 5).Content -eq 'ok' } catch { $false } }

function Wait-Server {
  $end = (Get-Date).AddMinutes(5)
  while ((Get-Date) -lt $end) {
    if (Test-Server) { Write-Host ''; return }
    Write-Host '.' -NoNewline
    Start-Sleep -Seconds 1
  }
  $log = if ($Action -eq 'install' -or $installed) { 'Event Viewer, Windows Logs, Application' } else { "$data\server.log and $data\server-errors.log" }
  throw "FaceMarQ did not answer at http://localhost:8014. The reason is in: $log"
}

# The addresses this computer has in the network, the one that leads to the other computers first.
# Virtual adapters are left out, unless the way out of this computer goes through them, as on a Hyper-V host.
function Get-Addresses {
  $ways = @(Get-NetRoute -AddressFamily IPv4 -DestinationPrefix '0.0.0.0/0' -ErrorAction SilentlyContinue | Sort-Object { $_.RouteMetric + $_.InterfaceMetric } | Select-Object -ExpandProperty InterfaceIndex -Unique)
  $all = @(Get-NetIPAddress -AddressFamily IPv4 -AddressState Preferred -ErrorAction SilentlyContinue | Where-Object { $_.IPAddress -notmatch '^(127|169\.254)\.' })
  foreach ($way in $ways) { $all | Where-Object InterfaceIndex -EQ $way | Select-Object -ExpandProperty IPAddress }
  $all | Where-Object { $_.InterfaceIndex -notin $ways -and $_.InterfaceAlias -notmatch 'vEthernet|WSL|Docker|VirtualBox|VMware' } | Select-Object -ExpandProperty IPAddress
}

# A port somebody asked for has to be free. Without a wish the next one in the list is taken.
function Select-Port([string]$Parameter, [int]$Wanted, [int]$Other, [switch]$Udp) {
  if (Test-PortFree $Wanted -Udp:$Udp) { return $Wanted }
  if ($given.ContainsKey($Parameter) -or -not (Test-PortFree $Other -Udp:$Udp)) { throw "Port $Wanted is used by another program. Choose another one, for example: -$Parameter $($Other + 10)" }
  Write-Host "Port $Wanted is used by another program, so FaceMarQ takes $Other." -ForegroundColor Yellow
  $Other
}

# Nobody but administrators may change the program: Windows runs it with full rights every night
function Protect-Program {
  $acl = New-Object Security.AccessControl.DirectorySecurity
  $acl.SetAccessRuleProtection($true, $false)
  $acl.SetOwner([Security.Principal.SecurityIdentifier]'S-1-5-32-544')
  foreach ($rule in @('S-1-5-32-544', 'FullControl'), @('S-1-5-18', 'FullControl'), @('S-1-5-32-545', 'ReadAndExecute')) {
    $acl.AddAccessRule((New-Object Security.AccessControl.FileSystemAccessRule ([Security.Principal.SecurityIdentifier]$rule[0]), $rule[1], 'ContainerInherit,ObjectInherit', 'None', 'Allow'))
  }
  Set-Acl $root $acl
}

# Files that were here before take the same rights. The settings hold a password and keep their own.
function Protect-Parts {
  foreach ($part in @(Get-Item "$root\server", "$root\postgres", "$root\guides", "$root\facemarq.ps1" -ErrorAction SilentlyContinue)) {
    icacls $part.FullName /setowner '*S-1-5-32-544' /T /C /Q | Out-Null
    if ($part.Name -eq 'server') {
      icacls $part.FullName /reset /Q | Out-Null
      foreach ($inside in Get-ChildItem $part.FullName -Force | Where-Object Name -NE 'appsettings.Local.json') { icacls $inside.FullName /reset /T /C /Q | Out-Null }
    }
    else { icacls $part.FullName /reset /T /C /Q | Out-Null }
  }
}

# The data folder is closed before anything is written into it
function New-DataFolder {
  New-Item -ItemType Directory -Force $data | Out-Null
  icacls $data /inheritance:r /grant '*S-1-5-32-544:(OI)(CI)F' '*S-1-5-18:(OI)(CI)F' /Q | Out-Null
  if ($LASTEXITCODE -ne 0) { throw "The folder $data could not be closed to other users of this computer." }
}

function Set-DataAccess {
  icacls $data /grant 'NT SERVICE\FaceMarQ:(OI)(CI)M' /Q | Out-Null
  icacls "$data\db" /grant '*S-1-5-20:(OI)(CI)F' /T /Q | Out-Null
}

function Copy-Folder([string]$Source, [string]$Target, [string[]]$Options) {
  robocopy $Source $Target @Options /R:5 /W:2 /NFL /NDL /NJH /NJS /NP | Out-Null
  if ($LASTEXITCODE -ge 8) { throw "Copying $Source to $Target failed. Is the disk full, or is a file open?" }
}

function Start-Installed { Start-Service FaceMarQDatabase; Start-Service FaceMarQ }
function Stop-Installed { foreach ($s in 'FaceMarQ', 'FaceMarQDatabase') { if (Get-Service $s -ErrorAction SilentlyContinue) { Stop-Service $s } } }

# Windows marks files from a download or an e-mail and then asks about each program
function Unlock-Files { Get-ChildItem $here -Recurse -File -Include *.exe, *.dll, *.ps1, *.cmd | Unblock-File -ErrorAction SilentlyContinue }

function Assert-Complete {
  foreach ($f in 'server\FaceMarq.Server.exe', 'server\wwwroot\index.html', 'postgres\bin\postgres.exe', 'postgres\share') {
    if (-not (Test-Path (Join-Path $here $f))) { throw "$f is missing. Copy the whole FaceMarQ folder again. If it came as a zip file, right-click it, choose 'Extract All' and start from the extracted folder." }
  }
}

function Start-Trial {
  Assert-Complete
  Unlock-Files
  if (-not (Test-PortFree 8014) -and -not (Test-Server)) { throw 'Another program uses port 8014. End it, or restart the computer, and try again.' }
  $DatabasePort = Get-DatabasePort
  Write-Host 'Starting FaceMarQ. The first time takes about a minute.'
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
  if (Test-PortFree 8014) {
    [Environment]::SetEnvironmentVariable('FACEMARQ_ConnectionStrings__Default', (Get-Connection $password), 'Process')
    [Environment]::SetEnvironmentVariable('FACEMARQ_Data', $data, 'Process')
    # no wall device can reach a trial, and the old software on this computer may need these ports
    [Environment]::SetEnvironmentVariable('FACEMARQ_Link__Enabled', 'false', 'Process')
    $p = Start-Process $exe -WindowStyle Hidden -PassThru -RedirectStandardOutput "$data\server.log" -RedirectStandardError "$data\server-errors.log"
    Set-Content "$data\server.pid" $p.Id
  }
  Wait-Server
}

function Stop-Trial([string]$At) {
  $pidFile = Join-Path $At 'data\server.pid'
  if (Test-Path $pidFile) {
    $p = Get-Process -Id (Get-Content $pidFile) -ErrorAction SilentlyContinue
    if ($p -and $p.Path -eq (Join-Path $At 'server\FaceMarq.Server.exe')) { Stop-Process -Id $p.Id; $p.WaitForExit() }
    Remove-Item $pidFile
  }
  if (Test-Path "$At\data\db\postmaster.pid") { & "$At\postgres\bin\pg_ctl.exe" -D "$At\data\db" stop -m fast | Out-Null }
}

switch ($Action) {
  'check' {
    $script:bad = 0
    function Show([bool]$Good, [string]$What, [string]$Help) {
      if ($Good) { Write-Host '  OK    ' -ForegroundColor Green -NoNewline; Write-Host $What }
      else { $script:bad++; Write-Host '  LOOK  ' -ForegroundColor Yellow -NoNewline; Write-Host $What; Write-Host "        $Help" -ForegroundColor DarkGray }
    }
    $os = Get-CimInstance Win32_OperatingSystem
    Write-Host ''
    Write-Host "Is $env:COMPUTERNAME ready for FaceMarQ?"
    Show ([Environment]::Is64BitOperatingSystem -and [Environment]::OSVersion.Version.Build -ge 17763) $os.Caption 'FaceMarQ needs 64-bit Windows 10, Windows 11, or Windows Server 2019 or newer.'
    Show ($os.TotalVisibleMemorySize -gt 3.5MB) ('{0:N0} GB of memory' -f ($os.TotalVisibleMemorySize / 1MB)) 'At least 4 GB are needed.'
    if ($here -match '^\\\\') { Show $false 'This folder is on another computer' 'Copy the FaceMarQ folder to a disk of this computer and start from there.' }
    # it is tried in this folder, and installed on the drive of Windows
    foreach ($drive in @($root, $(if ($Folder) { $Folder } else { $env:SystemDrive })) -match '^[A-Za-z]:' -replace ':.*$', '' | Select-Object -Unique) {
      $free = (Get-PSDrive $drive).Free
      Show ($free -gt 20GB) ('{0:N0} GB free on drive {1}' -f ($free / 1GB), $drive.ToUpper()) 'At least 20 GB should be free.'
    }
    $whole = $true; try { Assert-Complete } catch { $whole = $false; $why = $_.Exception.Message }
    Show $whole 'FaceMarQ folder complete' $why
    if ($installed) { Write-Host '  FaceMarQ is installed here. Its ports are in use by itself.' }
    else {
      Show (Test-PortFree 8014) 'Port 8014 for this computer' 'Another program uses it, or you are trying FaceMarQ right now: then double-click Stop trying FaceMarQ and check again. FaceMarQ cannot do without this port.'
      Show (Test-PortFree $Port) "Port $Port for browsers" 'Often IIS or another website. The installer takes 5443 by itself, and the address then ends in :5443'
      Show (Test-PortFree $DevicePort) "Port $DevicePort for wall devices" 'Often the old attendance software. The installer takes 8116 by itself; enter that number on the devices.'
      Show (Test-PortFree $HeartbeatPort -Udp) "Port $HeartbeatPort for the heartbeat of wall devices" 'Often the old attendance software. The installer takes 8116 by itself; enter that number on the devices.'
    }
    $ip = @(Get-Addresses)
    Show ($ip.Count -gt 0) "Address in the network: $($ip[0])$(if ($ip.Count -gt 1) { "   (others: $($ip[1..9] -join ', '))" })" 'Connect the computer to the network.'
    $changing = @(Get-NetIPAddress -AddressFamily IPv4 -ErrorAction SilentlyContinue | Where-Object { $_.IPAddress -eq $ip[0] -and $_.PrefixOrigin -eq 'Dhcp' })
    Show ($changing.Count -eq 0) 'Fixed address in the network' 'The router gives this address and may change it one day. Before you install, ask your network person for a fixed address (a DHCP reservation). With a reservation this line stays, and all is well.'
    Show ((Get-TimeZone).BaseUtcOffset.TotalMinutes -eq 330) "Time zone: $((Get-TimeZone).Id)" 'For India this should be India Standard Time.'
    Write-Host ''
    if ($script:bad) { Write-Host "$($script:bad) to look at. The lines above say what to do." -ForegroundColor Yellow } else { Write-Host 'Everything is ready.' -ForegroundColor Green }
  }

  'start' {
    if ($installed) {
      if ((Read-Settings).Kestrel.Endpoints.Local.Url -notmatch ':8014$') { throw 'An older FaceMarQ is installed on this computer. Double-click 3 Install FaceMarQ to update it. Everything you entered stays.' }
      if (-not (Test-Server)) { Assert-Admin; Start-Installed; Wait-Server }
      Write-Host 'FaceMarQ is installed on this computer and running at http://localhost:8014'
    }
    else {
      Start-Trial
      Write-Host 'FaceMarQ is running at http://localhost:8014 (this computer only). You can close this window.'
      Write-Host 'To end FaceMarQ, double-click Stop trying FaceMarQ.'
    }
    if (-not $NoBrowser) { Start-Process 'http://localhost:8014' }
  }

  'stop' {
    if ($installed -and $Trial) { Write-Host 'FaceMarQ is installed here and goes on running. There is nothing to stop.' }
    elseif ($installed) { Assert-Admin; Stop-Installed; Write-Host 'Stopped. It starts again with the computer, or with: facemarq.ps1 start' }
    else { Stop-Trial $root; Write-Host 'Stopped. The data stays in the data folder.' }
  }

  'status' {
    if ($installed) { Get-Service FaceMarQ, FaceMarQDatabase | Format-Table Name, Status, StartType -AutoSize }
    elseif (Test-Server) { 'Running at http://localhost:8014' } else { 'Not running' }
  }

  'install' {
    Assert-Admin
    Assert-Complete
    Unlock-Files
    if (-not $installed) { Stop-Trial $here }
    # Every part is looked at on its own, so an installation that broke off can simply be started again.
    # What the settings say about names and ports stays, unless somebody asks for something else.
    $before = Read-Settings
    if ($before) {
      # the page on this computer had another port in the first versions
      if ($before.Kestrel.Endpoints.Local.Url -notmatch ':8014$' -and -not (Test-PortFree 8014)) { throw 'Port 8014 is used by another program. FaceMarQ needs it on this computer.' }
      $oldPort = ([uri]($before.Kestrel.Endpoints.Https.Url -replace '\*', 'x')).Port
      $Port = if ($given.ContainsKey('Port') -and $Port -ne $oldPort) { Select-Port Port $Port 5443 } else { $oldPort }
      $DevicePort = if ($given.ContainsKey('DevicePort') -and $DevicePort -ne $before.Link.Port) { Select-Port DevicePort $DevicePort 8116 } else { $before.Link.Port }
      $HeartbeatPort = if ($given.ContainsKey('HeartbeatPort') -and $HeartbeatPort -ne $before.Link.UdpPort) { Select-Port HeartbeatPort $HeartbeatPort 8116 -Udp } else { $before.Link.UdpPort }
    }
    else {
      Stop-Installed
      if (-not (Test-PortFree 8014)) { throw 'Port 8014 is used by another program. FaceMarQ needs it on this computer.' }
      $Port = Select-Port Port $Port 5443
      $DevicePort = Select-Port DevicePort $DevicePort 8116
      $HeartbeatPort = Select-Port HeartbeatPort $HeartbeatPort 8116 -Udp
    }
    $oldNames = @($before.Names | Where-Object { $_ })
    $names = @($Name -split '[,;\s]+' | Where-Object { $_ })
    if ($names -and $before -and ($names -join ',') -ne ($oldNames -join ',')) { $NewCertificate = $true }
    if (-not $names) { $names = $oldNames }

    if ($installed -and $before) { Write-Host 'FaceMarQ is installed already. The program is replaced, the data and settings stay.' }
    Stop-Installed
    try {
      New-Item -ItemType Directory -Force $root | Out-Null
      Protect-Program
      if ($here -ne $root) {
        New-DataFolder
        if (-not (Test-Path "$data\db") -and (Test-Path "$here\data\db")) {
          Write-Host 'Bringing along what you entered while trying FaceMarQ.'
          Copy-Folder "$here\data" $data '/E', '/XF', 'server.pid', '*.log'
        }
        foreach ($part in 'server', 'postgres', 'guides') { Copy-Folder "$here\$part" "$root\$part" '/MIR', '/XF', 'appsettings.Local.json' }
        Copy-Item "$here\facemarq.ps1" $root -Force
      }
      else { New-DataFolder }
      Protect-Parts
      $DatabasePort = Get-DatabasePort
      $password = Initialize-Database

      New-Item -Force 'HKLM:\SOFTWARE\FaceMarQ' | Out-Null
      Set-ItemProperty 'HKLM:\SOFTWARE\FaceMarQ' Folder $root
      if (-not (Get-Service FaceMarQDatabase -ErrorAction SilentlyContinue)) {
        Invoke-Checked "$pg\pg_ctl.exe" @('register', '-N', 'FaceMarQDatabase', '-U', 'NT AUTHORITY\NetworkService', '-D', "$data\db", '-S', 'auto', '-o', "-p $DatabasePort -c listen_addresses=127.0.0.1")
      }
      if (-not (Get-Service FaceMarQ -ErrorAction SilentlyContinue)) {
        New-Service -Name FaceMarQ -DisplayName 'FaceMarQ' -Description 'Face attendance: web application and device link' -BinaryPathName "`"$exe`"" -StartupType Automatic -DependsOn FaceMarQDatabase | Out-Null
      }
      foreach ($order in @('config', 'FaceMarQ', 'obj=', 'NT SERVICE\FaceMarQ', 'DisplayName=', 'FaceMarQ'), @('failure', 'FaceMarQ', 'reset=', '86400', 'actions=', 'restart/5000/restart/30000/restart/60000')) {
        & "$env:SystemRoot\System32\sc.exe" $order | Out-Null
        if ($LASTEXITCODE -ne 0) { throw "Windows did not accept the service FaceMarQ (code $LASTEXITCODE)." }
      }
      # without its own name in the event log, Windows would drop what the service has to say
      if (-not [Diagnostics.EventLog]::SourceExists('FaceMarq.Server')) { [Diagnostics.EventLog]::CreateEventSource('FaceMarq.Server', 'Application') }
      Set-DataAccess
      icacls "$root\server" /grant 'NT SERVICE\FaceMarQ:(OI)(CI)RX' /Q | Out-Null
      icacls "$root\postgres" /grant '*S-1-5-20:(OI)(CI)RX' /Q | Out-Null

      # cameras and location only work over https, so the server gets its own certificate
      $pfx = Join-Path $data 'https.pfx'
      $key = $before.Kestrel.Endpoints.Https.Certificate.Password
      if ($NewCertificate -or -not $key -or -not (Test-Path $pfx)) {
        $all = $(if ($names) { $names } else { @($env:COMPUTERNAME) + @(Get-Addresses) }) + 'localhost' | Select-Object -Unique
        $list = ($all | ForEach-Object { if ($_ -as [Net.IPAddress]) { "IPAddress=$_" } else { "DNS=$_" } }) -join '&'
        $cert = New-SelfSignedCertificate -Subject "CN=FaceMarQ on $env:COMPUTERNAME" -TextExtension "2.5.29.17={text}$list", '2.5.29.19={text}CA=true&pathlength=0' -KeyUsage DigitalSignature, CertSign, KeyEncipherment -NotAfter (Get-Date).AddMonths(24) -CertStoreLocation Cert:\LocalMachine\My
        $key = New-Secret
        Export-PfxCertificate -Cert $cert -FilePath $pfx -Password (ConvertTo-SecureString $key -AsPlainText -Force) | Out-Null
        Export-Certificate -Cert $cert -FilePath (Join-Path $root 'FaceMarQ certificate.cer') | Out-Null
        Import-Certificate -FilePath (Join-Path $root 'FaceMarQ certificate.cer') -CertStoreLocation Cert:\LocalMachine\Root | Out-Null
        Remove-Item "Cert:\LocalMachine\My\$($cert.Thumbprint)"
        if ($before) { Write-Host 'A new certificate was made. Install it on the other computers, phones and tablets.' -ForegroundColor Yellow }
      }
      # settings somebody added by hand stay
      $settings = if ($before) { $before } else { New-Object psobject }
      $link = if ($before.Link) { $before.Link } else { New-Object psobject }
      $link | Add-Member -Force -NotePropertyMembers @{ Enabled = $true; Port = $DevicePort; UdpPort = $HeartbeatPort }
      $settings | Add-Member -Force -NotePropertyMembers @{
        Data = $data
        Names = @($names)
        ConnectionStrings = @{ Default = (Get-Connection $password) }
        Link = $link
        Kestrel = @{ Endpoints = @{ Local = @{ Url = 'http://127.0.0.1:8014' }; Https = @{ Url = "https://*:$Port"; Certificate = @{ Path = $pfx; Password = $key } } } }
      }
      if (-not (Test-Path $settingsFile)) { New-Item -ItemType File $settingsFile | Out-Null }
      icacls $settingsFile /inheritance:r /grant:r '*S-1-5-32-544:F' '*S-1-5-18:F' 'NT SERVICE\FaceMarQ:R' /Q | Out-Null
      [IO.File]::WriteAllText($settingsFile, ($settings | ConvertTo-Json -Depth 8))

      Remove-NetFirewallRule -Group FaceMarQ -ErrorAction SilentlyContinue
      foreach ($rule in @('FaceMarQ web', 'TCP', $Port), @('FaceMarQ devices', 'TCP', $DevicePort), @('FaceMarQ device heartbeat', 'UDP', $HeartbeatPort)) {
        New-NetFirewallRule -Group FaceMarQ -DisplayName $rule[0] -Direction Inbound -Protocol $rule[1] -LocalPort $rule[2] -Action Allow | Out-Null
      }

      $suffix = if ($Port -eq 443) { '' } else { ":$Port" }
      $ip = @(Get-Addresses)[0]
      $address = "https://$(if ($names) { $names[0] } else { $ip })$suffix"
      $card = @"
FaceMarQ on $env:COMPUTERNAME

On this computer        http://localhost:8014
On all other computers  $address
On the devices          Server IP $ip   Command port $DevicePort   Heartbeat port $HeartbeatPort
On a tablet             $address/kiosk

Certificate for other computers and tablets
  $root\FaceMarQ certificate.cer
Keep a copy of this file in a safe place. Faces and identity numbers cannot be read without it
  $data\facemarq.key
"@
      [IO.File]::WriteAllText("$root\My FaceMarQ addresses.txt", ($card -replace "`r?`n", "`r`n"))
      Start-Service FaceMarQDatabase
      # Windows gives a service 30 seconds to start, and a new database can take longer
      Write-Host 'Preparing the database.'
      Invoke-Quiet $exe @('prepare') "$data\prepare.log"
      Start-Service FaceMarQ
    }
    catch {
      # an update that breaks off should not leave the gates without a server
      if ($installed) { try { Start-Installed } catch { } }
      throw
    }
    Wait-Server
    Write-Host ''
    Write-Host 'FaceMarQ is installed and starts with the computer.' -ForegroundColor Green
    Write-Host ''
    Write-Host $card
    Write-Host ''
    Write-Host "These lines are also in $root\My FaceMarQ addresses.txt"
    if (-not $NoBrowser) { Start-Process 'http://localhost:8014' }
  }

  'uninstall' {
    Assert-Admin
    $database = Get-Service FaceMarQDatabase -ErrorAction SilentlyContinue
    if (-not $installed -and -not $database) { throw 'FaceMarQ is not installed as a service here.' }
    Stop-Installed
    if ($installed) { & "$env:SystemRoot\System32\sc.exe" delete FaceMarQ | Out-Null }
    if ($database) { Invoke-Checked "$pg\pg_ctl.exe" @('unregister', '-N', 'FaceMarQDatabase') }
    Remove-NetFirewallRule -Group FaceMarQ -ErrorAction SilentlyContinue
    Remove-Item 'HKLM:\SOFTWARE\FaceMarQ' -ErrorAction SilentlyContinue
    Unregister-ScheduledTask 'FaceMarQ backup' -Confirm:$false -ErrorAction SilentlyContinue
    if ([Diagnostics.EventLog]::SourceExists('FaceMarq.Server')) { [Diagnostics.EventLog]::DeleteEventSource('FaceMarq.Server') }
    Write-Host "Removed. All data is still in $data. Delete that folder yourself when you no longer need it."
  }

  'backup' {
    if (-not $To) { throw 'Say where the copy should go: -To E:\Backups' }
    if ($To -match '"') { throw 'Write the folder without a backslash at the end, for example: -To "E:\My Backups"' }
    if ($installed) { Assert-Admin }
    New-Item -ItemType Directory -Force $To | Out-Null
    $To = (Resolve-Path $To).ProviderPath
    if ($Daily) {
      if (-not $installed) { throw 'Daily backups need FaceMarQ to be installed first.' }
      # a single backslash before the closing quote would swallow the quote
      $what = New-ScheduledTaskAction -Execute 'powershell.exe' -Argument "-NoProfile -ExecutionPolicy Bypass -File `"$root\facemarq.ps1`" backup -To `"$($To -replace '\\$', '\\')`""
      $when = New-ScheduledTaskTrigger -Daily -At '02:30'
      Register-ScheduledTask 'FaceMarQ backup' -Action $what -Trigger $when -User 'SYSTEM' -RunLevel Highest -Settings (New-ScheduledTaskSettingsSet -StartWhenAvailable) -Force | Out-Null
      Write-Host "Windows now copies FaceMarQ to $To every night at 02:30. Making the first copy now."
    }
    # only copies this script made itself are ever deleted
    $made = '^facemarq-\d{4}-\d\d-\d\d-\d{4}'
    Get-ChildItem $To -Directory | Where-Object Name -Match "$made-unfinished$" | Remove-Item -Recurse -Force
    $target = Join-Path $To ("facemarq-" + (Get-Date -Format 'yyyy-MM-dd-HHmm'))
    if (Test-Path $target) { throw "There is a copy from this minute already: $target" }
    New-Item -ItemType Directory "$target-unfinished" | Out-Null
    if ($installed) {
      # the copy holds the key and all data. Disks formatted with FAT32 or exFAT know no rights.
      icacls "$target-unfinished" /inheritance:r /grant '*S-1-5-32-544:(OI)(CI)F' '*S-1-5-18:(OI)(CI)F' /Q 2>$null | Out-Null
      if ($LASTEXITCODE -ne 0) { Write-Host 'This disk cannot be closed to other users. Lock it away.' -ForegroundColor Yellow }
    }
    try {
      if ($installed) { Stop-Installed } else { Stop-Trial $root }
      Copy-Folder $data "$target-unfinished" '/E', '/COPY:DT', '/XF', 'server.pid', '*.log'
    }
    finally {
      if ($installed) { Start-Installed } else { Start-Trial }
    }
    Rename-Item "$target-unfinished" $target
    Get-ChildItem $To -Directory | Where-Object Name -Match "$made$" | Sort-Object Name -Descending | Select-Object -Skip 14 | Remove-Item -Recurse -Force
    Write-Host "Backup finished: $target"
  }

  'restore' {
    if ($installed) { Assert-Admin }
    if (-not $From -or -not (Test-Path "$From\db\PG_VERSION") -or -not (Test-Path "$From\facemarq.key")) { throw 'Say which backup, for example: -From E:\Backups\facemarq-2026-12-31-0230. It has to contain the folder db and the file facemarq.key.' }
    $old = "$data-before-" + (Get-Date -Format 'yyyy-MM-dd-HHmmss')
    $settings = if ($installed) { Get-Content $settingsFile -Raw }
    $DatabasePort = Get-DatabasePort
    try {
      if ($installed) { Stop-Installed; Rename-Item $data $old; New-DataFolder } else { Stop-Trial $root; Rename-Item $data $old }
      Copy-Folder $From $data '/E', '/COPY:DT', '/XF', 'server.pid', '*.log'
      # the port belongs to this computer and not to the one the backup comes from
      [IO.File]::WriteAllText("$data\database-port.txt", "$DatabasePort")
      if ($installed) {
        # the password of the database belongs to the backup, the certificate to this computer
        $now = $settings | ConvertFrom-Json
        $now.ConnectionStrings.Default = Get-Connection (Get-Content "$data\database.txt" -Raw).Trim()
        [IO.File]::WriteAllText($settingsFile, ($now | ConvertTo-Json -Depth 8))
        if (Test-Path "$old\https.pfx") { Copy-Item "$old\https.pfx" $data -Force }
        Set-DataAccess
        Start-Service FaceMarQDatabase
        Invoke-Quiet $exe @('prepare') "$data\prepare.log"
        Start-Service FaceMarQ
        Wait-Server
      }
      else { Start-Trial }
    }
    catch {
      $why = $_.Exception.Message
      if ($installed) { Stop-Installed; [IO.File]::WriteAllText($settingsFile, $settings) } else { Stop-Trial $root }
      if (Test-Path $old) {
        if (Test-Path $data) {
          # the message may name one of these files
          Copy-Item "$data\*.log" $old -Force
          Remove-Item $data -Recurse -Force
        }
        Rename-Item $old $data
      }
      if ($installed) { Start-Installed } else { Start-Trial }
      throw "$why`nThe backup was not brought back. FaceMarQ runs with the data from before."
    }
    Write-Host "Restored from $From. The data from before is in $old"
  }
}
if ($Pause) { Write-Host ''; [void](Read-Host 'Press Enter to close this window') }
