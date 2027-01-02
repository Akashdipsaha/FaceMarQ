# FaceMarQ, step by step

This guide leads you from a folder on a USB stick to a running attendance system, and through every working day after that.
You need no experience with servers. Do one step, look whether you see what the guide says, then do the next.

- In the steps, words in **bold** are the words to look for on the screen.
- "Open **People**, **Directory**" means: click **People** in the menu on the left. A list of pages opens below it. Click **Directory** in this list.
- "You see" tells you that a step worked. If you see something else, look in [Part O](#part-o-when-something-does-not-work).
- The pictures show made-up companies. `attendance.example.com` and `192.0.2.10` are examples too: use your own name and address.
- You can print this guide and tick the boxes.

## The shortest way

Ten steps. Each one is explained in the part behind the link.

- [ ] **1.** Choose the computer and collect what you need. [Part A](#part-a-the-whole-way-on-one-page)
- [ ] **2.** Copy the FaceMarQ folder there and double-click **1 Check this computer**. [Part B](#part-b-copy-the-folder-and-check-the-computer)
- [ ] **3.** Double-click **2 Try FaceMarQ** and create your account. [Part C](#part-c-try-it-and-create-your-account)
- [ ] **4.** Get a fixed address for the server, then double-click **3 Install FaceMarQ**. Keep the addresses it shows. [Part F](#part-f-install-it-for-everybody)
- [ ] **5.** Bring the old records over ([Part E](#part-e-bring-the-old-records-over)), or enter units, shifts and holidays yourself ([Part D](#part-d-the-first-settings)).
- [ ] **6.** Turn on the nightly backup. [Part M](#part-m-backups-updates-and-moving)
- [ ] **7.** Open FaceMarQ on the other computers and phones, and give people their accounts. [Part G](#part-g-open-it-on-other-computers-and-phones), [Part H](#part-h-accounts-and-roles)
- [ ] **8.** Connect **one** wall device and watch it for a week. [Part J](#part-j-connect-the-wall-devices)
- [ ] **9.** Connect the others, one unit per day. Close one month with FaceMarQ. [Part L](#part-l-every-day-every-week-every-month)
- [ ] **10.** Switch the old software off. [Part N](#part-n-switch-the-old-software-off)

> **Please read this once.** The connection to wall devices was built from the messages these devices exchange and tested with a
> simulator (a program that behaves like a device), not yet with a real one. So begin with **one** device, keep the old software running,
> and go on only when that device has worked well for a week. The way back is one setting on the device.

## Part A: The whole way on one page

**Takes:** 15 minutes to read, perhaps some days to collect everything. **You need:** nothing yet.

### What goes where

| Where | What you install there |
| --- | --- |
| One computer that is always on (the "server") | FaceMarQ. This is the only installation |
| Face devices on the wall | Nothing. They get a new address to report to, that is all |
| Office computers | No program. They open FaceMarQ in the browser (Chrome or Edge). One small certificate file is added, see [Part G](#part-g-open-it-on-other-computers-and-phones) |
| Phones | The same |
| A tablet used as a kiosk | The same. It opens a page in the browser |

You do not need internet for FaceMarQ to run, and nothing is downloaded during the installation.

### Which computer

The computer has to fulfil all of this:

- [ ] It is **always on**, day and night, also on Sundays.
- [ ] It runs 64-bit Windows 10, Windows 11, or Windows Server 2019 or newer.
- [ ] It has at least 4 GB of memory and 20 GB of free disk space.
- [ ] It has a **fixed address** in the network. An address is a number like `192.0.2.10`. Devices call this number, so it may never change.
- [ ] The devices of **all** units can reach it, through the company network or a VPN (a protected connection between sites).

**May it be the server of the old system?** Yes. Both can run side by side. FaceMarQ uses the "port" 8016 for the devices
(a port is a numbered door of a computer). The old software has other ports, so the two do not get in each other's way.

### Collect this first

- [ ] The FaceMarQ folder.
- [ ] A Windows login for the server that may install programs (an administrator).
- [ ] Chrome or Edge on the server itself. Windows Server 2019 comes without one that works here: install it first and make it the default browser.
- [ ] A person who can answer questions about the network: the fixed address, the router, the VPN.
- [ ] From the old system: the address of its SQL Server (the database program that holds the old records), the database name, and a login for it.
- [ ] The administrator number and passcode of the wall devices. The company that installed them has it. **Ask early.**
- [ ] A USB stick, formatted FAT32, for the wall devices.
- [ ] A second disk or a USB disk for backups.
- [ ] A list of who is who: which units, who looks after attendance in each, who decides about leave.
- [ ] If there is no old system: your people in a list with employee number, name and unit.

## Part B: Copy the folder and check the computer

**Takes:** 10 minutes. **You need:** the FaceMarQ folder and the server.

1. Sit down at the server and sign in to Windows.
2. Copy the FaceMarQ folder to a place of its own, for example `D:\FaceMarQ`. Do not choose `C:\FaceMarQ`: the installation goes there later.\
   You see: a folder with the files **1 Check this computer**, **2 Try FaceMarQ**, **3 Install FaceMarQ** and **Stop trying FaceMarQ**,
   this guide as **Read me first**, the file **facemarq** and three folders. Leave those as they are.\
   If you see one file that ends in `.zip`, right-click it, choose **Extract All**, and work in the new folder.
3. Double-click **1 Check this computer**.\
   You see: a black or blue window with a list. It only looks and changes nothing.
4. Read the list. It looks like this:

   ```
   Is SERVER ready for FaceMarQ?
     OK    Microsoft Windows Server 2022 Standard
     OK    16 GB of memory
     OK    210 GB free on drive D
     OK    85 GB free on drive C
     OK    FaceMarQ folder complete
     OK    Port 8014 for this computer
     LOOK  Port 443 for browsers
           Often IIS or another website. The installer takes 5443 by itself, and the address then ends in :5443
     OK    Port 8016 for wall devices
     OK    Port 8016 for the heartbeat of wall devices
     OK    Address in the network: 192.0.2.10
     OK    Fixed address in the network
     OK    Time zone: India Standard Time

   1 to look at. The lines above say what to do.
   ```

5. For every line with **LOOK**, do what the grey text below it says. This table tells you which ones matter:

   | Line | Do you have to do something? |
   | --- | --- |
   | Windows version, memory, free disk | Yes. Choose another computer or make room. FaceMarQ is installed on drive C, whatever drive you tried it on |
   | FaceMarQ folder complete | Yes. Copy the folder again |
   | Port 8014 | Yes. Another program uses it. FaceMarQ cannot do without this port. Are you trying FaceMarQ right now? Then stop it first (end of Part C) and check again |
   | Port 443, 8016 | No. FaceMarQ takes other numbers by itself |
   | Address in the network | Compare it with the number your network person gave you. "Others" are further addresses of this computer, often of helper programs |
   | Fixed address in the network | Yes, before you install: [Part F](#part-f-install-it-for-everybody), F1. If your network person has made a "DHCP reservation", the line stays there, and all is well |
   | Time zone | Yes, if you are in India. In Windows: **Settings**, **Time & language**, **Date & time**, **Time zone** |

6. Press any key to close the window.

**Windows asks before it opens the file?** Windows warns about files that came from a download or an e-mail. If you got the folder from somebody
you trust: at "Windows protected your PC" click **More info**, then **Run anyway**. At "Open File - Security Warning" click **Run**.
If you do not know where the folder comes from, stop here and ask.

**The antivirus stops it?** Do not switch the antivirus off. Ask the person who looks after it to allow this one folder, and later `C:\FaceMarQ`.

## Part C: Try it and create your account

**Takes:** 2 minutes. **You need:** Part B. No administrator rights.

In this step FaceMarQ runs on this one computer only. Nobody else can open it, no wall device can reach it, and nothing is changed in Windows.

1. Double-click **2 Try FaceMarQ**.\
   You see: a black or blue window with "Starting FaceMarQ. The first time takes about a minute." and some dots. Then the browser opens by itself.\
   Go back to the window and press any key. It closes, and FaceMarQ goes on running.
2. You see the page **Welcome to FaceMarQ**.

   ![The first page: your name, user name and password](images/guide/first-account.png)

3. **Your name**: type your name.
4. **User name**: leave `admin`, or type another one.
5. **Password**: at least 10 characters. A short sentence that only you know works well.
6. **Password again**: type the same once more.
7. Write the user name and password down and keep them in a safe place. This account is the master administrator: it sees and manages every company and every unit.
8. Click **Create account**.\
   You see: the page **Overview**. All numbers are 0, because nobody is entered yet.

   ![The first look at an empty FaceMarQ](images/guide/first-page.png)

**Look around.** The menu is on the left. Click **People**. A list of pages opens below it, and the page on the right stays as it is. Click a page
in the list, for example **Directory**, to open it. **Time**, **Device Manager**, **Reports** and **Setup** work the same way.
Press **Ctrl** and **K** together to find any page or person by typing. On a phone the menu is at the bottom, under **All**.

**All companies, or just one.** The box at the top left shows whose people and figures you see. At first it says **All units**, or **All companies** when
you have several. Click it and choose a company or a mill: every list, figure, report and export then shows only that one and the units below it. To see
everything again, choose the first line. Three things to know:

- It only changes what you look at. You keep all your rights, and **Setup** and all forms still know every unit.
- Finding a person with **Ctrl** and **K** always searches everywhere.
- After the browser was closed it starts with everything again.

![North Mill chosen at the top: only its people are shown](images/guide/one-unit.png)

The box appears as soon as there are two units.

**The menu of your account** is behind the button with your initials, at the top right. There you can choose **Light**, **Dark** or
**Same as this device**, open this **Guide**, and **Sign out**.

![The account menu at the top right](images/guide/account-menu.png)

**Stop trying:** close the browser and double-click **Stop trying FaceMarQ**. You see: "Stopped. The data stays in the data folder."
Until then FaceMarQ goes on running. After a restart of the computer, double-click **2 Try FaceMarQ** again. Your entries are still there.

**What next?**

- Is this the computer FaceMarQ will stay on? Go straight to [Part F](#part-f-install-it-for-everybody) and install it. Your account, and everything you entered here, comes along.
- Is this just your own PC? Look around as long as you like. Then do Parts B and F on the real server.

## Part D: The first settings

**Takes:** 1 to 2 hours. **You need:** Part C or F, and your lists.

> **Do you bring records over from an old system? Then skip this part and go to [Part E](#part-e-bring-the-old-records-over).** Units, lists, shifts,
> holidays and people come from there. Starting with an empty FaceMarQ gives the cleanest result. Come back afterwards for steps D1, D6 and D8.

Keep the order. Each step uses what the step before it made.

### D1. Company name

1. Open **Setup**, **Settings**.\
   You see: the tabs **Company**, **Working time**, **Face recognition**, **Device Manager**, **Security**, **E-mail** and **SQL Server**.

   ![The settings page](images/guide/settings.png)

2. **Company name** is printed at the top of reports. Type your company, or the name of the group when you have several. When one company or mill is chosen
   at the top of the page, its own name is printed instead. Check the **Time zone**, too. For India the time zone is `Asia/Kolkata`.
3. **Line on the sign-in page** is what everybody reads who opens the address, also without an account. Empty means the company name, a dash (`-`) means nothing.
4. If you changed something, click **Save** at the bottom.

You may leave all other settings as they are. FaceMarQ starts with sensible ones.

### D2. Units

A unit is a place with people of its own: the company, a mill, an office. People and devices belong to a unit. Each unit can lie below another one,
like in a family tree. Make units only for the company and for every mill or office. Spinning, Weaving and so on are departments: they come in D3.

1. Open **Setup**, **Units**.
2. Click **Add unit**.\
   You see: a panel on the right.

   ![Adding a unit](images/guide/unit-add.png)

3. **Name**: first the whole company, for example `Green River Jute`.
4. **Code**: a short form, for example `GRJ`.
5. **Type**: choose **Company**.
6. Click **Save**.\
   You see: "Green River Jute saved" and the unit in the list.
7. Click **Add unit** again for the first mill. **Type**: **Branch**. **Belongs below**: choose the company. Click **Save**.
8. Do the same for every other mill and office.

   ![The company with two mills below it](images/guide/units.png)

Many units? Click **From Excel**, then **Template** at the bottom left. Fill in one line per unit. Under **Parent code** write the code of the unit
above it, and leave it empty for the company. Save the file, click **Choose a file**, look at the list, and click **Save**.

**Whom to call.** FaceMarQ can show whom to call when a device is silent. For this, open the tab **Contacts** on the same page, click **Add contact**,
type the name and the phone number, and save. Then click each unit in the list, choose the person under **Contact**, and click **Save**.

### D3. Departments and other lists

These lists sort people in filters and reports.

1. Open **Setup**, **Lists**.
2. On the tab **Departments** click **Add department**.
3. Type the **Name**, for example `Spinning`, and a short **Code**. Click **Save**.
4. Repeat it for every department.
5. Fill the tabs **Designations**, **Grades**, **Batches** and **Categories** the same way, but only those you use.

### D4. Shifts

1. Open **Time**, **Shifts**.
2. Click **Add a shift**.\
   You see: the panel **New shift**. If times stand there already, type over them.

   ![A new shift from 06:00 to 14:00 with ten minutes of grace](images/guide/shift-add.png)

3. **Code**: a letter such as `A`. **Name**: for example `Morning`.
4. **Starts** and **Ends**: the times. FaceMarQ counts to 24 hours everywhere: type `14:00` for two in the afternoon and `22:00` for ten in the evening.
   A night shift may end on the next day: 22:00 to 06:00 is fine.
5. **In time until**: until when somebody still counts as in time. For 10 minutes of grace after 06:00 choose 06:10.
6. **Early when leaving before**: who leaves before this time leaves early.
7. Click **Save shift**.\
   You see: the shift in the list, with its times.
8. Add the other shifts in the same way.

**Do people change shifts often?** Then let FaceMarQ find the shift by the first punch of the day (a punch is one "face shown at the device"):

1. Open the tab **Automatic shifts** and click **Add a group**.
2. Type a **Name**, for example `Three shifts`.\
   You see: windows for all your shifts, already filled in.

   ![An automatic group: the first punch decides the shift](images/guide/auto-group.png)

3. Under **What would a first punch at** enter some times and read the answer below. Change a window if an answer is wrong.
4. Click **Save group**.

### D5. Holidays

A calendar is a list of holidays. Each unit follows one calendar. Mills in different states can have different ones.

1. Open **Time**, **Holidays**.
2. Click **Add a calendar**. Type a **Name**, for example `All mills`. Click **Save calendar**.
3. Choose this year with the arrows at the top. In December do steps 3 to 7 for the next year too: every year needs its holidays.
4. Click **Fill the year**, then **Suggest Indian holidays**.

   ![Suggested holidays. Those without a tick move every year](images/guide/holidays-suggest.png)

5. Tick what you need. Where it says "Moves every year, check the date", correct the date first. This is a starting point and not an official list: compare it with the notice of your state.
6. Click **Add … holidays**.\
   If a window asks **Work out past days again?**, click **Only from now on** as long as nobody has been entered. It can come again in steps 7 and 8. Do the same there.
7. Your own days: click **Add a holiday**, type the **Name**, choose the **Date**, and click **Save holiday**. For several days in a row fill in the last day too.
8. Open the tab **Calendars and units**. Choose the calendar for each unit and click **Save … units**.\
   You see: "Calendars assigned".

   ![Every unit gets its calendar](images/guide/holidays-units.png)

### D6. Leave

1. Open **Setup**, **Leave setup**.\
   You see: the kinds of leave FaceMarQ starts with.

   ![Kinds of leave](images/guide/leave-setup.png)

2. Click a line to change its name or the days per year. Click **Kind of leave** to add another one.
3. Open the tab **Who decides** and click **Add a rule**. Choose for whom the rule counts (a unit, a department or one person) and who decides. Click **Save**.\
   Only people with an account can be chosen. You are the only one so far, so come back for this step after [Part H](#part-h-accounts-and-roles).\
   Without a rule, requests wait for everybody who may decide in that unit.
4. Open the tab **House rules**. Read the four questions, for example the month in which the leave year starts, and click **Save** if you changed something.

### D7. People

One person at a time: see [Part I](#part-i-people-and-their-faces). Many people at once, with Excel:

1. Open **People**, **Import from Excel**.

   ![Import from Excel](images/guide/excel-import.png)

2. Click **Empty template**. An Excel file is saved on your computer.
3. Fill in one line per person. The employee number, the name and the unit are needed. Three other columns are worth a look now:
   - **Joining date**: if it is empty, today is used. Fill it in for everybody who already works for you.
   - **Device number**: the number by which wall devices know the person. If your devices already know your people, enter **these** numbers, or punches go to the wrong person. If they do not, leave the column empty.
   - **Weekly offs**: if it is empty, Sunday is free.
4. Save the file, go back to the page and click **Choose a file**.\
   You see: how many people are new and how many lines need correcting. **Nothing is saved yet.**
5. If you see **Not in your lists yet**, look at this first. Tick every word that should be added to your lists, or click **Tick all**. Do not tick a word that is only misspelt.
6. Now look at **To correct**. Correct what is left there, and the misspelt words, in the Excel file and save it. Click **Another file** at the top right, then **Choose a file**.\
   The import button stays grey until nothing is left to correct, or until you tick **Leave out the … rows to correct**.
7. Choose the **Working rule of new people**: the shift they get if the file does not say it.
8. Click the blue import button at the bottom.\
   You see: a progress bar, then **Open the directory**.

### D8. E-mail (you can do this later)

FaceMarQ can send reports and warnings by e-mail. Your mail provider gives you the values.

1. Open **Setup**, **Settings**, tab **E-mail**.

   ![E-mail settings](images/guide/mail.png)

2. Fill in **Mail server**, **Port** (usually 587), **User name**, **Password** and **Sender address**.
3. **Send alerts to**: who gets a message when, for example, a device is offline. One address per line.
4. Click **Save**, then **Send a test**. Type your own address under **To** and click **Send**.\
   You see: a message that it was sent. Look into the mailbox, also in the spam folder.

## Part E: Bring the old records over

**Takes:** 15 minutes to prepare. The copying itself can take from minutes to some hours, depending on how many years there are.
**You need:** FaceMarQ installed ([Part F](#part-f-install-it-for-everybody)) and an administrator account in it. No old system? Skip this part.

**Is FaceMarQ connected to SmartFace?** No. FaceMarQ is a program of its own and runs without SmartFace. If you want, it reads the old records from
the SmartFace database once, and until the switch-over it can keep fetching what is new there. It never writes, changes or deletes anything in SmartFace.
After you press **Disconnect**, nothing joins the two.

### E1. Get a login that may only read

Ask whoever looks after the old server (or its SQL Server). You can send them these lines:

> Please give me for the SmartFace database: the address of the SQL Server, the port, the name of the database, and a new SQL login that may only read it (role `db_datareader`). The server has to accept SQL logins and connections over TCP/IP.

If you do it yourself, on the old server with the program SQL Server Management Studio:

1. Sign in, open **Security** on the left, right-click **Logins** and choose **New Login**.
2. **Login name**: `facemarq_reader`. Choose **SQL Server authentication** and type a password. Untick **User must change password at next login**.
3. On the left of this window click **User Mapping**. Tick the database of the old system. Its name is the one in your notes from Part A.
4. In the list below tick **db_datareader**. Click **OK**.

### E2. Connect

1. In FaceMarQ open **Setup**, **Import old records**.
2. Fill in the four fields:

   | Field | What goes in | Example |
   | --- | --- | --- |
   | **Server** | The address of the old server. If its port is not 1433, add a comma and the port | `192.0.2.20` or `192.0.2.20,50123` |
   | **Database** | The name of the database, from your notes | `OLDRECORDS` |
   | **User** | The login from E1 | `facemarq_reader` |
   | **Password** | Its password. It is stored encrypted and never shown again | |

   Were you given a name with a backslash, such as `192.0.2.20\SQLEXPRESS`? That is an "instance", a SQL Server with a name of its own. You can type it
   like this. If it does not connect, ask for its port and write address, comma, port instead. That always works.

3. Leave **Check the certificate of the server** without a tick.

   ![The four fields for the old database](images/guide/import-connect.png)

4. Click **Test connection**.\
   You see: "Connected" with the number of people, units, devices and punches that were found. Compare the number of people with the old system.\
   This can take 20 seconds. If something is wrong, a red message stands below the field it belongs to. [Part O](#part-o-when-something-does-not-work) explains each one.

### E3. Choose what to bring

Below **Connected** you now see the panel **What to bring**. The switches are set well already. This is what they mean:

| Choice | Recommendation | Why |
| --- | --- | --- |
| **Faces** | On | Faces stored in the old system can be copied to wall devices of the same kind |
| **Punches** | On | The history |
| **Correct wrong clocks** | On | Punches with a time that is clearly wrong are put right, and the result page lists them |
| **Days of closed months** | On | Past months keep the figures that were paid |
| **Accounts** | On, as it is | Only names and units come, never passwords. Accounts stay switched off until you give each a password |
| **Punch photos** | Off | Slow and rarely needed. It brings the last 30 days only |
| **Punches and days** | **Everything** | |
| **Last month to close** | The last month that was **paid** | Up to this month the old figures stay as they are. Everything after it is worked out new by FaceMarQ |

### E4. Import

1. Read **What will happen** once.
2. Click **Start the import**.\
   If you see "Import into a FaceMarQ that has … people?": people with the same employee number are joined, and the old system wins. Click **Import anyway** only if you want this.
3. You see: the panel **Importing** with a list of steps that get a tick one after the other. You can close the page. It goes on.
4. When it is finished you see **Last import**.

### E5. Read the result

1. Look at the numbers: **New records**, **Updated**, **Left out**, **To decide**.
2. Open the tab **To look at**. Each line is something FaceMarQ could not decide alone, and says what to do. The usual ones:

   | Line | What to do |
   | --- | --- |
   | People without a unit | They were **not** brought over. One of them is usually the administrator of the old system itself: ignore it. Give the others a unit in the old system and import again, or add them by hand ([Part I](#part-i-people-and-their-faces)) |
   | Employee numbers used twice | Find out who really has the number and correct the other one |
   | Device numbers used twice | The second person came without a number for devices. Open the person, tab **Details**, enter a free **Device number**, and send the person to the devices again |
   | Devices without contact | Devices that were silent for a long time come as retired. Leave them, unless one is really in use |
   | People without attendance rules | Give them a shift: open the person, tab **Working rules** |
   | Accounts that wait for a password | See [Part H](#part-h-accounts-and-roles) |

3. Open the tab **Counts**. Compare the numbers of people, devices and punches with the old system.
4. Open the tab **Comparison**. It shows days for which FaceMarQ gets another result than the old system, with the reason. Check some of them by hand.
5. Open the tab **Closed months**. It compares every paid month with the old system. A number in brackets is the difference; no brackets means the same.\
   You do not see one of these two tabs? Then **Punches** or **Days of closed months** was switched off in E3.
6. Take one month that was paid. Open **Reports**, **Reports**, **Monthly register**, choose the month, and compare five people with the old report.

You may import again at any time with **Import again**. Nothing will be there twice.

### E6. Follow until the switch-over

As long as devices still talk to the old system, FaceMarQ can fetch the new punches from there.

1. On the same page switch on **Follow the old system**. **How often**: leave it as it is.\
   You see: **Following** and the time of the last fetch.
2. Let both systems run and compare them for some days.

Do this only after the installation in [Part F](#part-f-install-it-for-everybody), so that FaceMarQ runs day and night.

### E7. The SQL Server has moved, or its password changed

1. Open **Setup**, **Settings**, tab **SQL Server**. The same box also stands at the top of **Import old records**.

   ![The connection to the old database under Settings](images/guide/sql-server.png)

2. Click **Change**.
3. Correct what is different: **Server**, **Database**, **User** or **Password**. Is only the database different? Then leave the password empty, and the stored one is kept.
4. Click **Test and save**.\
   You see: "Connected" and the number of people. FaceMarQ goes on from where it was. If something is wrong, the old connection stays, and a red message says what to correct.

Use this for the same old system only. FaceMarQ reads this server and never changes anything on it. All else, such as people, shifts and punches, you change in FaceMarQ itself.

### E8. Disconnect

When all devices talk to FaceMarQ and the old software is switched off ([Part N](#part-n-switch-the-old-software-off)):

1. Switch **Follow the old system** off. A window asks "Stop following the old system?". Click **Stop following**.
2. Click **Disconnect**, then **Delete the login**.\
   You see: the empty fields from E2. Everything you imported stays.

## Part F: Install it for everybody

**Takes:** 15 minutes. **You need:** Part B, a Windows login with administrator rights, and the fixed address (F1).

### F1. The fixed address first

The certificate and the addresses you will hand out are made during the installation, from the address the server has at that moment. If the address
changes later, all devices and bookmarks point to nowhere. So settle it now.

1. Did the check in Part B say **LOOK** at "Fixed address in the network"? Ask your network person for "a fixed address, or a DHCP reservation, for this computer". Without LOOK, go on with F2.
2. When it is done, restart the computer.
3. Double-click **1 Check this computer** once more.\
   You see: behind "Address in the network" exactly the number your network person gave you.\
   With a DHCP reservation the line "Fixed address" still says LOOK. That is fine, because your network person has taken care of it.

### F2. Decide about the address people type

Without any choice, people open FaceMarQ by the number of the server, for example `https://192.0.2.10`. That works well. Use F3 for it.

If your network person has set up a name such as `attendance.example.com`, tell the installer now. The certificate (the proof for the browser that this
is really your server) is made during the installation and holds these names. Use F4 instead of F3.

### F3. Install

1. Open the **same folder** in which you tried FaceMarQ. Then your entries come along.
2. Double-click **3 Install FaceMarQ**.
3. Windows asks whether this app may make changes to your device. Click **Yes**.\
   If Windows asks for a password, an administrator has to type it.\
   If you see "FaceMarQ was not installed, because Windows did not get your permission.", start again and click **Yes**.
4. A new window opens. Wait. It takes a few minutes. Do not close the window.\
   If you see a yellow line such as "Port 8016 is used by another program, so FaceMarQ takes 8116.", that is fine.
5. You see: "FaceMarQ is installed and starts with the computer." and your addresses:

   ```
   On this computer        http://localhost:8014
   On all other computers  https://192.0.2.10
   On the devices          Server IP 192.0.2.10   Command port 8016   Heartbeat port 8016
   On a tablet             https://192.0.2.10/kiosk

   Certificate for other computers and tablets
     C:\FaceMarQ\FaceMarQ certificate.cer
   Keep a copy of this file in a safe place. Faces and identity numbers cannot be read without it
     C:\FaceMarQ\data\facemarq.key
   ```

   Compare the number behind **Server IP** with the one from F1. They have to be the same.
6. Print these lines. They are also in the file `C:\FaceMarQ\My FaceMarQ addresses.txt`. The guide calls them the **address card**. Your numbers count, not the ones shown here. Then press **Enter** to close the window.
7. The browser opens `http://localhost:8014`. Sign in with the account from Part C. If you did not try FaceMarQ before, create the account now as in Part C.

FaceMarQ now starts with the computer. Nobody has to be signed in to Windows.

**It stopped half-way,** for example because of a power cut or a red message? Remove the cause and double-click **3 Install FaceMarQ** again. It goes on from there.

### F4. Install with a name of your own

1. Right-click the Windows **Start** button and choose **Terminal (Admin)** or **Windows PowerShell (Admin)**. Click **Yes**.
2. Type this and press Enter. Put the place of your folder after `cd`:

   ```
   cd D:\FaceMarQ
   ```

3. Type this and press Enter. It allows scripts in this window only:

   ```
   Set-ExecutionPolicy -Scope Process Bypass
   ```

   If it asks, type `Y` and press Enter.
4. Type this with your own name and address, and press Enter:

   ```
   .\facemarq.ps1 install -Name attendance.example.com, 192.0.2.10
   ```

   Give all names and addresses people may type, the most used one first. FaceMarQ remembers them, also for updates.

5. Go on with step 4 of F3.

### F5. Keep the key

1. Open `C:\FaceMarQ\data` in the Windows Explorer. If Windows says you have no permission, click **Continue**.
2. Copy the file `facemarq.key` to a USB stick and put the stick into a safe or a locked drawer.

Without this file, stored faces, photos and identity numbers cannot be read any more. Never send it by e-mail.

### F6. Firewall and router

The firewall decides who may knock on which port. The installer opens the right ports in the firewall **of this computer**. If there is another firewall
or router between the server and the units, give your network person this table, with the numbers from your address card:

| Port | Who has to reach it | For |
| --- | --- | --- |
| 443 TCP (or 5443) | Office computers, phones and tablets in the company network | The web pages |
| 8016 TCP (or 8116) | The wall devices only | Punches and orders to devices |
| 8016 UDP (or 8116) | The wall devices only | The sign that a device is alive |

**Do not open these ports to the internet.** Devices have no strong protection of their own. Units at other places are connected through a VPN.

### F7. Check it

- [ ] Restart the server. Wait three minutes. Open `http://localhost:8014`. You see the sign-in page.
- [ ] Turn on the nightly backup **today**: [Part M](#part-m-backups-updates-and-moving), M1.
- [ ] Switch off sleep for this computer. In Windows: **Settings**, **System**, **Power**, and choose **Never** for sleep.

FaceMarQ now lives in `C:\FaceMarQ`. Keep the folder from Part B: it is your way back if a later update does not work ([Part M](#part-m-backups-updates-and-moving), M3).
Only delete the folder `data` **inside it** as soon as the first backup exists. It is a copy of what you entered while trying.

## Part G: Open it on other computers and phones

**Takes:** 5 minutes per computer or phone. **You need:** Part F, the address card, and the file `FaceMarQ certificate.cer` on a USB stick or in an e-mail to yourself.

Your server made its own certificate, and other computers, phones and tablets do not know it yet. Until they do, the browser shows a warning such as "Your connection is
not private". Install the certificate once on each of them, and the warning is gone. Cameras on tablets need this too.

> Install only the certificate file you took from **your own** server (`C:\FaceMarQ\FaceMarQ certificate.cer`), never one that somebody sends you.
> Never copy other files from there.

### G1. A Windows computer

1. Copy `FaceMarQ certificate.cer` to the computer and double-click it. If Windows asks, click **Open**.
2. Click **Install Certificate**.
3. Choose **Local Machine** and click **Next**. Click **Yes** when Windows asks.\
   If Windows asks for a password, an administrator has to type it. No administrator there? Choose **Current User** instead. It then counts for this Windows login only, and at the end Windows shows a security warning. Click **Yes**.
4. Choose **Place all certificates in the following store** and click **Browse**.
5. Choose **Trusted Root Certification Authorities**. Click **OK**, **Next** and **Finish**.\
   You see: "The import was successful."
6. Close all windows of the browser and open it again.
7. Type the address from the address card, line "On all other computers". Type `https://` too.\
   You see: the sign-in page of FaceMarQ without a warning.
8. Press **Ctrl** and **D** to save it as a bookmark.

Many computers? Your network person can hand the certificate to all of them at once with a Windows group policy.

### G2. An Android phone or tablet

The names differ a little from maker to maker. Use the search in the phone's settings if you do not find them.

1. Bring the certificate file onto the phone, for example with a USB cable or an e-mail.
2. Open **Settings** and search for `CA certificate`. It is often under **Security**, **Encryption & credentials**, **Install a certificate**.
3. Choose **CA certificate**. Android warns you. Choose **Install anyway**.
4. Choose the file `FaceMarQ certificate.cer`.\
   You see: a short message that the certificate is installed.
5. Open **Chrome** and type the address from the address card.\
   You see: the sign-in page.
6. In Chrome open the menu with the three dots and choose **Add to Home screen**.\
   You see: FaceMarQ among your apps.

### G3. An iPhone or iPad

1. Send the certificate file to yourself by e-mail and tap it in the Mail app.\
   You see: "Profile Downloaded".
2. Open **Settings**. Tap **Profile Downloaded** at the top, then **Install**, and enter the code of the phone.
3. Go to **Settings**, **General**, **About**, **Certificate Trust Settings**. Switch on the entry of FaceMarQ and confirm.\
   This second switch is often forgotten. Without it the warning stays.
4. Open **Safari** and type the address from the address card.
5. Tap the share button (a square with an arrow) and choose **Add to Home Screen**.

A phone reaches FaceMarQ only in the company Wi-Fi or through the company VPN. That is on purpose.

## Part H: Accounts and roles

**Takes:** 3 minutes per person. **You need:** to be signed in as administrator.

A **role** says what somebody may do. The **units** of an account say where. Give everybody their own account, and only what they need.

| Role | For | Sees and does |
| --- | --- | --- |
| **Administrator** | Two or three people you trust | Everything, in every company and unit. Only administrators can add other administrators |
| **HR manager** | The head office | People, time, requests, closing months, reports and payroll, import from Excel. No users, no settings, no import of old records, and no installing of devices or tablets |
| **Unit HR** | HR in one mill | The people, faces, corrections, requests, reports and payroll export of their own unit. Cannot close months, set up regular reports, or install devices and tablets |
| **Supervisor** | Shift in charge | The attendance and the roster of their unit. Decides on requests only if you name them under **Setup**, **Leave setup**, **Who decides** |
| **Device technician** | Whoever looks after the devices | Installs devices and tablets, sends people to them, stores faces. Sees the names of people, but not the pages under **Today** and **Time** |
| **Auditor** | Auditors | Reads, changes nothing |
| **Employee** | Everybody | Only their own attendance, leave and requests |

You find the exact list under **Setup**, **Roles**. There you can also make roles of your own.

![Roles and what they may do](images/guide/roles.png)

### H1. An account for one person

1. Open **Setup**, **Users**. Click **Add user**.

   ![An account for the HR person of one mill](images/guide/user-add.png)

2. **Person**: choose the person if they also punch. Then they see their own attendance too. Otherwise leave it empty.
3. **Name** and **User name**: for example `East HR` and `easthr`.
4. **Role**: for example **Unit HR**.
5. **Units**: click **Add a unit** and choose the mill. Leave the tick at **and everything below**. Without a unit the account sees nothing.
6. Click **Add user**.\
   You see: the password. **It is shown only this once.** Click **Copy**, or write it down, and give it to the person. Then click **Done**.

At the first sign-in FaceMarQ asks the person to choose a password of their own and then to click **Save password**.

Who decides about leave? Now that the accounts exist, do [Part D](#part-d-the-first-settings), D6, step 3.

**Another administrator.** There can be as many as you like, and two are better than one: if one is away or forgets the password, the other can help.
Do the same steps, but choose the role **Administrator**. No unit is needed. FaceMarQ asks once more, because administrators can do everything, also
change and remove each other. To make somebody with an account an administrator, click the user, change the **Role** and click **Save**. They are signed
out everywhere and get a new password, which you see once. That way nobody who knew the old password becomes an administrator with it.
Reports they had sent by e-mail are switched off: look under **Reports**, **Sent regularly** who receives them, and switch them on again.

![FaceMarQ asks once more before it makes an administrator](images/guide/admin-ask.png)

- Only administrators can do this. Everybody else, also somebody with the right **Manage users and roles**, does not get the role offered and cannot open the accounts of administrators.
- One administrator always stays: the last one can be neither disabled, nor given another role, nor given a date under **Valid until**.
- Nobody can change their own role. Another administrator does that.

### H2. Accounts for all employees

With an account, people see their own days on their phone and ask for leave there. This is not needed for punching.

1. On the page **Users** click **For many people**.

   ![Accounts for a whole unit at once](images/guide/users-many.png)

2. Choose the **Units**. **Role**: **Employee**. **User name from**: **Employee number**.
3. Click **Make … accounts**.\
   You see: a list with all passwords. They are shown only now.
4. Click **Print slips** and hand them out, or **Save as file**. Delete the file when everybody has their password.

### H3. Later

| What happened | What you do under **Setup**, **Users** |
| --- | --- |
| Somebody forgot the password | Click the user, **New password**, and hand it over |
| Somebody typed it wrong five times | Click the user, **Unlock**. Or they wait 15 minutes |
| Somebody leaves | If the account belongs to a person, **Mark as left** (I6) switches it off by itself after the last day. Otherwise click the user, switch on **Disabled**, and click **Save** |
| The administrator forgot the password | [Part M](#part-m-backups-updates-and-moving), M5 |

## Part I: People and their faces

**Takes:** 3 minutes per person. **You need:** units and shifts ([Part D](#part-d-the-first-settings)) or the import ([Part E](#part-e-bring-the-old-records-over)).

### I1. Add a person

1. Open **People**, **Directory**. Click **Add a person**.
2. Type the **Name**. Fill in the other fields if you know them. Click **Continue**.
3. Choose the **Unit**.\
   You see: **Device number** is filled in by itself. By this number the devices know the person. Leave it.

   ![Where the person works](images/guide/person-where.png)

4. **Employee number**: FaceMarQ suggests the next one. If the person has a number in your company, type that instead. Check the **Joining date**. Choose the department if you use departments. Click **Continue**.
5. Under **Shift** choose **Fixed** (always the same), **Automatic** (the first punch decides) or **Flexible** (only the hours count), and then the shift or the group.
6. **Weekly offs**: Sunday is chosen already. In the row **Every week** click other free days to add them, or click Sunday to take it away. The rows below are for days that are free only in certain weeks of the month. The small calendar shows the result.

   ![When the person works](images/guide/person-when.png)

7. Leave the tick at **Send to the device of the unit**, if you see it.\
   If you see "This unit has no device yet", that is fine. The person is sent when the device is there.
8. Click **Add** with the name of the person.\
   You see: "… is added", and what you can do next.

   ![Done, and what to do next](images/guide/person-done.png)

### I2. Which face goes where

There are three kinds of devices, and each learns a face in its own way:

| Device | How it learns a face |
| --- | --- |
| Tablet, phone or PC (kiosk) | You store the face in FaceMarQ: I3 |
| Wall device, newer kind (VF) | From a clear photo of the person: open the profile, **More**, **Add a photo**. FaceMarQ sends it |
| Wall device, classic kind (FA) | The person stands in front of **one** device once: I4. FaceMarQ copies the face to the others of this kind |

You see the kind on the page of each device, in the line **Kind**.

### I3. Store a face for tablets

1. Open the person and click the tab **Face**. Click **Store a face**. Or open **People**, **Faces** and click **Store face** beside the name.
2. The person reads the text, or you read it out. It can be shown in English, Hindi and Bengali.

   ![First the permission](images/guide/face-consent.png)

3. The person says yes: click **I agree**. The person says no: click **Not now**, and agree on another way to punch, for example with a number and a PIN on the tablet. Never click **I agree** for somebody who did not say so.
4. Take off cap, mask and dark glasses. If the browser asks for the camera, click **Allow**. Follow the words on the screen: **Straight**, **Left**, **Right**.\
   If you see "The browser may not use the camera", click the sign left of the address, allow the camera, and click **Try again**.\
   No camera? Click **Photos**, choose one to three clear photos, and click **Go on with these pictures**.

   ![Using photos when there is no camera](images/guide/face-photos.png)

5. You see: "Good pictures, and nobody else has this face." Click **Save face**.\
   You see: "… can now punch by face". It works at all tablets of the unit after a moment.

### I4. Take a face at a classic wall device

1. Open **Device Manager**, **Devices** and click that device. Open the tab **People**.
2. Find the person. If the list says **Missing**, the person is not on the device yet. Wait a minute, or choose **Send again** in the menu of step 3.
3. Click the three dots at the end of the line, then **Take face at the device**.\
   You see: "Ask the person to stand in front of the device. It takes the face as soon as it calls in."

   ![The menu of a person on a device](images/guide/device-person.png)

4. The person stands in front of the device and follows its screen.\
   You see: in the list the mark **Without face** disappears. If the device does nothing, look at the tab **Jobs**: it shows what the device answered.

### I5. Send people to more devices

Everybody is sent to the devices of their own unit by themselves. You need this page only for exceptions.

1. Open **Device Manager**, **Send people**.

   ![Sending people to devices](images/guide/send-people.png)

2. Under **1. Choose devices** choose where they should be able to punch.
3. Under **2. Choose people** tick the people. **Not on every device** shows who is missing somewhere.
4. Click the send button at the bottom. You can follow it under **Device Manager**, **Jobs**.

### I6. When somebody moves or leaves

- **To another unit:** open the person, **Transfer**, choose the **New unit** and the **First day there**, and click **Transfer** at the bottom. The person is sent to the devices of the new unit and stays on the old ones.
- **Works in several units:** nothing has to be changed. Send the person to every device where they punch (I5). All punches count for the one person, whichever device they come from. To take somebody off one device, open the person, tab **Devices**, **Take off**.
- **Leaves:** open the person, **More**, **Mark as left**. Choose the **Last day** and the **Reason**, and click **Mark as left**. After the last day the person is removed from the devices. All attendance stays.
- **May not enter for some time:** open the person, **More**, **Block**. Choose from when until when, type a **Reason**, and click **Block**.

## Part J: Connect the wall devices

**Takes:** 20 minutes for the first device, 10 for each other. **You need:** [Part F](#part-f-install-it-for-everybody), the address card, a FaceMarQ account with the role **Administrator** or **Device technician**, the administrator number and passcode of the device, a USB stick (FAT32), a phone for photos.

> A device reports to **one** server only. From the moment you change its address, its punches arrive in FaceMarQ and no longer in the old software.
> If your payroll still comes from the old software, begin with a device that few people use, and not in the last days of a pay month.

Choose **one** device. The steps for all others are the same, a week later.

### J1. Tell FaceMarQ about it

Did you import the old records? Then the device is in the list already. Open **Device Manager**, **Devices**, click it, click **Show the settings**, and go on with J2.
It says **Not connected yet**, although it still works with the old system. That is right: it has not called FaceMarQ so far.
Not in the list? Click **Retired** above it: a device that was silent for more than 90 days stands there. Open it, tab **Settings**, and click **Bring it back**.
Do people of another unit punch there too? Choose their units on the tab **Settings** under **People of other units who punch here** before you go on.

1. Open **Device Manager**, **Devices** and click **Install a device**.

   ![Which kind of device](images/guide/device-kind.png)

2. Choose **Classic face device (FA)** or **Newer face device (VF)**. Not sure? Choose one. FaceMarQ corrects it when the device calls.
3. **CPU ID (serial number)**: 16 digits, on a sticker on the back or bottom of the device. Count them, then click **Continue**. If the number is shorter or longer, FaceMarQ asks once more.
4. **Name**: where it hangs, for example `East Mill gate`. **Unit**: choose the mill. Everybody in this unit will be sent to it. If people of another unit punch here too, choose their units under **People of other units who punch here**. **Contact**: whom to call when it is offline. The names come from **Setup**, **Units**, tab **Contacts** (D2).

   ![Where the device hangs](images/guide/device-place.png)

5. Click **Install**.\
   You see: the page **Connect East Mill gate** with the address of the server and the CPU ID, and "Waiting for the first contact". Leave this page open. The ports are on your **address card**: take it along to the device.

   ![The settings of the device](images/guide/device-connect.png)

### J2. Save what is on the device

A device can hold punches the old server never got. Save them before you change anything. Now go to the device.

1. Press **Menu** and sign in as administrator.
2. Take a photo of **every** settings page, above all of the page with the server address. These photos are your way back.
3. Open **USB Management** and put the USB stick in.
4. Open **Export Management** and export, one after the other: **Exp. Admin**, **Exp. All Users**, **Exp. Config. File** and the attendance records.

> **Never** choose *default settings*, *clear* or *initialise* on the device. That deletes the people and their faces.

### J3. Enter the new address

1. Press **Menu**, then **System Settings**, **Communication**, **Network**.
2. Leave the device's **own** IP address as it is.
3. Open **Push to Server**. In some versions it is called *Server* or *Real-time*.
4. Enter the values from your address card:

   | On the device | What you enter |
   | --- | --- |
   | Switch | **On** |
   | Server IP | The address of the FaceMarQ server, for example `192.0.2.10` |
   | Command port | `8016`, or `8116` if your address card says so |
   | Heartbeat port | `8016` too, or `8116` if your address card says so |

5. If there is a *communication password*, write it down for the way back, then empty the field. If you only see dots, ask the company that installed the device for it first. If it asks when to send punches, choose *real time*. Set its date and time right.
6. Save. Restart the device if it asks for it.

The page in FaceMarQ shows the **Server IP** and the **CPU ID**; the ports are on your address card. The names on devices differ a little between versions. If you do not find a page, look at your photos: it is the page where the old server address stands.

### J4. See it come online

1. Go back to the page in FaceMarQ. Usually within a minute "Waiting for the first contact" changes to **Connected**. After five minutes go through the list below.

   ![The device has called in](images/guide/device-connected.png)

2. Click **Open device**.\
   You see: **Online**, how many faces it holds, and whether its clock is right.
3. The box **Clock** has to say **Right**. If it says **Not read yet**, wait a minute or two. If it is wrong, click **Set clock** before anybody punches. A clock that is a few minutes wrong makes people late. If it is more than 10 minutes wrong, the punches are kept aside.
4. If you see a yellow box "… people should not be on this device", the device still knows people who have left or are blocked. Nobody is removed until you answer. Do it in this order:
   - First click **More**, **Fetch faces of all**, and wait until the tab **Jobs** shows that it is done. Then FaceMarQ has a copy of the faces.
   - Click **See who** and read **all** names. Does somebody in the list still work here? Open the person and click **More**, **Take back** or **Unblock**. They then leave the list.
   - When only people who should go are left in the list, click **Remove**. It removes everybody in the list.

   Not sure? Leave the box. FaceMarQ waits as long as you need, and these people can go on punching there. Once nobody is left on the device who should not be there,
   FaceMarQ takes people off by itself when they leave or are blocked.
   People of other units are never in this box: one person may be on as many devices as needed. It asks again when more than 20 would go at once, or when it finds somebody on the device it did not know about.

**It stays at "Waiting"?** Check in this order:

1. Are the numbers on the device exactly as on your address card? Look at every digit.
2. Compare the **CPU ID** with the one in the device's menu. If it was mistyped, correct it on the page with the settings (**Show the settings**) and click **Save**.
3. On a PC beside the device, open **PowerShell** from the Start menu and type this, with your address and port:

   ```
   Test-NetConnection 192.0.2.10 -Port 8016
   ```

   `TcpTestSucceeded : True` means the way is free. `False` means a firewall or router blocks it: give the table in F6 to your network person.
4. Look at **Who is calling** at the bottom of the page. Every call that reaches FaceMarQ is there, with the reason if it was not let in. Is it the right device with another CPU ID? Click **This is it**. Is the list empty? Then the device does not reach this server: check its **Server IP** again.
5. Does the device have a *communication password*? Write it down, then remove it on the device.

### J5. Test it for a week

- [ ] Somebody punches. Within seconds you see the punch on the page of the device, tab **Punches**, with the right name and time. HR sees it under **Today**, **Live punches** too.
- [ ] On the page of the device click **More**, **Read punches again** and choose the last weeks (at most 62 days at a time). Missing punches come in, and none is counted twice.

  ![More things a device can do](images/guide/device-more.png)

- [ ] Click **More**, **Fetch faces of all**. FaceMarQ then keeps a copy of the faces on the device. If the device breaks one day, the new one gets them from FaceMarQ, and nobody has to queue up again.
- [ ] Add a new person ([Part I](#part-i-people-and-their-faces)). After a few minutes and with their face stored, they can punch.
- [ ] Pull the network cable of the device, let somebody punch, plug it in again. The punch arrives.
- [ ] On the last day compare the register with the gate's own list or your own notes.

### J6. The way back

Enter the **old** server address, the old ports and, if there was one, the old communication password on the device again. They are on your photos. The device then reports to the old software as before.
The punches it sent to FaceMarQ in between stay in FaceMarQ. Compare them with the old software and add there by hand what is missing.

### J7. The other devices

One unit per day, at a quiet hour, not in the last days of a pay month. For each device do J1 to J4. Tick them off:

- [ ] Photos of the settings, and the export on the USB stick
- [ ] New address entered, **Online** in FaceMarQ
- [ ] The box **Clock** says **Right**
- [ ] One punch seen on the tab **Punches** of the device
- [ ] **Read punches again** for the last weeks
- [ ] **More**, **Fetch faces of all**

![All devices at a glance](images/guide/devices.png)

| State | Meaning |
| --- | --- |
| **Online** | All is well |
| **Quiet** | No sign for a short time. Wait a little |
| **Offline** | No contact for more than 15 minutes. Check power and network. The device keeps its punches and sends them later |
| **Not connected yet** | It never called FaceMarQ itself. An imported device that still works with the old system says this too |
| **Retired** | Taken out of use |

**A device breaks?** The new device takes over the name, the unit and the people. Faces come along if they were fetched before (see the list above).

1. Open the broken device in the list, tab **Settings**, and click **Replace**.
2. Type the **Serial number** of the new device, choose the kind, and click **Replace device**.
3. At the new device do J3, then J4.

## Part K: A tablet as a kiosk

**Takes:** 10 minutes. **You need:** a FaceMarQ account with the role **Administrator** or **Device technician**, a tablet, phone or PC with a front camera, connected to the company network, with the certificate from [Part G](#part-g-open-it-on-other-computers-and-phones), and people with stored faces ([Part I](#part-i-people-and-their-faces), I3).

1. On your computer open **Device Manager**, **Kiosks**. Click **Add a kiosk**.

   ![A new kiosk](images/guide/kiosk-add.png)

2. **Name**: for example `Office door`. **Unit**: choose it. **What a punch means**: leave **In and out**.
3. Click **Add and show the code**.\
   You see: an address and a code with 8 digits. The code works once and for 15 minutes. If it runs out, click **Make a new code**.

   ![The address and the code](images/guide/kiosk-code.png)

4. On the tablet open Chrome and type the address, for example `https://192.0.2.10/kiosk`.\
   You see: **Make this device a kiosk**.

   ![On the tablet](images/guide/kiosk-pair.png)

5. Type the code and click **Pair this device**.
6. Chrome asks for the camera. Choose **Allow**.\
   You see: the picture of the camera, the time, and the words "Come closer to punch".
7. In Chrome open the menu with the three dots, choose **Add to Home screen**, and start FaceMarQ from there. It then fills the whole screen.
8. On Android switch on **Screen pinning** (search for it in the settings), so nobody can leave the page.
9. Mount the tablet at 1.4 to 1.5 m. The light should fall on the face and not come from behind it. Keep it out of direct sun, and always on the charger.
10. Punch yourself.\
    You see: your name and the time on the tablet, and the punch on its page under **Device Manager**, **Devices**, tab **Punches**.

**Good to know**

- Without network the tablet goes on working and sends the punches later.
- **Service page:** press the company name at the top left of the tablet for two seconds. Type the service code and tap **Open**. An administrator or technician finds the code under **Device Manager**, **Kiosks**, as soon as the tablet is paired. On the service page you can choose the camera, language and sound, or unpair the device.
- **Type your number** helps when a face is not known. A PIN is not needed, but safer: an administrator or HR opens the profile, **More**, **Set a kiosk PIN**. A punch by number counts only after HR has approved it: L4.
- Recognition with helmets, dust or poor light has not been measured yet. Try it at a quiet door first.

## Part L: Every day, every week, every month

**Takes:** five minutes a day. **You need:** your account.

### L1. HR, every morning

1. Open **Today**, **Overview**.\
   You see: who is here, who is missing, who is on leave.

   ![The morning at a glance](images/guide/today.png)

2. Look at **To do** on the right. Everything that waits for you is there. Click each line.
3. Look at the box **Devices**. If a device is offline, call the person whose name is there. No name? Enter one: [Part D](#part-d-the-first-settings), D2, "Whom to call".
4. Click the bell at the top right and read the alerts.

### L2. HR, decide requests

1. Open **Time**, **Requests**.\
   You see: the tab **Waiting for me**. If it is empty although **To do** counts requests, look under **All waiting**. The list shows who has to decide.

   ![Requests that wait](images/guide/requests.png)

2. Click a line to see the reason, the day and how much leave is left.

   ![One request](images/guide/request.png)

3. Settled? Click **Approve**.\
   You see: the request is gone from the list. The register counts it at once.
4. To reject it or to ask back, first write the reason into **Your note** or click a suggestion. Then click **Reject** or **Ask**.\
   After **Ask** the request waits under **All waiting** until the person has answered.

Nobody decides on their own request. For people without an account click **For somebody**, fill in the request, and leave the switch **Approve it now** on if it is settled.

### L3. HR, correct a day

Somebody forgot to punch, or a punch is wrong.

1. Open **Time**, **Exceptions**, tab **One punch only**. Or open **Time**, **Daily register** and choose the day.

   ![The daily register](images/guide/register.png)

2. Click the line of the person.\
   You see: the punches of that day and below them, in plain words, why the result is what it is.
3. Click **Add a punch** and type the time, for example `14:05`. For the end of a night shift tick **Next morning**.

   ![Adding the missing punch](images/guide/day-correct.png)

4. Read **What it changes**.
5. Type a reason or click one of the suggestions. Click **Save correction**.\
   You see: the day with its new result. The old state, your name and the reason stay in the record.
6. Click the cross at the top right of the panel and take the next person.

### L4. HR, punches that were not counted

1. Open **Time**, **Exceptions**, tab **Not counted**.

   ![Punches that need a look](images/guide/exceptions.png)

2. Click the small picture, if there is one, to see who it was.
3. The punch counts: click **Accept**. A window opens. Choose the person under **Whose punch is it**, check the time, click a reason, and click **Accept** again. For **Wrong clock** also type the right day and time.
4. The punch does not count: click **Ignore**, and **Ignore** again in the window.
5. Open the tab **To approve**. Here are punches by number at a tablet, and phone punches from outside the mill. Look at the note and the picture, then click **Approve** or **Refuse**. Until you do, the punch does not count.

### L5. Unit HR

The same as L1 to L4, but only for your own unit. New people: [Part I](#part-i-people-and-their-faces). The shift plan is under **Time**, **Roster**: drag over the days first, then click the shift at the top, then **Save**.

### L6. Technician, every morning

1. Open **Device Manager**, **Devices**. Click **Offline** and **Need attention**.
2. Go to each device that is offline. Check the power, then the network cable.
3. Open **Device Manager**, **Jobs**. If a job failed, read the reason beside it. [Part O](#part-o-when-something-does-not-work) explains them.

### L7. Every week

- [ ] **Exceptions**: the tabs **Not counted**, **To approve** and **One punch only** are empty, or you know why not. In the first week of a month choose **Last month** too. Small steps every week save a long evening at the end of the month.
- [ ] **Exceptions**, **Absent in a row**: call people who have been missing for days.
- [ ] The newest backup is there ([Part M](#part-m-backups-updates-and-moving), M1).

### L8. End of the month

Do this on the first working days of the new month. A month can be closed only when it is over.

1. Open **Reports**, **Payroll export** and choose the month.\
   You see: under **1. Check** a list. Green ticks are fine, yellow signs need a look.

   ![The check before payroll](images/guide/payroll.png)

2. Click **Open** beside each yellow line and settle it: missing punches (L3), open requests (L2), punches not counted or to approve (L4).\
   Leave the line "… units are not closed" as it is. It turns green after step 6.
3. Open **Reports**, **Reports**, **Monthly register**. Choose the period **Last month** and the unit, then click **Print** or **Excel**. Let each unit check its own.
4. Open **Time**, **Closing months** and choose the same month.

   ![Closing a month, unit by unit](images/guide/closing.png)

5. Click **Close** beside a unit. Or tick all units and click **Close** in the bar that appears.

   ![Read what is still open before you close](images/guide/closing-ask.png)

6. Click **Close month**.\
   You see: the state **Closed**. From now on nothing in this month changes, whatever anybody does.
7. Go back to **Reports**, **Payroll export**. Under **2. Export** choose the **Layout** and **Excel** or **CSV** (a plain table that payroll programs can read).
8. Click **Export** with the name of the month.\
   If the button is grey, a yellow line is left under **1. Check**. If you know why, tick **I have seen the open checks and want to export anyway**. To settle it, the month has to be opened again first, as described next.

**Something was wrong after all?** Under **Closing months** click **Reopen**, choose or type a reason, and click **Reopen month**. Correct it, close again and export again. Tell payroll that there is a new file.

### L9. Reports

1. Open **Reports**, **Reports**. Every report answers a question.

   ![Reports, sorted by question](images/guide/reports.png)

2. Click a report, choose the period and the unit, then **Print** or **Excel**.

**Send a report by e-mail by itself:** the e-mail settings from D8 are needed.

1. Open **Reports**, **Sent regularly** and click **Send a report regularly** at the top right.

   ![A report every morning at eight](images/guide/schedule.png)

2. Choose the **Report**, the **Period**, how often, and at what time.
3. **To**: one e-mail address per line. Check every address: reports contain personal data.
4. Click **Start sending**.

### L10. Employees, on the phone

1. Open FaceMarQ and sign in.\
   You see: today, the hours so far, and the month.

   ![My attendance on a phone](images/guide/me.png)

2. **Ask for leave**: choose the kind, tap the first and the last day, type a reason, tap **Send**.

   ![Asking for leave](images/guide/me-leave.png)

3. **Missed punch**: choose the day, enter the time, type or tap a reason, tap **Send**. A time that has not come yet cannot be sent.
4. Under **All**, **My requests** you see whether it was approved.\
   If it says **Question asked**, tap it, read the question, and tap **Answer**.
5. Under **All**, **My data** you can change your password, see what is stored about you, and take back the permission for your face.

## Part M: Backups, updates and moving

**You need:** the server and administrator rights.

The commands in this part are typed into an administrator window. It is always opened the same way:

1. Right-click the Windows **Start** button.
2. Choose **Terminal (Admin)** or **Windows PowerShell (Admin)** and click **Yes**.
3. Type the command, or copy it from here and paste it with a right-click. A command is always **one** line, even if it looks like two here. Press Enter.

### M1. A backup every night

**Takes:** 5 minutes, once. **You need:** a second disk in the server or a USB disk that stays plugged in. Here it is `E:`.

1. In the administrator window type, with the letter of your disk:

   ```
   powershell -ExecutionPolicy Bypass -File C:\FaceMarQ\facemarq.ps1 backup -To E:\Backups -Daily
   ```

2. You see: "Windows now copies FaceMarQ to E:\Backups every night at 02:30. Making the first copy now." and then "Backup finished:" with the name of the copy.
3. Open `E:\Backups`. You see: a folder such as `facemarq-2026-12-31-0230`. Only administrators can open it. If Windows says you have no permission, click **Continue**.

**One copy now,** for example before an update or a move: type the same line without `-Daily` at the end.

```
powershell -ExecutionPolicy Bypass -File C:\FaceMarQ\facemarq.ps1 backup -To E:\Backups
```

During a backup FaceMarQ stops for about a minute. Devices keep their punches and send them afterwards. The last 14 copies are kept, older ones are deleted.

- [ ] Every week: look whether there is a folder from last night. A name that ends in `-unfinished` is a copy that broke off, usually because the disk is full. Make room and run the command from step 1 again.
- [ ] Every month: look into the newest folder. The folder `db` and the file `facemarq.key` have to be there.
- [ ] Every month: copy the newest folder to another disk and keep it in **another building**. A backup beside the server does not help after a fire or a theft.
- [ ] Lock these disks away. A copy holds everything, also the key that opens the faces.

### M2. Go back to a backup

Everything entered after the backup is gone afterwards, so think twice. The present data is not deleted: it is put aside.

1. In `E:\Backups` choose the copy you want.
2. In the administrator window type, with the name of your copy:

   ```
   powershell -ExecutionPolicy Bypass -File C:\FaceMarQ\facemarq.ps1 restore -From E:\Backups\facemarq-2026-12-31-0230
   ```

3. You see: "Restored from …" and where the data from before is.\
   If you see "The backup was not brought back. FaceMarQ runs with the data from before.", nothing is lost. The line above it says why.
4. On the page of each device click **More**, **Read punches again** from the day of the backup on. The punches since then come back from the devices.

### M3. Update to a new version

**With Docker** it is one click: administrators see **Update** at the top of the page when there is a new version. Click it, then **Update now**, and wait about a minute. All data stays. Something wrong afterwards? **Setup**, **System**, **Go back to …** starts the version before.
The steps below are for the installation on Windows without Docker.

**Takes:** 10 minutes.

1. Make a backup: M1, "One copy now".
2. Copy the **new** FaceMarQ folder to the server, into a new place, for example `D:\FaceMarQ new`.
3. In it, double-click **3 Install FaceMarQ** and click **Yes**.\
   You see: "FaceMarQ is installed already. The program is replaced, the data and settings stay."
4. Sign in and look at **Setup**, **System**. **Version** shows the date of the new package, and **Running since** the time of the update.

Names, addresses and ports stay as they were.

**The new version does not work?** Double-click **3 Install FaceMarQ** in the **old** FaceMarQ folder, then go back to the backup from step 1 (M2). So always keep the folder of the version you use.

### M4. Move to another computer

Take an hour in which few people punch. Do steps 2 to 4 without a break.

1. New computer: do [Part B](#part-b-copy-the-folder-and-check-the-computer) and [Part F](#part-f-install-it-for-everybody). You do not need to create an account.
2. Old computer: make a backup (M1, "One copy now").
3. Old computer: take FaceMarQ off, so that two do not run at the same time. The data stays there:

   ```
   powershell -ExecutionPolicy Bypass -File C:\FaceMarQ\facemarq.ps1 uninstall
   ```

4. New computer: plug in the disk and go back to the backup as in M2. Now all people, punches and accounts are there.
5. Best: let the network person give the new computer the **old address**, restart it, and do the step in M6. If also the ports on the new address card are the same as before, the devices find it by themselves. Otherwise enter the new values on every device ([Part J](#part-j-connect-the-wall-devices), J3).
6. On the page of every device click **More**, **Read punches again**, from the day of the backup on. The punches made during the move come in.
7. Install the **new** certificate on computers, phones and tablets ([Part G](#part-g-open-it-on-other-computers-and-phones)). The old one no longer fits.
8. Turn on the nightly backup on the new computer (M1).

### M5. The administrator forgot the password

If there is a second administrator: **Setup**, **Users**, click the user, **New password**. Otherwise, on the server:

1. In the administrator window type, with your user name at the end:

   ```
   C:\FaceMarQ\server\FaceMarq.Server.exe reset-password admin
   ```

2. You see: "New password:". Type a new one and press Enter. It is visible while you type, so nobody should look over your shoulder.
3. You see: "Done. The user has to choose a new one at the next sign-in."\
   If you see "Use at least 10 characters" or "This password is too easy to guess.", type the command again and choose a longer password. "There is no user …" means that the user name at the end is not right.

### M6. A new certificate: after two years, or when the address changed

The certificate from the installation is valid for 24 months. Put the date into your calendar. After it, browsers warn again. Devices on the wall are not affected.

1. Make a backup (M1, "One copy now").
2. In the administrator window type:

   ```
   powershell -ExecutionPolicy Bypass -File C:\FaceMarQ\facemarq.ps1 install -NewCertificate
   ```

3. You see: "A new certificate was made." and the address card. Compare it with the old one. After two years all numbers have to be the same.
4. Install the new `FaceMarQ certificate.cer` on all computers, phones and tablets ([Part G](#part-g-open-it-on-other-computers-and-phones)).

**You installed with a name of your own (F4) and the name or number has changed?** Then give all of them again in step 2, the most used one first,
with commas and **without** spaces:

```
powershell -ExecutionPolicy Bypass -File C:\FaceMarQ\facemarq.ps1 install -NewCertificate -Name attendance.example.com,192.0.2.10
```

Has the address changed, the devices on the wall need the new address too: [Part J](#part-j-connect-the-wall-devices), J3.

### M7. Remove FaceMarQ

Use the command `uninstall` from M4. You see: "Removed. All data is still in …". Attendance records have to be kept for years, so keep that folder or a backup.

## Part N: Switch the old software off

**Takes:** an hour, then a month of waiting. **You need:** the old server and administrator rights on it.

Only when all of this is true:

- [ ] Every wall device is **Online** in FaceMarQ.
- [ ] At least one month was closed with FaceMarQ and paid from it.
- [ ] The nightly backup of FaceMarQ works.
- [ ] You have the administrator number and passcode of **every** device. Ask the old supplier for them **before** you end the contract.

Keep this order. Until step 8 you can go back at any time.

1. In FaceMarQ open **Setup**, **Import old records**. Click **Fetch now** a last time and wait until it is done. Then switch **Follow the old system** off. A window asks. Click **Stop following**.\
   If **Fetch now** is grey, following is off already.
2. On the old server open **SQL Server Management Studio**. Right-click the SmartFace database, choose **Tasks**, **Back Up**, and click **OK**. Copy the file it makes to another disk and keep it.
3. Copy the folder of the old website and the folder of its scheduler service to the same disk.
4. Open **Services** from the Start menu. Find the services of SmartFace. Right-click each one, choose **Properties**, click **Stop**, set **Startup type** to **Disabled**, and click **OK**.
   Take care: do **not** stop services whose names begin with FaceMarQ.
5. Open **IIS Manager** (the Windows program that runs websites). Click the SmartFace site and choose **Stop** on the right. Then open **Application Pools** and stop the pool of this site too.
6. Check FaceMarQ: all devices **Online**, new punches under **Live punches**.
7. Wait a month.

   **The way back until here:** in **Services** set **Startup type** back to **Automatic** and click **Start**. In **IIS Manager** start the pool and the site. Then enter the old address on the devices ([Part J](#part-j-connect-the-wall-devices), J6).
8. Nobody missed anything? Remove the site in IIS and uninstall the services.
9. Have the ports of the old software closed in the firewall and router, and end the remote access of the old supplier. Does FaceMarQ run on the same server? Then do **not** close the ports on your address card.
10. Change the passwords the old software used, above all that of the database administrator (`sa`). Such passwords stand in its settings files in plain text.
11. In FaceMarQ click **Disconnect**, then **Delete the login** ([Part E](#part-e-bring-the-old-records-over), E8).
12. Tell the old supplier in writing that the contract ends.

**Do not delete the old database.** Take it offline when you are sure, and keep the backup for as long as the law asks you to keep attendance records.

FaceMarQ took port 8116 because something else held 8016? Leave it like that. There is no need to change it back.

## Part O: When something does not work

Look for the words you see. If nothing fits, go to the end of this part.

### Installing and starting

Errors in the black or blue window are red. Only the first sentence matters. A grey line below it is for the person who looks after FaceMarQ.

| You see | What to do |
| --- | --- |
| "Windows protected your PC" | Only if the folder comes from somebody you trust: **More info**, **Run anyway** |
| "… is missing. Copy the whole FaceMarQ folder again." | The folder is not complete, or you started it inside a zip file. Right-click the zip file, **Extract All**, and start from the new folder |
| "Another program uses port 8014." or "Port 8014 is used by another program." | Double-click **Stop trying FaceMarQ** in the folder where you tried it. If that does not help, restart the computer |
| "Port … is used by another program. Choose another one, for example: …" | Install as in F4 and add to the line what the message suggests |
| "FaceMarQ was not installed, because Windows did not get your permission." | Start again and click **Yes**. You need a Windows login with administrator rights |
| "This needs administrator rights." | Open the window as described at the start of [Part M](#part-m-backups-updates-and-moving) |
| "FaceMarQ is installed here and goes on running. There is nothing to stop." | Nothing is wrong. **Stop trying FaceMarQ** only ends a trial |
| "Failed to start service …", also "Service 'FaceMarQ' cannot be started" | Restart the computer and wait three minutes. If it does not help, go to the end of this part |
| "FaceMarQ is installed in … already. Leave out -Folder to update it there." | Type the command again without `-Folder` |
| "The database did not start. The reason is in …" | Open the file it names and read the last lines. Often the disk is full or the antivirus blocks the folder |
| "FaceMarQ did not answer at …" | Wait two minutes and open `http://localhost:8014`. If nothing comes, restart the computer. The reason is in the place the message names. For "Event Viewer": click **Start**, type `Event Viewer`, open **Windows Logs**, **Application**, and look for lines with a red sign and the source **FaceMarq.Server** or **.NET Runtime** |
| "Running scripts is disabled on this system" | First type `Set-ExecutionPolicy -Scope Process Bypass`, then the command again |
| "Daily backups need FaceMarQ to be installed first." | Do [Part F](#part-f-install-it-for-everybody) first |
| "Say which backup, for example: …" | The folder after `-From` is wrong. It has to be the one that contains the folder `db` and the file `facemarq.key` |

### Opening it and signing in

| You see | What to do |
| --- | --- |
| "Your connection is not private" or "Not secure" | The certificate is missing on this device: [Part G](#part-g-open-it-on-other-computers-and-phones). On an iPhone the second switch is often forgotten |
| The same warning although the certificate is installed | Close all browser windows and open it again. Type exactly the address from the address card. Is the certificate older than 24 months? See M6 |
| "This site can't be reached" | Did you type `https://`? Does your address end in `:5443`? Is the server on? Is your phone in the company Wi-Fi? |
| "FaceMarQ cannot be reached" | The page is open, but the server does not answer. Wait a minute: perhaps a backup is running. Otherwise look at the server |
| "Enter the setup code from the server's log." | You create the first account from another computer. Do it on the server itself, at `http://localhost:8014`. No code is needed there |
| "The user name or password is not right." | Look at capital letters. After five wrong passwords the account is locked for 15 minutes |
| "Too many wrong attempts from this device." | Wait 15 minutes, or use another device. **Unlock** does not help here, because the device is blocked and not the account |
| "This password is too easy to guess." | Take a longer one, for example a short sentence |
| "Your account has no permissions yet." or a page is empty | An administrator opens **Setup**, **Users** and gives the account a role and a **unit** |
| "You are not allowed to do this." | Your role does not include it. Ask the administrator |
| "This page stopped working" | Press **F5**. If it comes again, note what you clicked and tell the person who looks after FaceMarQ |

### Bringing old records over

A code in brackets may follow these messages, such as "(Code 258)". You can ignore it.

| You see | What to do |
| --- | --- |
| "SQL Server cannot be reached. Check the address, the port and the firewall." | Compare the address and port with the person who looks after the old server. TCP/IP has to be switched on in *SQL Server Configuration Manager*, and the firewall there has to let the port in |
| "SQL Server does not accept this user and password." | Type both again. The server has to accept SQL logins ("SQL Server and Windows Authentication mode") |
| "This user cannot open a database with this name." | Check the name of the database. In E1, step 3, its tick may be missing |
| "This user may not read the old system's tables." | The role **db_datareader** is missing: E1, step 4 |
| "This database does not look like the old system." | It is another database of the same server. Ask for the name of the one that holds the attendance |
| "The certificate of the server is not trusted by this computer." | Take the tick away at **Check the certificate of the server** |
| "SQL Server took too long to answer" | Try again at a quiet hour |
| "Only months that are over can be copied and closed." | Choose an earlier month under **Last month to close** |
| "The old system is away" or "The old system cannot be reached" | The old server is off or the network is down. FaceMarQ fetches the missing punches when it is back |

### Wall devices

| You see | What to do |
| --- | --- |
| "Waiting for the first contact" for more than five minutes | The checks in J4 |
| "This server does not listen for wall devices." | FaceMarQ is only being tried on this computer. Install it: [Part F](#part-f-install-it-for-everybody) |
| "The clock is … ahead" or "… behind" | Click **Set clock**. Punches of a clock that is less than 10 minutes wrong count with the wrong time: correct those days (L3) if somebody became late by it |
| "… is offline" | Check power, then the network cable, then the router. The punches are safe in the device |
| **All** devices are offline | The server: is it on, has its address changed, was the firewall changed? |
| "The clock of … is wrong" | It is more than 10 minutes wrong. Click **Set clock** on the page of the device. Its punches were kept aside: look at them under **Time**, **Exceptions**, **Not counted** |
| "A new device is calling in" | Is it yours? Click **Install**. If you do not know the serial number, do not install it and ask |
| "This device is already installed as …" or "This device was retired as …" | It came with the old records. Open it in the list under **Device Manager**. A retired one can be brought back there, tab **Settings** |
| "A second device says it is …" | Two devices use one serial number. If you moved the device or its address changed, wait a little. Otherwise find the second device |
| "Someone unknown was enrolled at …" | Somebody entered a person directly on the device. Add the person in FaceMarQ, or remove the entry |
| "Should people be removed from …?" | They have left, are blocked or were taken off by hand. Click **See who**, then **Remove**. Nobody is removed until you answer |
| Job failed: "The device is full." | Remove people who do not punch there |
| Job failed: "The device has this person without a face." | Take the face: [Part I](#part-i-people-and-their-faces), I4 |
| Job failed: "This model cannot do that." | Do this step on the device itself |
| Job failed: "This person has no number for devices." | Open the person and enter a **Device number** |
| Punches from last week are missing | On the page of the device: **More**, **Read punches again** |

### Tablets

| You see | What to do |
| --- | --- |
| "This address is not secure, so the browser will not allow the camera." | Type the address with `https://`, and install the certificate: [Part G](#part-g-open-it-on-other-computers-and-phones) |
| "The camera does not work" | Tap the lock or the sign left of the address in Chrome, **Permissions**, **Camera**, **Allow**. Close other apps that use the camera |
| "This code is not right, or it has run out." | Make a new one: **Device Manager**, **Kiosks**, **Show a pairing code** |
| "Your face is not known here" | Is a face stored (I3)? Does the person belong to the unit of the tablet? |
| "Your office will confirm this punch." | All is well. HR approves it under **Time**, **Exceptions**, tab **To approve** (L4) |
| "It is too dark here" | More light on the face, less light behind it |
| "The server cannot be reached" | Check the Wi-Fi. The tablet goes on working and sends the punches later |

### Daily work

| You see | What to do |
| --- | --- |
| Everybody is absent today | Look at **Device Manager**. Probably the device is offline. The days are worked out again when the punches arrive |
| Somebody came but is shown as absent | Look under **Time**, **Exceptions**, **Not counted** and **To approve**. Otherwise add the punch (L3) |
| Somebody is late every day although they are not | The shift is wrong. Open the day in the register and read **Why this result**. Then correct the shift in the profile, tab **Working rules** |
| "No data" | FaceMarQ has nothing from the device for this day, so it does not say "absent" |
| I changed a shift, but old days stay the same | Open **Time**, **Closing months**, **Work out days again**, and choose the period |
| A day cannot be corrected | The month is closed. **Reopen** it under **Closing months** |
| Employee sees "Punching by phone is not switched on for you." | HR opens the person and switches on **May punch with their phone**. The unit also needs its place on the map: **Setup**, **Units** |
| "No mail server is set up yet, so nothing can be sent." | Step D8 |
| "The mail server refused the user name or password." | Many providers want an "app password". Ask yours |
| "No secure connection to the mail server." | Check the port: usually 587, or 465 |
| "The disk is almost full" | Make room on the server. Old backups on the same disk are often the reason |

### If nothing helps

1. Restart the server and wait three minutes. This is safe: devices keep their punches.
2. Open **Setup**, **System** and take a picture of the page. It shows the version, the disk and the last nightly run.
3. Write down what you clicked, what you saw, and at what time.
4. Give this to the person who looks after FaceMarQ. **Never** send passwords, the file `facemarq.key` or a backup along.

## Part P: Small glossary

| Word | Meaning |
| --- | --- |
| Address, IP address | The number of a computer in the network, such as `192.0.2.10` |
| Address card | The lines the installer shows at the end. Also in `C:\FaceMarQ\My FaceMarQ addresses.txt` |
| Administrator | In Windows: a login that may install programs. In FaceMarQ: the role that may do everything |
| Backup | A copy of everything, for bad days |
| Browser | The program that shows web pages: Chrome, Edge, Safari |
| Certificate | The proof for a browser that it really talks to your server |
| Closing a month | Fixing its figures, so that nobody can change them after payroll |
| CSV | A plain table that Excel and payroll programs can read |
| Database | The place where FaceMarQ keeps its records. It comes with FaceMarQ |
| Device | The face reader on the wall at the gate. Older papers call it a terminal |
| Device number | The number by which devices know a person |
| FA, VF | Two generations of wall devices. Their faces do not fit each other |
| Firewall | Decides who may reach which port of a computer |
| Grace | Minutes after the start of a shift that do not count as late |
| Heartbeat | A short sign of life a device sends again and again |
| Kiosk | A tablet, phone or PC used like a wall device |
| Port | A numbered door of a computer. Each program listens at its own |
| Punch | One time stamp: somebody showed their face and came or went |
| Register | The list of all people of a day with their times |
| Role | What an account may do |
| Roster | The plan of who works which shift on which day |
| Server | The computer FaceMarQ runs on. Also the program itself |
| Service | A program that Windows starts by itself, without anybody signing in |
| SQL Server | The database program of the old system |
| Unit | A company, a mill or an office |
| VPN | A protected connection between two places over the internet |
| Weekly off | The regular free day of the week |
