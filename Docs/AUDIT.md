# Audit of the legacy application

Audited at commit `000d031` on `master`. Every tracked source file was read, and the Git history was searched for secrets and patient data. The application was not run: this machine has no .NET SDK, Visual Studio or MySQL. Findings come from reading the code.

Paths are relative to `Clinic Management Project/`.

## What it does

A Windows desktop program for one clinic. After signing in, a menu opens separate windows:

| Window | Purpose |
|---|---|
| Patients | List, add, edit and delete patients |
| Doctors | List, add, edit and delete doctors with a specialty and schedule |
| Appointments | Book, edit and cancel appointments |
| Prescriptions | Write free-text prescriptions against an appointment and save one as a text file |
| Patient history | List a patient's appointments with their prescriptions |
| Notifications | Record a recipient and message |
| Reports | List appointments or doctor schedules, then export and email them |

## Stack

- C#, WinForms, .NET Framework 4.7.2
- MySQL through `MySql.Data` 9.3, with SQL written inside each form
- No tests, no automated build, no README, no database script
- About 4,300 lines, a large part of it generated form layout

## Data model

No schema file exists. This is what the forms' SQL expects:

| Table | Columns |
|---|---|
| `patients` | `id`, `name`, `date_of_birth`, `gender`, `address`, `phone` |
| `doctors` | `id`, `name`, `specialty`, `schedule` (free text) |
| `appointments` | `id`, `patient_id`, `doctor_id`, `appointment_date`, `status` |
| `prescriptions` | `id`, `appointment_id`, `details` (free text) |
| `notifications` | `id`, `recipient`, `message`, `sendDate` |

The unused data classes expect a different shape, including `FirstName`, `LastName`, `MedicalHistory`, `dateIssued` and a `users` table.

## Security problems

| # | Severity | Finding | Where |
|---|---|---|---|
| S1 | Critical | A contributor's Gmail address and what appears to be its password are in the source. They have been in history since `1077e97` (15 June 2025) and are on GitHub. | `GUI/FormReports.cs:123,132` |
| S2 | Critical | Sign-in accepts one hardcoded pair, `admin` / `admin`. | `GUI/FormLogin.cs:30` |
| S3 | Critical | No roles or permission checks. Anyone signed in can read and delete everything. | All forms |
| S4 | High | The database login code compares plaintext passwords. It is never called. | `Data DB/UserDb.cs:19` |
| S5 | High | The database connection uses `root` with an empty password. | `DBHelper/DatabaseConnection.cs:13` |
| S6 | High | Patients, doctors and prescriptions can be permanently deleted with one click and no confirmation. | `FormPatient.cs:113`, `FormDoctor.cs:92`, `FormPrescription.cs:124` |
| S7 | High | Prescriptions can be overwritten with no record of the earlier text. | `FormPrescription.cs:95` |
| S8 | High | No audit log. Nobody can tell who viewed or changed a record. | Whole application |
| S9 | Medium | No input validation except for blank notifications. Blank names and future dates of birth are accepted. | All forms |
| S10 | Medium | Raw database errors are shown to users. | All forms |
| S11 | Medium | Exported CSV can run formulas when opened in a spreadsheet. | `FormReports.cs:110` |

SQL values are passed as parameters throughout, so no SQL injection was found.

**S1 needs action outside this repo.** The account owner must change the password and check recent account activity. Removing the line does not undo the exposure. Rewriting history is not recommended, because the secret must be treated as known and a rewrite breaks every existing clone.

**Patient data:** none found in the files or history.

## Bugs

| # | Finding | Where |
|---|---|---|
| B1 | All five buttons on the Patients window are disconnected, so patients cannot be added, edited or deleted. | `FormPatient.Designer.cs:93-113` |
| B2 | Selecting a row never fills the form. "Edit" therefore overwrites the record with whatever is in the fields, usually blanks. | Patients, Doctors, Appointments, Prescriptions |
| B3 | Double booking is allowed, as are appointments in the past. | `FormAppointment.cs:98` |
| B4 | Four connection strings disagree on the database, and one targets SQL Server instead of MySQL. | `DatabaseConnection.cs:13`, `DatabaseConfig.cs:11`, `appsettings.json`, `Domain/Patient.cs:25` |
| B5 | Data classes and forms use different column names, so `PatientDB` and `UpdateDoctor` would fail against the forms' tables. | `Data DB/PatientDB.cs`, `Data DB/DoctorDB.cs:55` |
| B6 | `RescheduleAppointment` would set the patient and doctor to 0 and clear the status. | `Services/AppointmentManager.cs:24` |
| B7 | "Send notification" sends nothing. It saves a row and reports success. | `FormNotification.cs:34-40` |
| B8 | Past notifications do not appear until a new one is sent. | `FormNotification.cs:17` |
| B9 | "Email report" always sends to `recipient@example.com`. | `FormReports.cs:124` |
| B10 | CSV export breaks when a value contains a comma, quote or line break. | `FormReports.cs:104-115` |
| B11 | Prescriptions are chosen by appointment number only, with no patient name shown. This is a wrong-patient risk. | `FormPrescription.cs:52-58` |
| B12 | The data classes hide every error by returning `false`. | `Data DB/*.cs` |

## Dead code

- Every class in `Services/` and `Data DB/`. The forms run their own SQL instead.
- `Models/Person.cs` (not part of the build), `TestConnectionSQL.cs`, `DatabaseConfig.cs` and `appsettings.json`
- `Patient.RegisterPatient`, and the empty `Login` and `Logout` methods on `User`
- Seven empty event handlers in `FormAppointment.cs:193-226`

## Behaviour worth keeping

| Legacy behaviour | In the rebuild |
|---|---|
| New appointments start as Scheduled | Same, with later statuses added |
| Cancelling keeps the appointment | Same, plus a reason |
| A prescription belongs to an appointment | Linked through the consultation |
| Patient history joins visits and prescriptions | Patient timeline |
| Doctors have a specialty and schedule | Staff profile and structured rota |
| Prescription download | Printable PDF |
| Appointment and doctor schedule reports, CSV export | Reports module |
| Notification log | Messages, with a truthful delivery status |
| Emailing a report | "Send report", which emails a sign-in link to a staff account |

## Conclusion

No code is worth carrying over. The behaviour above is the useful part, and it is rebuilt in modern C#. See [PLAN.md](PLAN.md).
