# Connect a device to FaceMarQ

> **Nothing is installed on the device.** It keeps its own software, its people and their faces. You only change one thing: the **address it reports to**. Until now that is the old server. From now on it is FaceMarQ.

**Takes:** about 20 minutes for the first device, 10 for each other one.

Do one step, look whether you see what is written here, then do the next. Words in **bold** are the words to look for on the screen. The pictures show made-up names, and `192.0.2.10` is only an example address.

> **Begin with one device only.** The connection was tested with a simulator, not yet with a real device. Choose a device that few people use, not in the last days of a pay month, and keep the old software running. Move the others after a good week.
>
> A device reports to **one** server only. After the change, its new punches arrive in FaceMarQ and no longer in the old software.

## Before you go to the device

- [ ] **The server has a fixed address.** The server is the computer FaceMarQ runs on. Ask your network person for "a fixed address for this computer" **before** you install. It has to stay on day and night: in Windows open **Settings**, **System**, **Power**, and choose **Never** for sleep.
- [ ] **FaceMarQ is installed, not only being tried.** While you are only trying it, no device can reach it. On the server open the FaceMarQ folder, double-click **3 Install FaceMarQ** and click **Yes**. Does it run in Docker? Then it is installed already.
- [ ] **Your units and people are in FaceMarQ**, best through **Setup**, **Import old records**. Each person's **Device number** has to be the number the device knows them by. Open two or three people and compare, or punches go to the wrong person.
- [ ] **You have the address card.** The installer shows it at the end. It is also in the file `C:\FaceMarQ\My FaceMarQ addresses.txt`. You need this line, with **your** numbers:

  ```
  On the devices          Server IP 192.0.2.10   Command port 8016   Heartbeat port 8016
  ```

  In Docker the same line stands in the file `FaceMarQ addresses.txt` in the folder of FaceMarQ.
- [ ] **The device can reach the server**, through the company network or a VPN. If there is a firewall or router between them, your network person has to let the device through on the command port (TCP) and the heartbeat port (UDP). Never open these ports to the internet.
- [ ] You know the **administrator number and passcode of the device**. The company that installed it has them.
- [ ] You can sign in to FaceMarQ as **Administrator** or **Device technician**.
- [ ] You have a **USB stick** (FAT32) and a **phone** for photos.

## Step 1: Tell FaceMarQ about the device

**Is the device in the list already?** After an import of the old records it usually is.

1. Open **Device Manager**, **Devices** and click the device. It says **Not connected yet**. That is right, because it has not called FaceMarQ so far.\
   Not there? Click **Retired** above the list. A device that was silent for more than 90 days stands there: open it, tab **Settings**, and click **Bring it back**.
2. Do people of another unit punch here too? On the tab **Settings**, choose their units under **People of other units who punch here**, and save.
3. On the tab **Overview** click **Show the settings**. You see the address of the server and the CPU ID. Go on with step 2.

**Is it not in the list?**

1. Open **Device Manager**, **Devices** and click **Install a device**.

   ![Which kind of device](images/guide/device-kind.png)

2. Choose **Classic face device (FA)** or **Newer face device (VF)**. Not sure? Choose one. FaceMarQ corrects it when the device calls.
3. Type the **CPU ID (serial number)**: 16 digits, on a sticker on the back or bottom of the device. Click **Continue**.
4. **Name**: where it hangs, for example `East Mill gate`. **Unit**: choose the mill. Everybody in this unit will be sent to the device. Do people of another unit punch here too? Choose their units under **People of other units who punch here**.

   ![Where the device hangs](images/guide/device-place.png)

5. Click **Install**.\
   You see: the address of the server and the CPU ID, and "Waiting for the first contact". Leave this page open. The ports are on your **address card**: take it along to the device.

   ![The settings of the device](images/guide/device-connect.png)

## Step 2: Save what is on the device

Now go to the device. It can hold punches the old server never got, so save them first.

1. Press **Menu** and sign in as administrator.
2. Take a photo of **every** settings page, above all of the page with the server address. These photos are your way back.
3. Put the USB stick in and open **USB Management**.
4. Open **Export Management** and export, one after the other: **Exp. Admin**, **Exp. All Users**, **Exp. Config. File** and the attendance records.

> **Never** choose *default settings*, *clear* or *initialise* on the device. That deletes the people and their faces.

## Step 3: Enter the new address on the device

1. Press **Menu**, then **System Settings**, **Communication**, **Network**.
2. Leave the device's **own** IP address as it is.
3. Open **Push to Server**. Some versions call it *Server* or *Real-time*.
4. Enter the values from your address card:

   | On the device | What you enter |
   | --- | --- |
   | Switch | **On** |
   | Server IP | The address of the FaceMarQ server, for example `192.0.2.10` |
   | Command port | `8016`, or the number on your address card |
   | Heartbeat port | `8016` too, or the number on your address card |

5. If there is a *communication password*, write it down, then empty the field. If you only see dots, ask the company that installed the device for it first. If it asks when to send punches, choose *real time*.
6. Set the date and time right.
7. Save. Restart the device if it asks for it.

The names differ a little between versions. If you do not find the page, look at your photos: it is the page where the old server address stands.

## Step 4: See it come online

1. Go back to the page in FaceMarQ. Usually within a minute "Waiting for the first contact" changes to **Connected**.

   ![The device has called in](images/guide/device-connected.png)

2. Click **Open device**.\
   You see: **Online**, how many faces it holds, and whether its clock is right.
3. The box **Clock** has to say **Right**. If it says **Not read yet**, wait a minute or two. If it is wrong, click **Set clock** and wait until it says **Right**, before anybody punches.
4. Let somebody punch. Within seconds you see it on the page of the device, tab **Punches**, with the right name and time.

**The device is connected.**

## Step 5: Copy the faces and check the people

Open the page of the device in FaceMarQ. **Keep this order:** first copy the faces, then decide who goes.

1. Click **More**, **Fetch faces of all**. FaceMarQ keeps a copy of the faces, so nobody has to queue up again if the device breaks. Wait until the tab **Jobs** shows that it is done.

   ![More things a device can do](images/guide/device-more.png)

2. Do you see a yellow box "… people should not be on this device"? They have left or are blocked. Click **See who** and read **all** names.
   - Somebody in the list still works here: open the person and click **More**, **Take back** or **Unblock**.
   - When only people who should go are left in the list, click **Remove** in the yellow box. It removes everybody in the list.
   - People of other units are not in this list. One person may be on as many devices as needed.
3. Click **More**, **Read punches again**. Under **Period** choose the first day, for example four weeks ago (at most 62 days at a time), and click **Read punches**. Missing punches come in, and none is counted twice. The tab **Jobs** shows how many were new.

> **Not sure about a name?** Leave the yellow box and ask first. FaceMarQ removes nobody from a new device until you answer.

## If it stays at "Waiting"

After five minutes, check in this order:

1. **The numbers.** Are they on the device exactly as on your address card? Look at every digit.
2. **The CPU ID.** Compare it with the one in the device's menu. If it was mistyped, correct it on the page with the settings (**Show the settings**) and click **Save**.
3. **The network.** On a PC beside the device open **PowerShell** from the Start menu and type this, with your address and command port:

   ```
   Test-NetConnection 192.0.2.10 -Port 8016
   ```

   `TcpTestSucceeded : True` means the way is free. `False` means a firewall or router blocks it, or the server is off. Ask your network person.
4. **Who is calling.** At the bottom of the page you see every call that reaches FaceMarQ, and why it was not let in. Right device, other CPU ID? Click **This is it**. Empty? The device does not reach this server: check its **Server IP**.
5. **A communication password.** If the device has one, write the old one down, then remove it on the device. If nobody knows it, ask the company that installed the device first: the old software may need it for the way back.

| You see | What to do |
| --- | --- |
| "This server does not listen for wall devices." | FaceMarQ is only being tried. Install it on the server first |
| "This device is already installed as …" | It came with the old records. Open it in the list under **Device Manager** |
| "This device was retired as …" | Open it in the list under **Retired**, tab **Settings**, and click **Bring it back** |
| "… is offline" | Check power, then the network cable, then the router. The punches are safe in the device and come later |

## The way back

Enter the **old** server address, the old ports and, if there was one, the old communication password on the device again. The address and ports are on your photos. The device then reports to the old software as before. The punches it sent to FaceMarQ in between stay there: add them by hand in the old software if you need them.

## The other devices

After a good week, do one unit per day, at a quiet hour. For each device, tick off:

- [ ] Photos of the settings, and the export on the USB stick
- [ ] New address entered, **Online** in FaceMarQ
- [ ] The box **Clock** says **Right**
- [ ] One punch seen on the tab **Punches**
- [ ] **Fetch faces of all**
- [ ] Yellow box about people answered, if there was one
- [ ] **Read punches again** for the last weeks
