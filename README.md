# VitaLoom

A clinic management system for one organisation with several sites. Reception books and checks in, clinicians see patients and write notes and prescriptions, billing invoices and takes payments, and patients can see their own record.

![The appointments screen](web/src/landing/images/calendar-light.jpg)

| Patient record | Patient view |
|---|---|
| ![A patient record with allergies at the top](web/src/landing/images/record-light.jpg) | <img src="web/src/landing/images/portal-light.jpg" alt="Test results on a phone" width="260"> |

All people, medicines and results are invented. Do not use it with real patient data until the gaps in [Docs/COMPLIANCE.md](Docs/COMPLIANCE.md) are closed.

## What it does

- Patients: registration with a duplicate check, allergies, history, documents
- Appointments: day, week and list views, no double booking, waiting queue, reminders
- Consultations: notes that are signed and then amended, never overwritten, with diagnoses and vitals
- Prescriptions with allergy checks, lab orders and results, referrals, follow-ups
- Invoices, payments, refunds and credit notes
- Pharmacy stock, rota, staff, sites, reports, audit log
- A view-only login for patients
- Optional AI for doctors, on a free service: a summary of a record with links to its sources, rough notes sorted into sections, and a draft message to the patient about results
- Light and dark colours, following the device or chosen with the button at the top

## Who can see a patient

| Role | Records |
|---|---|
| Doctor | Patients they are assigned to, booked with or covering |
| Nurse | Patients with a visit today or an open task at their site |
| Reception, billing | Contact details, bookings and invoices. No clinical notes. |
| Administrator | Contact details. No clinical notes. |
| Patient | Their own record only |

A doctor or nurse can open another record in an emergency by giving a reason. Access ends by itself and an administrator reviews it. Every view and change is logged. The full rules are in [Docs/Rules.md](Docs/Rules.md).

## Set up on Windows

No administrator rights are needed.

1. Install [Node.js](https://nodejs.org) 22.22 or later.
2. Install the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) for your user. In PowerShell, from any folder:
   ```powershell
   Invoke-WebRequest https://dot.net/v1/dotnet-install.ps1 -OutFile dotnet-install.ps1
   .\dotnet-install.ps1 -Channel 10.0
   ```
3. Download the [PostgreSQL 18 binaries](https://www.enterprisedb.com/download-postgresql-binaries) as a zip and unpack them, so that `%LOCALAPPDATA%\ClinicDev\pgsql18\pgsql\bin\postgres.exe` exists.
4. In the project folder:
   ```powershell
   powershell -ExecutionPolicy Bypass -File scripts\setup.ps1
   npm --prefix web install
   powershell -ExecutionPolicy Bypass -File scripts\dev.ps1 -Seed
   ```
5. Open http://localhost:5173.

After the first time, `scripts\dev.ps1` is enough. `-Seed` adds demo data to an empty database and leaves existing data alone. Ctrl+C stops the application, and `scripts\db-stop.ps1` stops the database.

Database passwords are made during set-up and kept in .NET user secrets, outside the repo. Your own optional settings go in `.env`: see [.env.example](.env.example).

## Turn on the AI (optional)

It is free and needs no payment card. Without a key, the AI buttons do not appear and everything else works.

1. Create an account at [console.groq.com](https://console.groq.com) and make an API key.
2. In the project folder, copy the example settings file:
   ```powershell
   Copy-Item .env.example .env
   ```
3. Open `.env` and paste your key after `Ai__Key=`. Git ignores this file, so the key stays on your computer.
4. Start the application again with `scripts\dev.ps1` and sign in as a doctor.

Only use it with invented patients: see [Docs/COMPLIANCE.md](Docs/COMPLIANCE.md).

## Demo logins

Password for all: `Clinic-Demo-2026`

| Role | Email |
|---|---|
| Administrator | `admin@clinic.example` |
| Doctor | `doctor@clinic.example`, `doctor2@clinic.example` |
| Nurse | `nurse@clinic.example` |
| Reception | `reception@clinic.example` |
| Billing | `billing@clinic.example` |
| Patient | `patient@clinic.example` |

An administrator must connect an authenticator app at the first sign-in. These accounts and this password are for development. A hosted demo gets a password of its own: see [Docs/Hosting.md](Docs/Hosting.md).

## How it is built

C# on .NET 10 (ASP.NET Core, EF Core) with PostgreSQL 18. The screens are React and TypeScript with the Astryx components. The server holds every rule and permission, and the screens only show the result.

| Folder | Holds |
|---|---|
| `src/Clinic.Domain` | Entities and rules |
| `src/Clinic.Web` | The server: one folder for each feature, the database and security |
| `web` | The screens |
| `tests/Clinic.Tests` | Rules, permissions and database tests |
| `tests/Clinic.E2E` | Tests in a real browser |
| `Docs` | Requirements, architecture, rules, design and decisions |

Start with [Docs/Architecture.md](Docs/Architecture.md).

## Tests

The database must be running (`scripts\db-start.ps1`). Each test run makes its own databases and removes them.

```powershell
dotnet run --project tests/Clinic.Tests

npm --prefix web run typecheck
npm --prefix web run lint
npm --prefix web run build
dotnet run --project tests/Clinic.E2E
```

The browser tests need the screens built first and use Microsoft Edge. Set `CLINIC_BROWSER` to `chrome` to use Chrome.

## The first version

This replaces a WinForms student project. Its last state is in the Git history, and [Docs/AUDIT.md](Docs/AUDIT.md) records what was kept and what was not.
