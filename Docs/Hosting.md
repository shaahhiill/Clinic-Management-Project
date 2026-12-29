# Hosting

A free demonstration with invented data: the application on Render, the database on Neon. **Do not enter real patients.** [COMPLIANCE.md](COMPLIANCE.md) lists what is missing for that.

## What to expect from the free plans

- The site sleeps after 15 minutes without visitors. The next visit takes about a minute.
- The free processor is small, so signing in and making a PDF are slower than on your computer.
- Render's free plan does not let the application send email by the usual route. Invitations, password links and reminders are not delivered. Messages to patients are marked "Recorded", not "Sent".

## First time

### 1. Database, on Neon

1. Create an account at [neon.com](https://neon.com) and a project. Choose PostgreSQL 18 and the region **Europe (Frankfurt)**. The region cannot be changed later.
2. Choose **Connect** and copy the connection string, which starts with `postgresql://`. It contains a password. Do not put it in a file, a chat or Render.
3. Stop the application on your computer if it is running. In the project folder:
   ```powershell
   powershell -ExecutionPolicy Bypass -File scripts\host-db.ps1
   ```
4. Paste the connection string when asked. Nothing appears while you paste.

The script makes two limited database users, the tables and the sample data. It shows the password of the demo accounts and puts the values for Render on the clipboard.

### 2. Application, on Render

1. Merge the code into `Develop` first, because Render builds that branch.
2. Create an account at [render.com](https://render.com) with GitHub, and allow it to read this repository only.
3. Choose **New**, then **Blueprint**, and this repository. Render reads `render.yaml`.
4. Enter the values it asks for. The first two are on the clipboard from the script, each after its `=`:
   - `ConnectionStrings__App`
   - `ConnectionStrings__Portal`
   - `PublicUrl`: the address of the site, such as `https://vitaloom.onrender.com`. Render may add letters to the name. If so, correct this value afterwards.
5. Choose **Apply**. The first build takes several minutes.

### 3. Straight away

Sign in as `admin@clinic.example` and connect an authenticator app. Until you do, anyone who has the demo password could connect theirs.

## Try the demo

`Demo__Enabled=true` lets any visitor look around as a doctor, nurse, receptionist, billing clerk or patient, without a password. The server refuses every change they try to make. Remove the setting to turn it off.

- **Never turn it on where there are real patients**, because it opens records to everyone. It also shows visitors the names and email addresses on the staff page, so do not add real people there.
- Each time the site wakes up, it adds rota and bookings for the days around today.

## Turn on the AI

1. Create a free account at [console.groq.com](https://console.groq.com). No payment card is needed. Make an API key.
2. In Groq, under **Settings**, then **Data Controls**, turn on **Zero Data Retention**.
3. In Render, open the site, then **Environment**, and add `Ai__Key` with the key as its value. Never put the key in a file or a chat.

The free plan allows about 100 requests a day for each of the two models. Repeated questions do not count, and each visitor can ask 20 times a day. Remove `Ai__Key` to turn it off.

## Later

- **New code:** Render builds and publishes `Develop` after every merge.
- **A change to the database:** run `scripts\host-db.ps1` before merging. It remembers the connection string.
- **New passwords for the two database users:** `scripts\host-db.ps1 -NewPasswords`. The site stops working until you replace the values under **Environment** in Render with the ones on the clipboard.
- **Another database:** `scripts\host-db.ps1 -NewDatabase`.

## How it fits together

- The owner of the database can change its structure. That password stays on the computer that runs the script, in .NET user secrets. The site gets the two limited users only.
- The visitor's address for the sign-in limit comes from the header named in `Proxy__AddressHeader`. The host must set that header itself, or visitors could avoid the limit.
- `Dockerfile` builds the screens and the server into one image. Any host that runs containers can use it.
