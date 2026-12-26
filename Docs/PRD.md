# Product requirements

## Purpose

Run the daily work of a UK clinic group with several sites, from registering a patient to receiving payment, while keeping every patient record private and every change traceable.

## Users

| User | Needs most |
|---|---|
| Receptionist | Find or register a patient quickly, book without clashes, manage arrivals |
| Doctor | See today's list, understand the patient at a glance, record and sign the visit, prescribe safely |
| Nurse | See who is waiting, record vitals, handle samples and stock |
| Billing officer | Raise invoices, record payments, chase what is owed |
| Administrator | Manage staff, sites, access and settings; review who opened which record |
| Patient | View their own appointments, prescriptions, released results and invoices |

## Goals

1. The full visit works end to end: register, book, check in, consult, prescribe, invoice, pay.
2. Nobody can open a record they are not entitled to.
3. Every view and change of a patient record can be traced to a person and time.
4. Routine work is fast by keyboard and usable on a tablet.
5. C# remains the main language of the codebase.

## Out of scope

- Importing data from the old system
- Patient self-registration, online booking or editing by patients
- Taking card payments. Payments are recorded only.
- Live connections to NHS systems, laboratories, pharmacies or insurers
- Real clinical decision support. Medicine and lab reference data is sample data.
- Any claim of HIPAA, GDPR or NHS compliance

## Requirements by module

The rules behind these are in [Rules.md](Rules.md). A module is accepted when its criteria pass as automated tests.

### Foundation
- Staff sign in with a password, plus an authenticator app where required.
- Sessions end after inactivity, with a warning first, and can be revoked.
- **Accepted when:** an endpoint without a declared permission fails the build, and an audit event cannot be changed or deleted even by direct SQL as the application's database user.

### Sites, staff, rooms, rotas
- Manage sites, rooms, staff profiles, specialties, site assignments, shifts and absences.
- **Accepted when:** a clinician with no shift, or who is absent, is not offered as available, and overlapping shifts for one person are refused.

### Patients
- Register, search, edit and deactivate patients. Warn about likely duplicates before saving.
- Record allergies, "no known allergies", medical history and documents.
- Assign a doctor and cover, and request emergency access.
- **Accepted when:** an unrelated doctor cannot reach any part of a record by any route, and every view appears in the audit log.

### Appointments
- Day and week calendar per clinician, with a list view that offers the same actions.
- Book, reschedule, cancel with a reason, check in, mark as did not attend, and manage a waiting queue.
- **Accepted when:** two simultaneous bookings for one clinician or room result in exactly one success and one clear message.

### Consultations
- Record vitals, structured notes, diagnoses and a treatment plan. Save drafts, sign, and amend.
- Show the patient's timeline.
- **Accepted when:** a signed note cannot be altered, and an amendment shows its author, time, reason and the original text.

### Prescriptions
- Prescribe with allergy and sample interaction warnings, set up repeats, cancel, and print.
- **Accepted when:** a matching allergy blocks issue until the doctor records a reason, and that reason is stored and audited.

### Billing
- Maintain services and prices, raise invoices, record full or partial payments, issue credit notes, list what is owed.
- **Accepted when:** an issued invoice cannot be edited, and totals are exact to the penny.

### Labs
- Order tests, record collection and results, flag values outside the reference range, review, and release to the patient.
- **Accepted when:** a flag is shown with text as well as colour, and an unreleased result never reaches the portal.

### Referrals, follow-ups, messages
- Track referrals and follow-up reminders. Keep a message log with a truthful delivery status.
- **Accepted when:** an overdue follow-up appears on the responsible person's dashboard, and an unsent message is never shown as sent.

### Pharmacy stock
- Record batches, receipts, issues and adjustments. Alert on low stock and approaching expiry.
- **Accepted when:** stock cannot go below zero, an expired batch cannot be issued, and every movement has a person and reason.

### Reports
- Appointments, doctor schedules, attendance, activity, income, outstanding balances and stock. Export to CSV and PDF, and send a link to a staff account.
- **Accepted when:** each role sees only its permitted reports and sites, and exported CSV cannot run formulas.

### Patient portal
- Staff invite a patient after checking identity in person. The patient views their own information.
- **Accepted when:** a patient using another patient's IDs receives "not found" from every endpoint, and the database also refuses.

### Settings, audit viewer, search
- Edit organisation settings. Search and filter the audit log. Review emergency access.
- Open search with Ctrl/Cmd+K and move to any permitted record or action.
- **Accepted when:** search never reveals anything the user could not open or identify elsewhere.

### Dashboards
- Each role starts on the work that needs attention now, as lists that lead to action.
- **Accepted when:** every figure and row comes from live data and opens the matching record or list.

### Landing page
- A public page that explains the product and leads to sign-in, with one Hairline figure.
- **Accepted when:** it makes no compliance, customer or performance claim that is not true.

## Quality targets

| Area | Target |
|---|---|
| Accessibility | WCAG 2.2 AA. No axe violations, and the core journey completed by keyboard only. |
| Speed | Common lists respond in under 300 ms on the development machine with the seeded data |
| Screen sizes | Desktop and tablet for everything. Phone for sign-in, patient search, today's list, check-in, booking and the portal. |
| Browsers | Current Chrome, Edge, Firefox and Safari. Automated tests run in Chromium. |
