# Installing FaceMarQ

> **New to this?** The [step-by-step guide](guide.md) leads you through everything with pictures, from copying the folder to the first closed month.
> This page is the short technical reference.

FaceMarQ has two parts: the **server**, installed once for the whole company, and the **terminals** at the gates.
People need nothing but a browser.

| Where | What to install |
| --- | --- |
| One PC or server that is always on | The FaceMarQ server (this page) |
| Face terminals at the gates | Nothing. They keep their software and get a new server address: [switch-over guide](switch-over.md) |
| Tablets, phones or PCs used as terminals | Nothing. Open the address `/kiosk` in the browser: [below](#a-tablet-as-a-terminal) |
| Office PCs and phones | Nothing. Open the address in the browser |

## What the server needs

Windows 10, Windows Server 2019 or newer, or any Linux with Docker. 4 GB of memory, 20 GB of free disk space, and a fixed
address in the network.

## Try it first

1. Copy the `FaceMarQ` folder to the computer, for example to `D:\FaceMarQ`.
2. Double-click **1 Check this computer**. It only looks, and says what to do if something is missing.
3. Double-click **2 Try FaceMarQ**. The browser opens `http://localhost:5080`.
4. Create the administrator account. You choose the user name and the password.

This works on this computer only and needs no administrator rights. **Stop trying FaceMarQ** ends it. The data stays in the `data` folder.

## Install on a Windows server

Copy the `FaceMarQ` folder to the server and double-click **3 Install FaceMarQ**. It uses the name and addresses of the computer, takes other ports if
443, 8000 or 8001 are in use, and shows the addresses at the end. What was entered while trying comes along.
Give the server its fixed address first: the certificate holds it.

With a name or ports of your own:

1. Copy the `FaceMarQ` folder to the server.
2. Right-click the Start button, choose **Terminal (Admin)** or **PowerShell (Admin)**, and go to the folder.
3. Run the installer. List every name and address people will type into the browser:

   ```powershell
   Set-ExecutionPolicy -Scope Process Bypass
   ```

   ```powershell
   .\facemarq.ps1 install -Name attendance.example.com, 192.0.2.10
   ```

4. On the server, open `http://localhost:5080` and create the administrator account.
5. On other computers, open `https://` and the name you gave. Install the file `FaceMarQ certificate.cer` from the installation folder on them
   (double-click, **Install Certificate**, **Local Machine**, **Trusted Root Certification Authorities**), or the browser warns about the address.

FaceMarQ now starts with the computer. It is installed in `C:\FaceMarQ`; add `-Folder D:\FaceMarQ` for another place. Only administrators can
change the program there, and only administrators and the services can read the data.

**Another program uses a port?** The installer then takes 5443, 8100 and 8101 by itself. To choose them yourself:

```powershell
.\facemarq.ps1 install -Name attendance.example.com -Port 5443 -TerminalPort 8100 -HeartbeatPort 8101
```

| Port | For | Open it in |
| --- | --- | --- |
| 443 TCP | Browsers and tablets | The company network |
| 8000 TCP | Face terminals: punches and jobs | The networks the terminals are in |
| 8001 UDP | Face terminals: sign of life | The networks the terminals are in |

The database is only reachable from the server itself. Terminals speak without strong encryption, so connect branches through a VPN
instead of opening ports 8000 and 8001 to the internet. They prove who they are by their serial number only, so let the firewall accept
these two ports from the addresses of the terminals and from nowhere else.

**Update:** double-click **3 Install FaceMarQ** in the new folder. Data, place, names and ports stay as they are.
**New certificate** (after 24 months, or when the address changed): `.\facemarq.ps1 install -NewCertificate`, with `-Name` if the names changed.
**Back up:** `.\facemarq.ps1 backup -To E:\Backups -Daily` copies everything every night at 02:30 and keeps the last 14 copies. Use another disk. Without `-Daily` it makes one copy now. A folder that ends in `-unfinished` is not a complete copy.
**Go back:** `.\facemarq.ps1 restore -From E:\Backups\facemarq-2026-12-31-0230`.
**Remove:** `.\facemarq.ps1 uninstall`. The data stays until you delete it yourself.

> The file `data\facemarq.key` unlocks faces, photos and identity numbers. Keep a copy somewhere safe and apart from the backups.

## Install with Docker

```bash
git clone https://github.com/Akashdipsaha/FaceMarQ.git
cd FaceMarQ/deploy/docker
cp .env.example .env     # choose a database password and the address
docker compose up -d --build
docker compose logs server | grep Code
```

With a public certificate, set `FACEMARQ_HSTS=true` in `.env`: browsers then never open this name without https. Leave it out with a self-made certificate.

Open the address, enter the code from the log and create the administrator account. A daily database backup is written to `backups/`; the
volume `facemarq_data` holds the photos and the key and needs its own backup.

## A tablet as a terminal

Any tablet, phone or PC with a front camera and a current Chrome or Edge can be a punch terminal.

1. In FaceMarQ open **Terminals, Kiosks** and add one. You get a code that is valid for 15 minutes.
2. On the tablet, open `https://your-address/kiosk`, allow the camera and enter the code.
3. In the browser menu choose **Add to Home screen** and start it from there. It then fills the whole screen.
4. On Android turn on **Screen pinning**, so nobody can leave the page.

Mount it at 1.4 to 1.5 m, out of direct sunlight, with the light on the face and not behind it. Without network it goes on working and sends the
punches later.

## Forgot the administrator password?

On the server, in an administrator window: `C:\FaceMarQ\server\FaceMarq.Server.exe reset-password admin`
