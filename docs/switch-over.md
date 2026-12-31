# Moving from SmartFace to FaceMarQ

The face terminals stay on the wall and keep their own software. **Nothing is installed on them.** A terminal only knows the address of
the server it reports to. Today that is the old server. You change this one address, and the terminal belongs to FaceMarQ.

```
before   terminal ──▶ SmartFace server
after    terminal ──▶ FaceMarQ server
```

Do it in this order. Nothing is lost at any step, and each step can be taken back.

> **Status:** FaceMarQ's terminal connection was built from the messages these terminals exchange and tested with a simulator, not yet with a
> real terminal. Start with **one** terminal and let it run for some days next to the old system before moving the others.

## 1. Before you start

- [ ] FaceMarQ is installed on a computer that is always on ([how](install.md)) and you can sign in.
- [ ] The terminal can reach that computer: same network or VPN, TCP port 8000 and UDP port 8001 open.
- [ ] Take a photo of every settings page of the terminal. That is your way back.
- [ ] You know the administrator ID and passcode of the terminal. The company that installed it has them.
- [ ] You have a USB stick, formatted FAT32.

## 2. Bring your data over

In FaceMarQ: **Setup, Import old records**. Enter the address and login of the SmartFace database, press **Test connection**, then **Start the import**.
FaceMarQ only reads there. It never writes, changes or deletes anything in SmartFace, and it does not need SmartFace afterwards.
When you are done, press **Disconnect**: the login is deleted.

Units, people, shifts, holidays, terminals, stored faces, punches and past months come over. Compare the numbers on the result page with SmartFace.
Then switch on **Follow the old system**, so new punches keep arriving while both systems run.

## 3. Save what is on the terminal

A terminal may hold punches the old server never received, for example after an outage. Save them first.

On the terminal:

1. Press **Menu** and sign in as administrator.
2. Open **USB Management** and insert the USB stick.
3. Open **Export Management** and export, one after the other, **Exp. Admin**, **Exp. All Users**, **Exp. Config. File** and the attendance records.

Never choose *default settings*, *clear* or *initialise* on the terminal. That deletes the people and their faces.

## 4. Point one terminal to FaceMarQ

In FaceMarQ: open **Terminals, Install a terminal**, enter the 16-digit serial number (on the back or bottom of the device, or under **Menu, System Info, Product Info**) and the unit.
The page shows the values to enter.

On the terminal:

1. **Menu**, **System Settings**, **Communication**, **Network**.
2. Leave the terminal's own IP address as it is.
3. Open **Push to Server**. Some versions call it *Server* or *Real-time*.
   - Switch: **On**
   - Server IP: the address of the FaceMarQ computer
   - Command port: **8000**
   - Heartbeat port: **8001**
4. Save, and restart the terminal if it asks for it.

Usually within a minute the FaceMarQ page changes to **Connected**. The names of the menus differ a little between versions; the photos from step 1 show where the old address is.

**It stays offline?**

| Check | How |
| --- | --- |
| The address is reachable | On a PC next to the terminal: `Test-NetConnection 192.0.2.10 -Port 8000` |
| Windows lets it in | The installer adds the firewall rules. A second firewall or router may need them too |
| The serial number is right | **Terminals** shows unknown devices that called in |
| A communication password is set | Enter the same one in the server's settings (`Link:Password`), or remove it on the terminal |

## 5. Try it for a week

- [ ] Someone punches in: it appears in **Today** within seconds, with the right name and time.
- [ ] The terminal's clock is right. FaceMarQ warns from two minutes on, and keeps punches aside when it is more than 10 minutes off.
- [ ] In FaceMarQ, on the terminal's page, press **Read punches again** for the last weeks. Missing punches come in, none twice.
- [ ] Add a new person in FaceMarQ and send them to the terminal. They can punch.
- [ ] At the end of the week compare the register with the paper list or the old system.

**Way back:** enter the old server address again. The terminal goes on as before.

## 6. Move the others

One unit per day, at a quiet hour and not in the last days of a pay month. Repeat steps 3 and 4 for each terminal.

## 7. Switch the old software off

Only when every terminal reports to FaceMarQ and one payroll month has been closed with it.

On the old server:

1. In FaceMarQ run the import a last time, then switch **Follow the old system** off.
2. Back up the SmartFace database in SQL Server Management Studio: right-click the database, **Tasks**, **Back Up**. Copy the file to another disk and keep it. Attendance records have to be kept for years.
3. Copy the website's folder and the folder of its scheduler service to the same place.
4. **Services**: find the SmartFace services, stop each one and set **Startup type** to **Disabled**.
5. **IIS Manager**: select the SmartFace site and choose **Stop**. Do the same with its application pool.
6. Wait a month. If nobody misses anything, remove the site in IIS and uninstall the services. Keep the backup.
7. Close the ports of the old server in the firewall and router, and cancel the vendor's remote access.
8. Change the passwords the old software used, above all the database administrator's (`sa`). They were stored in its settings as plain text.

Do not delete the database itself. Take it offline when you are sure, and keep the backup.

Tell the vendor in writing that the contract ends, and ask for the administrator passcodes of your terminals before you do.
