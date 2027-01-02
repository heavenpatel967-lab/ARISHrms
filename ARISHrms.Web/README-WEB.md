# ARIS HRMS on your phone (web version)

`ARISHrms.Web` is a second program that runs on the **same office PC** as the desktop app and opens
in any phone browser (Android or iPhone). It works on the **same `ArisHRMS.db`**: there is no copy and no syncing.
Anything you change on the phone is in the desktop app straight away, and the other way round.

It reuses the desktop app's own code (`SERVICES`, `MODELS`, `DATA`), so every total, colour and verdict is
calculated exactly the same way.

The only changes it makes to the database are two new tables: `WebUsers` for the phone logins and what each user
may do, and `WebActivity` for the activity log. The desktop app ignores both.

## What's in it

Every screen of the desktop app.

- **Sign-in:** users with passwords. An admin can add and remove users, and everyone can change their own password.
- **Access per user:** an admin chooses, for each user, which screens they see and which changes they may make
  (see [Who can see and change what](#who-can-see-and-change-what)).
- **Activity log (admins):** who changed what and when, with the old and the new value.
- **Employee Master:**
  - Search and filters: department, designation, category, active / left.
  - Tap to call, plus a WhatsApp button.
  - Edit name, phone, Aadhar and village.
  - Department-wise Excel export.
- **360 profile:** financial summary, advance-taken dots, leave months, village visit history and track record, with a printable report.
- **Advance Ledger:**
  - Latest month first.
  - Tick or untick, change the taken date, add an advance on any date, set the monthly limit.
  - After each change the page comes back to the row you changed.
  - Excel export, and Print / PDF.
- **Loan Ledger:** summary, repayment dots, monthly timeline, Excel export, Print / PDF.
- **Track record on every ledger:** good / bad remarks (add / delete), village-leave dots, and the verdict.
- **Informed / without-informing leaves:** edited month by month, the same as **Edit** on the PC.

- **Attendance & Punches:**
  - Import .ddd / .ren files, either uploaded from the phone or ticked from the import folder on the PC.
  - Import the employee master .dbf.
  - Exceptions or all records, with search.
  - Edit selected: the same 8 times for every ticked row, with "keep blank as original".
  - Auto-Fill OUTs, with the audit CSV of the old punches to download.
  - **Overtime after midnight** stays with the day it started: a punch before 06:00 goes with the day before when it
    is the end of that day's work, and shows as e.g. `04:01+1` (the next day). It goes with the day before when:
    - that day has punches until at least 12:00, and all of them fit in the 8 punch columns; and
    - either the morning has nothing else from 06:00 on, or the day before is missing its out and the morning's
      own punches are a complete day starting before 11:00 (or the person was still at work at 20:00 or later).
    Someone who starts at 05:00 (casting) keeps that punch on their own day. This happens on every import, in the
    web version and the desktop app (same code).
  - **Process punches again** (for users who may import punches): builds all records again from the punches that are
    already imported, the same as an import does, without adding a file. Importing the same file again would add its
    punches twice. Changes from Auto-Fill OUTs and Edit selected are redone from the original punches, so run
    Auto-Fill OUTs again afterwards.
  - Export final .ddd, as a .zip download or saved into a folder on the PC. Both export the records the list is
    showing (date, CAT, Shift and exception filters, all pages), one file per work date.
  - **Overtime after midnight in the export** (admins choose it in the export box, everyone's export uses it):
    - *with its own date* (the normal way): the 04:01 of 02/12 that goes with 01/12 is in the 01/12 file as
      `021226010401`. EasyPay puts such a line on 02/12.
    - *on the day it started* (for EasyPay): it is written on the work date with 24 added to the hours,
      `011226012801` = 01/12, 28:01. Only punches of the next day are written like that.
    Try one day in EasyPay first. Importing such a file here reads `28:01` back as 02/12 04:01. The desktop app's
    own export always writes each punch with its own date.
- **Monthly attendance summary:** present, week offs, absent, OT, late, early out, missing punch, day by day.
  You can change the week-off day and the OT rounding. Excel export and Print / PDF.
- **Late / Absent / History** from MONDATA.DBF, each with Excel export.
- **Late coming (entered by hand):** each time someone comes late, enter the date, the time they came and a remark.
  - One list per day (with ‹ Prev / Next ›) and one list per employee, each with Excel export.
  - The 360 profile and the 360 report / PDF show a green **Never late**, or a red **Late N times** as soon as there
    is one entry, with the entries.
  - Access: *Late coming* to see it, *Add late entries* and *Delete late entries* to change it. Other users get
    it only after an admin ticks it for them in Web users.
- **Village Visit / Leaves:**
  - Add a visit and enter the return date later.
  - Delete a visit.
  - CSV import with a preview before anything is saved. After the preview you choose:
    - **Add new visits:** visits that are already saved stay as they are, and are not updated.
    - **Replace all** (admins only): deletes every saved village visit and saves the file's visits instead, in one
      step, so when the latest sheet has new return dates they are all up to date. The old visits are first saved to
      `Backups\VillageVisits-before-replace-<date>-<time>.csv` next to `ArisHRMS.db`, with a download link on the
      page; importing that file with **Replace all** puts them back. If anything goes wrong, nothing changes.
      The informed / without-informing leave marks are not touched.
- **Document Manager:**
  - Upload a file, or a photo straight from the phone camera.
  - Open / download and delete.
  - A list of documents expiring in the next 30 days.
- **Dashboard:** the same counts as the PC, plus who is not back from village leave yet.

**Admins only:**
- Attendance Settings (always auto-fill, early lunch, week-off date swap)
- Clear Punches
- Saving .ddd files to a folder on the PC
- Changing the import folder or the MONDATA path
- **Data & Imports:**
  - Sync DBFS Folder, with a preview and a keep / remove choice
  - Single .DBF
  - Import Phones, with a preview
  - Import Advance Limits CSV

Uploaded documents are stored in the same `Employees\Documents` folder as the desktop app (next to `ArisHRMS.db`),
so both apps see the same files.

## Who can see and change what

Open **☰ → Web users**, then **Access** under a user's name.

- **Screens:** tick a screen and it shows in that user's menu. They can open it, search and filter, and download its
  Excel, Print / PDF and .zip files.
- **Changes:** under each screen, tick only the changes that user may make, for example *Add remarks* without
  *Delete remarks*. The buttons for everything else are not shown to them. The program also refuses those changes
  if someone tries anyway, and the attempt goes into the activity log.
- **The 360 report / PDF** shows loan and advance figures, so it needs Employee Master plus both ledgers. On the 360
  profile, the loan and advance boxes only show for users who can open those ledgers.
- **Picking an employee:** someone who has, say, the Loan Ledger but not Employee Master still gets the employee list
  to pick from, with names and codes but no phone numbers.
- **Admins** can do everything, including Web users, Data & Imports, the Activity log, Attendance Settings,
  Clear Punches and the folder settings on the PC.
- A change to someone's access counts from their next tap. They don't have to sign in again.
- You can't change your own access, and the last admin can't lose admin, so nobody locks themselves out.
- Users who existed before this update keep exactly what they could do before (every screen and every change),
  until you change it.

## Activity log

**☰ → Activity log** (admins only) lists, newest first:

- every change: who, when, the screen, the employee, and what changed (old value → new value);
  Aadhar numbers show only their last 4 digits;
- every refused attempt (someone tried something they don't have access to);
- every download (Excel, Print / PDF, .zip, documents);
- every sign-in and sign-out, wrong passwords for real user names, and lock-outs (5 wrong tries lock for 15 minutes).
  A typed name that is not a user is not stored, in case it was a password typed into the wrong box.
  Because the site is on the internet, at most 100 failed sign-ins an hour are written.

Filter by date, user, screen or type, search for an employee or any text, and export the list to Excel.
On remarks, admins also see who added each remark and when.

The log is one new table, `WebActivity`, in `ArisHRMS.db`. Changes made in the desktop app are not in it,
because the desktop app has no sign-in and can't tell who made them.

## 1. Build it (in Visual Studio, on your PC)

To update a PC where it is already installed, without Visual Studio, see
[3c. Update to the newest version with one click](#3c-update-to-the-newest-version-with-one-click-nothing-to-install).

Open `ARISHrms.slnx`. It now has two projects. To make the phone version, run this in a terminal in the repo folder:

```
dotnet publish ARISHrms.Web/ARISHrms.Web.csproj -c Release -r win-x64 --self-contained true -o publish-web
```

`--self-contained true` means the office PC needs nothing extra installed.
Copy the `publish-web` folder to the office PC, for example to `C:\ARISHrmsWeb`.

## 2. Point it at the database (office PC)

1. Open `C:\ARISHrmsWeb\appsettings.json`.
2. Set `DatabasePath` to the `ArisHRMS.db` that sits **next to the desktop ARISHrms.exe**, using double backslashes:

   ```json
   "DatabasePath": "C:\\ARISHrms\\ArisHRMS.db"
   ```

If the file isn't found, the program stops and says so. It never creates a new, empty database.

**Back up `ArisHRMS.db` first, like for every update.**

## 3. Start it and create the first user

1. Double-click `ARISHrms.Web.exe`. A window opens with the text "ARIS HRMS web is running". Keep it open.
2. On the office PC, open `http://localhost:5080` in a browser.
3. Click **Create the first admin user**.
4. Enter the setup code from `C:\ARISHrmsWeb\SETUP-CODE.txt` (it is also shown in the program window), then choose your user name and password.
5. Add the other 3 people from **☰ → Web users**.

## 3b. Make it start with the PC, without anyone signing in to Windows

With this, someone only has to switch the PC on. It can stay on the Windows sign-in screen
and nobody needs to know your Windows password.

1. Close the `ARISHrms.Web.exe` window if it's open.
2. In `C:\ARISHrmsWeb`, right-click **install-service.cmd** and choose **Run as administrator**.
   This installs the "ARIS HRMS Web" Windows service, which starts at power-on and restarts itself if it ever stops.
3. Check that `http://localhost:5080` still opens on the PC.
   If it doesn't, look for `STARTUP-ERROR.txt` in `C:\ARISHrmsWeb`.

To remove the service, run **uninstall-service.cmd** as administrator. Your files and database stay as they are.

After changing `appsettings.json` or copying a new version, restart the service:
**Win + R → `services.msc` → ARIS HRMS Web → Restart**. To update the program files, stop the service first,
or use the one-click update below.

## 3c. Update to the newest version with one click (nothing to install)

`update-from-github.cmd` does the whole update on the office PC by itself: it downloads the newest code from
GitHub, builds it and installs it. No Git, Visual Studio or .NET needs to be installed.

1. **The first time only, get the file.** Open
   https://github.com/heavenpatel967-lab/ARISHrms/blob/master/ARISHrms.Web/update-from-github.cmd ,
   click **Download raw file** (the download arrow above the code), and save it in the program folder,
   next to `ARISHrms.Web.exe` (for example `D:\salary\ARISHrmsWeb`). After that, every run first checks GitHub
   for a newer copy of this file and switches to it by itself.
   Copies downloaded before January 2027 stopped with "the build failed" and can't fix themselves: download the
   file once more, the same way, and replace the old one.
2. **Right-click `update-from-github.cmd` → Run as administrator.** If Windows shows "Windows protected your PC",
   click **More info → Run anyway**. This is only needed the first time.
3. **Wait** until it says **Done**. The first run takes 5-15 minutes, because it downloads the .NET 10 SDK
   (about 300 MB, kept for next time). Later runs take 1-3 minutes. Phones can't use the site only during
   the last minute or two, while the files are swapped. Don't click inside the black window while it runs:
   Windows pauses it until you press Enter.

If the desktop app is open, it asks you to close it first, so the database backup is complete.
The program folder's path must not contain `( ) & @ ^`, because Windows can't run a script as administrator from
such a folder.

What it does, in this order:

- **Get the code:** downloads the code of the `master` branch. Merge a pull request on GitHub first, then run it.
  If the code has a newer copy of `update-from-github.cmd`, it switches to that copy first.
- **Get the .NET 10 SDK and the packages:** the SDK is kept for next time. If an earlier download didn't finish,
  it downloads the SDK again. The packages come only from nuget.org.
- **Build:** builds the program, the same way as `dotnet publish` in section 1. The build uses its own settings,
  package and temp folders in the work folder, so this PC's own .NET or NuGet settings can't get in the way.
- **Stop and back up:** stops ARIS HRMS Web, then backs up `ArisHRMS.db` (the 10 newest backups are kept) and the
  current program.
- **Copy:** copies the new files. `appsettings.json` and the `keys` folder stay as they are.
- **Start and check:** starts the service (and installs it if it isn't installed yet), then checks that the sign-in
  page answers. If it doesn't, it puts the previous version back and starts that.

Everything it downloads, builds and backs up goes into a folder next to the program folder, with `-update` added
to the name, for example `D:\salary\ARISHrmsWeb-update`. That folder needs about 3 GB of free space. If something
goes wrong, the details are in `update-log.txt` there (and, if getting the packages failed, in `restore-details.txt`). It needs internet and Windows 10 (1803 or newer) or 11.
It does not touch the desktop app.

Another branch, for testing: `update-from-github.cmd branch-name`.

**Windows settings on the office PC (once):**
- **Windows password:** give the Windows user account a password, so employees who switch the PC on can't get past the sign-in screen.
- **No sleep:** Settings → System → Power → Screen and sleep → when plugged in, put the PC to sleep after **Never**.
  The screen may switch off; the PC must not sleep.
- **Laptop lid:** Control Panel → Power Options → Choose what closing the lid does → When plugged in: **Do nothing**.
- **DBFS folder on a network drive:** a service can't see drive letters like `Z:`. Tell me if your DBFS folder is on another PC.

## 4. Use it from anywhere (free Cloudflare Tunnel)

The program only listens on the PC itself (`localhost:5080`). Cloudflare Tunnel carries it to your phones
over https, without opening any port on the router.

1. **Create an account and add a domain.**
   - Make a free Cloudflare account.
   - Add a domain, or buy one in Cloudflare Registrar (about ₹800–1,000 a year).
2. **Create the tunnel.**
   - Go to **Zero Trust → Networks → Tunnels → Create a tunnel** and choose **Cloudflared**.
   - On the office PC, run the Windows install command it shows, in a terminal opened as administrator.
     This installs `cloudflared` as a Windows service, so it also runs while nobody is signed in to Windows.
3. **Add a public hostname** (for example `hrms.yourdomain.com`):
   - Service: `HTTP`
   - URL: `localhost:5080`
4. **Recommended: an extra lock in front of the site.**
   - Go to **Zero Trust → Access → Applications → Add → Self-hosted** and pick `hrms.yourdomain.com`.
   - Add a policy that allows only your 3–4 email addresses.
   - Each person then gets a one-time code by email before they even see the sign-in page.
   - This is free for up to 50 users. Cloudflare asks for a card to verify the account, but doesn't charge for this.

Cloudflare's guide: https://developers.cloudflare.com/cloudflare-one/connections/connect-networks/

## 5. Put it on the phone's home screen

- **Android (Chrome):** open the site, then **⋮ → Add to Home screen**.
- **iPhone (Safari):** open the site, then **Share → Add to Home Screen**.

It then opens full screen like an app.

## Good to know

- **The PC must be switched on** (the Windows sign-in screen is enough once the service is installed), and the DBFS folder must be reachable.
  The phone reads monsum.DBF and MONDATA.DBF through the PC, from the same folder the desktop app uses.
- **Print / PDF on a phone:** open the report, tap **Print / Save as PDF**, then choose "Save as PDF" or share it.
- **Security:**
  - Passwords are stored as salted hashes.
  - Five wrong passwords lock that user name for 15 minutes.
  - Changing or resetting a password signs that user out on every phone.
- **Using both at once:** both the desktop app and the phones can be used at the same time. SQLite waits a moment if both save in the same instant.
