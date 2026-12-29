# Architecture

## Overview

```
Browser (React + Astryx)
      |  HTTPS, same origin, cookie session
ASP.NET Core application (C#)
  |- Permission check      may this role do this?
  |- Record access filter  may this person see this patient?
  |- Feature code          validation and rules
  |- Audit                 same transaction as the change
      |
PostgreSQL 18  (constraints, append-only triggers, row-level security)
```

One application, one database. Modules are folders, not services: a clinic group does not need the cost of running several.

## Stack

| Layer | Choice | Reason |
|---|---|---|
| Runtime | .NET 10 LTS | Supported until November 2028. .NET 11 is a short-term release. |
| Web | ASP.NET Core minimal APIs | Part of the platform |
| Data | EF Core 10, Npgsql | Schema and migrations in C# |
| Database | PostgreSQL 18 | Exclusion constraints and row-level security |
| Accounts | ASP.NET Core Identity | Tested password hashing, lockout and authenticator support |
| Validation | Built-in .NET validation | No extra library needed |
| PDF | QuestPDF | C# documents. Free only below a revenue limit, so check the licence before commercial use. |
| Email | MailKit | Used only when a mail server is configured |
| Background work | .NET hosted service | `Outbox` adds reminders and sends messages that wait in the database. No separate queue needed. |
| AI | Groq, over plain HTTP | Optional and free. Any service that speaks the OpenAI format works through `Ai:Url`, such as Ollama on the clinic's own computer. |
| Screens | React 19, TypeScript 5.9 strict, Vite | Astryx requires React 19. The API type generator supports TypeScript 5 only. |
| Components | Astryx | See [Design.md](Design.md) |
| Tests | xUnit, Playwright for .NET, axe | Tests stay in C# |

## Folders

```
Clinic.sln
src/
  Clinic.Domain/       Entities and pure rules. No framework dependencies.
  Clinic.Web/          The application
    Features/<Module>/ Endpoints, requests, validation and queries
    Data/              DbContext, configuration, migrations, seed
    Security/          Permissions, record access, sessions, audit
web/
  src/app/             Shell, routing, session, shared states
  src/features/        One folder per module
  src/landing/         Public page
  src/api/             Types generated from the C# API. Never edited by hand.
tests/
  Clinic.Tests/        Rules, permissions, database
  Clinic.E2E/          Browser journeys, accessibility
scripts/               Local setup and start
Docs/
```

Interfaces exist only where something must be replaceable: `IMedicationSafetyProvider` and `IMessageSender`.

## Request path

1. The session cookie is checked against `UserSession`. Expired or revoked sessions are refused.
2. The endpoint's declared permission is checked. An endpoint with none is refused, and a test fails the build.
3. Input is validated. Problems are returned per field in the standard problem-details format.
4. Patient data is always queried through one class, `Security/Records.cs`, which logs the view and applies the record rules in [Rules.md](Rules.md#who-can-open-a-patient-record).
5. The change and its audit event are saved in one transaction. For a view, the audit event is saved before the data is returned.

Records that do not exist and records the user may not open both return 404.

## API conventions

- Staff endpoints are under `/api/`, and patient endpoints under `/api/portal/`. A patient session cannot call the first, and a staff session cannot call the second.
- URLs contain random IDs only. Patient searches are POST requests, so names do not reach URLs or access logs.
- Lists are paged on the server.
- Lists inside a request are declared as `IReadOnlyList<T>`, never `T[]`. .NET skips the rules of a type it only finds inside an array, without a warning. A test guards this.
- A field left out of a request is an error. It never becomes a default value.
- Edits send the row version they were based on. If someone else saved first, the user is told and nothing is overwritten.
- A decision that depends on several rows locks one row first: the patient for allergies, prescriptions and stock given, and the consultation for notes and diagnoses. `ClinicDb.LockPatientAsync` and `LockConsultationAsync` do this.
- Choices such as a severity are sent by name. Numbers are refused.
- An answer of 403 with `needsCode` means that the server wants a code from the authenticator app first. `SaveError` asks for it and sends the change again.
- Payments, prescription issue and stock movements carry a client-generated key, so a repeated click does not repeat the action.

## Database

UUID keys. Times are stored in UTC and shown in Europe/London. Rota shifts store local date and time, so they stay correct when the clocks change. Money is `numeric(12,2)` in GBP.

### Organisation
| Table | Key contents |
|---|---|
| `Site` | Name, address, phone, active |
| `Room` | Site, name, type, active |
| `StaffSite` | Staff member and site |
| `RotaShift` | Staff member, site, room, date, start, end |
| `StaffAbsence` | Staff member, first and last day, type. Only rota managers see the type. |
| `Settings` | One row with a column for each choice, so that each has a type and limits |

### Access
| Table | Key contents |
|---|---|
| Identity tables | Users with name, role, job title, specialty and registration number; authenticator keys, recovery codes; the hash of the newest password link; separate counts of wrong passwords and codes; and which administrator gave the access |
| `UserSession` | User, created, last active, revoked, the user's security stamp when it began, when a code was last entered, and whether it is a read-only demo |
| `KnownDevice` | A browser that a person has signed in with, by the hash of its cookie, and its own count of wrong passwords |
| `PatientAccount` | One login linked to one patient, how identity was checked, invited by, closed when and by whom |
| `CareAssignment` | Patient, doctor, type (assigned or cover), start, end |
| `EmergencyAccess` | Patient, staff member, reason, granted, expires, reviewed by, outcome |
| `AuditEvent` | Time, user, role, session, action, record type, record ID, patient ID, fields changed, and the member of staff whose access it changed |

### Patients
| Table | Key contents |
|---|---|
| `Patient` | Clinic ID, optional NHS number, name, date of birth, sex, contact, address, next of kin, allergy status, active |
| `Allergy` | Substance, reaction, severity, recorded by, and who ended it and why. Never edited. |
| `MedicalHistoryEntry` | Condition, onset, status, notes, who recorded it and who last changed it |
| `HistoryRevision` | What an entry said before each change, by whom and when. Append-only |
| `PatientDocument` | Category (clinical or administrative), file name, type, size, checksum, content |

### Visits
| Table | Key contents |
|---|---|
| `Appointment` | Patient, clinician, site, room, start, end, type, status, reason, reason for booking outside the rota, who last chose the clinician and time |
| `AppointmentStatusChange` | From, to, by, at, reason |
| `Consultation` | Appointment, patient, clinician, started, completed |
| `VitalSet` | Patient, appointment, blood pressure, pulse, temperature, breathing rate, oxygen, weight, height, taken by, and who withdrew it and why |
| `ClinicalNote` | Consultation, author, type, history, examination, assessment, plan, advice, signed at |
| `NoteAmendment` | Note, text, reason, author, time |
| `Diagnosis` | Consultation, description, optional code, certainty |

### Medicines and stock
| Table | Key contents |
|---|---|
| `Medication` | Name, form, strength, allergy groups, sample-data flag |
| `Prescription` | Patient, prescriber, consultation, issued, repeats allowed, review date, and who cancelled it and why |
| `PrescriptionItem` | Medication, its name as issued, dose, frequency, route, duration, quantity, instructions |
| `RepeatIssue` | Prescription, issue number, issued by, date |
| `AllergyOverride` | Prescription item, allergy, reason, doctor, time |
| `StockItem` | Site, medication, unit counted in, when to reorder. One for each medicine at each site |
| `StockBatch` | Stock item, batch number, expiry, quantity. The database checks that the quantity is the sum of its movements |
| `StockMovement` | Batch, type, change, balance, reason, prescription if given to a patient, by, at. Append-only |

### Billing
| Table | Key contents |
|---|---|
| `Service` | Code, name, price, VAT rate, active |
| `Invoice` | Number, patient, site, appointment, issued, due, total, VAT, paid, credited. The status is calculated. |
| `InvoiceLine` | Description, quantity, unit price and VAT, copied when issued |
| `Payment` | Invoice, amount, payment or refund, method, reference, reason, date, recorded by |
| `CreditNote` | Number, invoice, amount, VAT, reason, issued by |
| `NoCharge` | Appointment that will not be invoiced, reason, by, at |

### Follow-up
| Table | Key contents |
|---|---|
| `LabTest` | Name, unit, reference low and high, sample-data flag |
| `LabOrder` | Patient, site, consultation, reviewing doctor, priority, reason, status. Only the status can change. |
| `LabOrderItem` | Order, test, and the test's name as ordered. Append-only |
| `LabResult` | Order item, number, value or words, unit and range used, correction reason, who and when. Append-only |
| `LabStep` | Order, step, who, when, note. Append-only |
| `Referral` | Patient, site, author, specialty, destination, urgency, letter, status, appointment date. The letter is locked |
| `ReferralStep` | Referral, step, who, when, note. Append-only |
| `FollowUp` | Patient, site, reason, due date, responsible person, status, outcome |
| `Message` | Patient, site, kind, recipient, subject, body, status, attempts, problem, and the appointment it reminds about. The words are locked |

### Protection inside the database

| Rule | Mechanism |
|---|---|
| No overlapping appointments for a clinician or a room | Exclusion constraints covering active statuses |
| No overlapping shifts for one person | Exclusion constraint |
| Audit events cannot be changed or deleted | Trigger, plus no update or delete right for the application |
| Signed notes, their diagnoses and amendments cannot be changed | Triggers, which also stop the schema owner. Signing a note and changing a diagnosis wait for the same row, so neither can slip past the other |
| Issued medicines, allergy overrides and repeats cannot be changed | Trigger, plus no update or delete right |
| Issued invoices and their lines cannot be changed, apart from the paid and credited totals | Triggers |
| Payments and credit notes cannot be changed | Trigger, plus no update or delete right |
| Paid and credited never exceed the total | Check constraint |
| One live invoice for each visit | Partial unique index |
| Stock never below zero, payments above zero | Check constraints |
| Records with dependants cannot be deleted | Restricting foreign keys |
| A patient login reaches only its own rows | Row-level security |

Three database users separate the risks: one owns the schema and runs migrations, one serves staff requests, and one serves patient requests under row-level security.

The portal's user can only read, and only the tables and columns named in the `PatientPortal` migration. The application tells the database which session is asking, never which patient. The function `portal_patient()` finds the patient from the session, so a mistake in the application cannot show someone else's record. A new table starts with no portal access.

Uploaded documents are stored in PostgreSQL, limited to 10 MB each. This keeps them under the same backup and access rules. Move them to object storage if total size becomes a problem.

## Sign-in and sessions

- Cookie is HttpOnly, Secure and SameSite, and holds only a session reference
- 15 minutes idle with a warning, 12 hours maximum. Screens that refresh themselves send `X-Clinic-Background`, which does not count as activity.
- Every session carries the user's security stamp from when it began. Changing the password, email, role or authenticator changes the stamp, so older sessions stop at their next request, even one that was being made at that moment.
- A demo session (`Features/Account/Demo.cs`) is refused by every endpoint that is not a GET, unless the endpoint is marked `AllowsDemo()`. Only patient search, the prescribing check, the AI summary, the AI message draft, keep-alive and sign-out are.
- Wrong passwords and codes are counted in one database step before they are checked, so guesses sent together cannot outrun the limit. See `Security/Attempts.cs`.
- Security changes and the end of old sessions are saved in one transaction, and a caller who hangs up does not stop it.
- Password links are random, kept only as a hash, and valid for one hour. They do not depend on keys in the server, so they survive a restart.
- Rate limits on sign-in and password reset, for each address, or each /64 of IPv6
- Cross-site request protection on every change, and a strict content security policy
- Session data, clinical text and patient names are never written to application logs

## AI

`Features/Ai` holds all of it. `AiEndpoints` builds each question and checks each answer, `AiText` holds the checks, and `Assistant` makes the call.

- The key stays on the server. The browser never talks to the AI service.
- The AI is treated as a stranger: it must answer in a fixed JSON form, and code checks what it says. The rules are in [Rules.md](Rules.md#ai-helpers).
- If the first model has used up its free allowance or fails, a second one is asked. After that the user is told, and nothing else is affected.
- The same question gets a remembered answer for 6 hours, in memory only. Access is checked and logged before that.

| Setting | Starts at |
|---|---|
| `Ai:Key` | Empty, which turns the AI off |
| `Ai:Url` | Groq |
| `Ai:Models` | `openai/gpt-oss-120b`, then `openai/gpt-oss-20b` |
| `Ai:RequestsPerDay` | 20 for each person |

## Local development

The .NET 10 SDK and PostgreSQL 18 are installed for the current Windows user, outside the repo, with no administrator rights or Docker. `scripts/setup.ps1` prepares the database once. `scripts/dev.ps1` starts the database, the application and the screens (`-Seed` adds the demo data). Secrets come from .NET user secrets or environment variables, never from tracked files.

## Hosting

[Hosting.md](Hosting.md) describes the free demonstration on Render and Neon.

## Decisions

Reasons and dates are in [Memory.md](Memory.md#decisions).
