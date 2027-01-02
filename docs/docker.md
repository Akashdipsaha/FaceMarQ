# FaceMarQ in Docker

Everything runs in four small containers: the web page, the server, the database, and a nightly backup.

| Port | For | Who has to reach it |
| --- | --- | --- |
| **8014** TCP | The web page and tablets | Everybody in the company network |
| **8016** TCP and UDP | The devices on the walls | Only the networks the devices are in |

Never open these ports to the internet. Units at other places are connected through a VPN.

## Move it to your server

The folder `FaceMarQ-docker` holds everything. The server needs no internet and no source code, only Docker.

**What the server needs:** a 64-bit Intel or AMD processor, 4 GB of memory, 20 GB of free disk space, a **fixed address**, and
Docker Engine with the compose plugin (Linux) or Docker Desktop (Windows). To look whether Docker is there, type this on the server:

```bash
docker compose version
```

You see a version number? Good. You see "not found"? Install Docker first, or ask whoever looks after the server.

> **Windows Server with Docker Desktop?** It works when Docker Desktop runs there with Linux containers. But Docker Desktop starts only when somebody signs in
> to Windows. So after every restart of the server: sign in, wait until Docker Desktop says that it is running, and then close the remote desktop window with the
> **X**. Do not choose "Sign out", or FaceMarQ stops. The ordinary `FaceMarQ` folder with **3 Install FaceMarQ** has no such limit and needs no Docker.

### Step 1: Copy the folder

Copy the **whole** folder `FaceMarQ-docker` to the server, by USB stick or over the network. Or from PowerShell, with your user name and address:

```powershell
scp -r "D:\Attendance App\dist\FaceMarQ-docker" admin@192.0.2.10:facemarq
```

> The folder `my-data` in it holds your people, users, settings and the key to the faces. Treat it like the attendance records themselves. Delete it
> from the stick and from the server when FaceMarQ runs there.

### Step 2: Start it

**Linux:** sign in to the server and type:

```bash
cd facemarq
```

```bash
sudo sh start.sh
```

**Windows:** double-click **Start on Windows**.

It asks for the address of this server. Type the fixed address, for example `192.0.2.10`, or press Enter if the suggested one is right.
After one to three minutes you see your addresses. They are also in the file `FaceMarQ addresses.txt`:

```
FaceMarQ
  In the browser      https://192.0.2.10:8014
  Tablets as kiosks   https://192.0.2.10:8014/kiosk
  On the devices      Server IP 192.0.2.10   Command port 8016   Heartbeat port 8016
```

### Step 3: Open the firewall

The computers have to reach port 8014, the devices port 8016. On Linux, Docker opens both by itself, and `ufw` does **not** hold them back. So ask your network
person to let only the networks of the devices through to 8016, in the router or the firewall in front of the server.

On Windows open **PowerShell (Admin)**:

```powershell
New-NetFirewallRule -DisplayName FaceMarQ -Direction Inbound -Protocol TCP -LocalPort 8014,8016 -Action Allow
```

```powershell
New-NetFirewallRule -DisplayName "FaceMarQ heartbeat" -Direction Inbound -Protocol UDP -LocalPort 8016 -Action Allow
```

**The devices are set to other ports already,** for example 9922 and 9924? Then they can stay as they are. On Windows open PowerShell (Admin) in the folder of FaceMarQ and type, with your numbers:

```powershell
powershell -ExecutionPolicy Bypass -File device-ports.ps1 -Command 9922 -Heartbeat 9924
```

FaceMarQ then listens on these ports too, and for five minutes the window shows who calls. Does Windows pass the port on to another server, for example the old one (`netsh interface portproxy show all`)? The script asks, ends that, and remembers it: `device-ports.ps1 -Back` puts everything back. On Linux, write this into a file `compose.override.yaml` beside `compose.yaml`, then type `docker compose up -d`:

```yaml
services:
  server:
    ports:
      - "9922:8016/tcp"
      - "9924:8016/udp"
```

### Step 4: Open it

1. On your own computer open the first address, for example `https://192.0.2.10:8014`.
2. The browser warns, because the certificate is your own. Copy `FaceMarQ certificate.crt` from the folder on the server to your computer. Double-click it,
   then **Install Certificate**, **Local Machine**, **Place all certificates in the following store**, **Browse**, **Trusted Root Certification Authorities**.
   Close the browser and open the address again. The warning is gone. Do this once on every computer and tablet.
3. Sign in with the **same user name and password as before**. Did you move without your data, the start showed a **setup code**: enter it and create your account.
4. Open **Device Manager**. Your devices are in the list.

### Step 5: Point the devices to the new server

Enter the line **On the devices** on each device, first on one. The file `Connect a device.md` in the folder, or the *device guide*, shows it step by step. Stop the FaceMarQ on the old computer
(**Stop trying FaceMarQ**), so that nobody works in the wrong one by mistake.

## Everyday things

**On Linux** first become administrator and go to the folder, then everything below works as written. Put your own user name in place of `admin`:

```bash
sudo -i
```

```bash
cd /home/admin/facemarq
```

Type these in the folder on the server.

| You want to | Type |
| --- | --- |
| See whether it runs | `docker compose ps` |
| Read what the server says | `docker compose logs server --tail 50` |
| See why a device is not let in | `docker compose logs server --since 1h`, the lines with `Device at` |
| Stop it | `docker compose down` |
| Start it | `docker compose up -d` |
| Change the address | `sh start.sh 192.0.2.20`, or `powershell -ExecutionPolicy Bypass -File start.ps1 192.0.2.20` |
| Set a new password for `admin` | `docker compose exec server facemarq reset-password admin` |

It starts by itself after a restart of the server. With Docker Desktop on Windows, that is as soon as somebody signs in to Windows.

> **Never** type `docker compose down -v`. The `-v` deletes all data.

**Update:** when there is a new version, administrators see **Update** at the top of every page and under **Setup**, **System**. Click it, then **Update now**.
FaceMarQ fetches the version from GitHub, checks it, saves the database and starts again, which takes about a minute. All data stays. If the new version does not
start, the one before comes back by itself. The server needs internet access for this: `github.com` and `githubusercontent.com` on port 443. It sends nothing about
you, it only fetches. To switch it off, put `FACEMARQ_UPDATES=` into `.env` and type `docker compose up -d`.

**A new version starts but does not work well?** Administrators go back with one click: **Setup**, **System**, **Go back to …**. Does the page not open at all? Then type:

```bash
docker compose run --rm --no-deps server go-back
```

```bash
docker compose restart server
```

The copy of the database from before the last update is in the database container. This takes it out, and *Bring a backup back* below says how to use it:

```bash
docker compose cp db:/var/lib/postgresql/before-update.dump backups/before-update.dump
```

**Update by hand,** without internet or when the file `compose.yaml` has changed:

**Update on Windows:** copy the folder `FaceMarQ-update` anywhere onto the server and double-click **Update FaceMarQ** in it. It finds FaceMarQ by itself, saves the
database to `backups\before-update.dump` first, and brings in the new version. Everybody's data stays. FaceMarQ is away for about a minute.
Whoever has the source makes the folder with `bash tools/package-docker.sh --update`.

**Update on Linux:** copy the new files over the old ones. Your `.env` and `backups` stay, and `my-data` is not needed. Then start it as in step 2. In PowerShell:

```powershell
scp "D:\Attendance App\dist\FaceMarQ-docker\*" admin@192.0.2.10:facemarq/
```

## Backups

Every night at two, a copy of the database (`facemarq-Mon.dump`) and of the files (`files-Mon.tar.gz`) goes to the folder `backups`, for the last
seven days. **Copy this folder to another machine regularly.** The key that unlocks the faces is left out on purpose. Copy it once and keep it somewhere safe,
together with a copy of the file `.env`:

```bash
docker compose cp server:/data/facemarq.key .
```

The program has to be at least as new as the backup: on a new server, bring in the newest package first.

**Bring a backup back**, for example the one of Monday. On a new server first do steps 1 and 2 without `my-data`, and copy the folder `backups` over:

```bash
docker compose stop server
```

```bash
docker compose exec -T db pg_restore -U facemarq -d facemarq --clean --if-exists --no-owner < backups/facemarq-Mon.dump
```

Only on a new server, bring the key back too, **before** the next command:

```bash
docker compose cp facemarq.key server:/data/facemarq.key
```

```bash
docker compose run --rm --no-deps -T --user root --entrypoint sh server -c "tar xzf - -C /data && chown -R app /data && chmod 600 /data/facemarq.key" < backups/files-Mon.tar.gz
```

```bash
docker compose start server
```

## Settings

The file `.env` holds the address, both ports and the password of the database. After a change, run `docker compose up -d`.

- **A certificate of your own:** put both files into the folder `certs` and set `FACEMARQ_TLS=tls /certs/name.crt /certs/name.key`.
  After renewing them, type `docker compose restart web`. With a public certificate you can also set `FACEMARQ_HSTS=true`, never with one of your own making.
- **Another web server does https already:** set `FACEMARQ_CADDYFILE=Caddyfile.http` and let it pass requests on to `http://` this machine `:8014`.
  Without https, browsers keep the camera closed: no faces by camera and no kiosks.
- **Another port for the devices:** change `FACEMARQ_DEVICE_PORT`, and enter the new number on the devices.
- **The company uses 172.30.80.x itself?** Choose another network with `FACEMARQ_SUBNET`. The clock of the nightly backup is `FACEMARQ_TIMEZONE`.

## Make the folder yourself

On a Windows PC with the [tools for developers](developing.md), Git Bash and Docker Desktop:

```bash
bash tools/package-docker.sh
```

With `--with-data` it takes along the data of the FaceMarQ that runs from `dist/FaceMarQ` on the same PC.

To build everything inside Docker from the source instead:

```bash
cd deploy/docker
cp .env.example .env     # choose a database password and the address
FACEMARQ_VERSION=1.0.$(git rev-list --count --first-parent HEAD) docker compose up -d --build
```

The number matters: without it, a version that the Update button brought in counts as newer. Open the page once, then look for the setup code:

```bash
docker compose logs server | grep Code
```
