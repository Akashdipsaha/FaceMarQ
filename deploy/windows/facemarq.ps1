<#
.SYNOPSIS
  Runs FaceMarq on Windows. Everything it needs is in this folder; nothing is downloaded.

.EXAMPLE
  .\facemarq.ps1 start
  Tries FaceMarq on this computer only. No administrator rights needed. Opens http://localhost:5080

.EXAMPLE
  .\facemarq.ps1 install -Name attendance.example.com, 192.0.2.10
  Installs it for the whole network as two Windows services that start with the computer.
  Run PowerShell as administrator. -Name lists every name or address people will type in the browser.

.EXAMPLE
  .\facemarq.ps1 backup -To E:\Backups
  Copies the database, photos and key. Stops FaceMarq for about a minute; terminals keep their punches meanwhile.

.NOTES
  stop       ends what "start" began
  status     shows whether FaceMarq is running
  uninstall  removes the services and firewall rules. The data folder stays.
#>
param(
  [Parameter(Mandatory, Position = 0)][ValidateSet('start', 'stop', 'install', 'uninstall', 'backup', 'status')][string]$Action,
  [string[]]$Name = @($env:COMPUTERNAME),
  [string]$Folder = "$env:SystemDrive\FaceMarq",
  [int]$Port = 443,
  [int]$TerminalPort = 8000,
  [int]$HeartbeatPort = 8001,
  [int]$DatabasePort = 5433,
  [string]$To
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

function Invoke-Checked([string]$File, [string[]]$Arguments) {
  & $File @Arguments | Out-Host
  if ($LASTEXITCODE -ne 0) { throw "$(Split-Path -Leaf $File) stopped with code $LASTEXITCODE" }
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

function Get-Connection([string]$Password) { "Host=127.0.0.1;Port=$DatabasePort;Database=facemarq;Username=facemarq;Password=$Password" }

function Test-PortFree([int]$Number, [switch]$Udp) {
  if ($Udp) { return -not (Get-NetUDPEndpoint -LocalPort $Number -ErrorAction SilentlyContinue) }
  -not (Get-NetTCPConnection -LocalPort $Number -State Listen -ErrorAction SilentlyContinue)
}

function Wait-Server([string]$Address) {
  foreach ($i in 1..90) {
    try { if ((Invoke-WebRequest "$Address/health" -UseBasicParsing -TimeoutSec 2).StatusCode -eq 200) { return } } catch { }
    Start-Sleep -Seconds 1
  }
  throw "FaceMarq did not answer at $Address. Look at $data\server.log or the Windows event log."
}

switch ($Action) {
  'start' {
    if ($installed) { throw 'FaceMarq is installed as a service on this computer already. Open it in the browser.' }
    $password = Initialize-Database
    & "$pg\pg_ctl.exe" -D "$data\db" status | Out-Null
    if ($LASTEXITCODE -ne 0) {
      # its own window-less process, so that closing this window does not end the database
      Start-Process "$pg\pg_ctl.exe" -ArgumentList "-D `"$data\db`" -l `"$data\database.log`" -o `"-p $DatabasePort -c listen_addresses=127.0.0.1`" -w start" -WindowStyle Hidden -Wait
    }
    if (Test-PortFree 5080) {
      [Environment]::SetEnvironmentVariable('FACEMARQ_ConnectionStrings__Default', (Get-Connection $password), 'Process')
      [Environment]::SetEnvironmentVariable('FACEMARQ_Data', $data, 'Process')
      $p = Start-Process $exe -WindowStyle Hidden -PassThru -RedirectStandardOutput "$data\server.log" -RedirectStandardError "$data\server-errors.log"
      Set-Content "$data\server.pid" $p.Id
    }
    Wait-Server 'http://localhost:5080'
    Start-Process 'http://localhost:5080'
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
    $me = New-Object Security.Principal.WindowsPrincipal ([Security.Principal.WindowsIdentity]::GetCurrent())
    if (-not $me.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) { throw 'Please start PowerShell with "Run as administrator" and try again.' }
    if (-not $installed) {
      foreach ($n in $Port, $TerminalPort) { if (-not (Test-PortFree $n)) { throw "Port $n is used by another program. Choose another one, for example: -Port 5443 -TerminalPort 8100" } }
      if (-not (Test-PortFree $HeartbeatPort -Udp)) { throw "Port $HeartbeatPort (UDP) is used by another program. Choose another one, for example: -HeartbeatPort 8101" }
    }
    # updating: the same command again replaces the program and keeps the data
    if ($installed) { Stop-Service FaceMarq; Stop-Service FaceMarqDatabase }
    New-Item -ItemType Directory -Force $root | Out-Null
    if ($here -ne $root) {
      foreach ($part in 'server', 'postgres') {
        robocopy "$here\$part" "$root\$part" /MIR /XF appsettings.Local.json /NFL /NDL /NJH /NJS /NP | Out-Null
        if ($LASTEXITCODE -ge 8) { throw "Copying $part to $root failed" }
      }
      Copy-Item "$here\facemarq.ps1" $root -Force
    }
    $password = Initialize-Database
    icacls $data /inheritance:r /grant '*S-1-5-32-544:(OI)(CI)F' '*S-1-5-18:(OI)(CI)F' /Q | Out-Null
    icacls "$data\db" /grant '*S-1-5-20:(OI)(CI)F' /T /Q | Out-Null

    if (-not $installed) {
      Invoke-Checked "$pg\pg_ctl.exe" @('register', '-N', 'FaceMarqDatabase', '-U', 'NT AUTHORITY\NetworkService', '-D', "$data\db", '-S', 'auto', '-o', "-p $DatabasePort -c listen_addresses=127.0.0.1")
      New-Service -Name FaceMarq -DisplayName 'FaceMarq' -Description 'Face attendance: web application and terminal link' -BinaryPathName "`"$exe`"" -StartupType Automatic -DependsOn FaceMarqDatabase | Out-Null
      sc.exe config FaceMarq obj= 'NT SERVICE\FaceMarq' | Out-Null
      sc.exe failure FaceMarq reset= 86400 actions= restart/5000/restart/30000/restart/60000 | Out-Null
      New-Item -Force 'HKLM:\SOFTWARE\FaceMarq' | Out-Null
      Set-ItemProperty 'HKLM:\SOFTWARE\FaceMarq' Folder $root
    }
    # the service account reads the network service's folder only through its own entry
    icacls $data /grant 'NT SERVICE\FaceMarq:(OI)(CI)M' /Q | Out-Null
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
    Start-Service FaceMarq
    Wait-Server 'http://localhost:5080'
    $suffix = if ($Port -eq 443) { '' } else { ":$Port" }
    Write-Host ''
    Write-Host "FaceMarq is installed. Create the first account on this computer: http://localhost:5080"
    Write-Host "Everybody else opens:  https://$($Name[0])$suffix"
    Write-Host "Terminals connect to:  this computer, TCP $TerminalPort and UDP $HeartbeatPort"
    Write-Host "Install '$root\FaceMarq certificate.cer' on tablets and PCs, so browsers trust the address."
    Write-Host "Keep a copy of $data\facemarq.key in a safe place. Faces and identity numbers cannot be read without it."
  }

  'uninstall' {
    if (-not $installed) { throw 'FaceMarq is not installed as a service here.' }
    Stop-Service FaceMarq, FaceMarqDatabase -Force
    sc.exe delete FaceMarq | Out-Null
    Invoke-Checked "$pg\pg_ctl.exe" @('unregister', '-N', 'FaceMarqDatabase')
    Remove-NetFirewallRule -Group FaceMarq
    Remove-Item 'HKLM:\SOFTWARE\FaceMarq'
    Write-Host "Removed. All data is still in $data. Delete that folder yourself when you no longer need it."
  }

  'backup' {
    if (-not $To) { throw 'Say where the copy should go: -To E:\Backups' }
    $target = Join-Path $To ("facemarq-" + (Get-Date -Format 'yyyy-MM-dd-HHmm'))
    New-Item -ItemType Directory -Force $target | Out-Null
    & $MyInvocation.MyCommand.Path stop
    try {
      robocopy $data $target /E /R:2 /W:2 /NFL /NDL /NJH /NJS /NP | Out-Null
      if ($LASTEXITCODE -ge 8) { throw 'Copying failed. The backup is not complete.' }
    }
    finally {
      if ($installed) { Start-Service FaceMarqDatabase; Start-Service FaceMarq } else { & $MyInvocation.MyCommand.Path start }
    }
    Write-Host "Backup finished: $target"
  }
}
