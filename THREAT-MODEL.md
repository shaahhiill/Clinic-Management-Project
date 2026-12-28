# Threat model: Clinic
<!-- threat-model-format: 1 -->

Draft of 28 December 2026, written from the code and `Docs/`, and updated after the security audit of the same day. Statements marked (assumed) need the project owner to confirm them.

## System
A clinic management system for one organisation with several sites. One ASP.NET Core application (`src/`) serves a JSON API and
the built React screens (`web/`) from one origin, with one PostgreSQL database. It will be reached from the internet, behind the
TLS proxy of a hosting provider (assumed). One organisation uses each installation, so there are no tenants; sites divide staff
inside it. Two background jobs run in the same process: account emails and patient messages.
Does not ship: `tests/`, `scripts/`, `Docs/`. `src/Clinic.Web/Data/DemoSeed.cs` ships in the program, but refuses to add its
accounts outside development and tests. A public demo with invented patients can be turned on by the operator with `Demo:Enabled`.

## Principals
- P1 Anyone on the internet, not signed in: a remote party. Controls: request bodies, headers and addresses of the sign-in, password reset and session endpoints. Trusted for: nothing.
- P2 Another website open in a user's browser. Controls: cross-site requests and links. Trusted for: nothing.
- P3 Patient with a login. Controls: identifiers and headers sent to every endpoint. Trusted for: reading their own record, in `/api/portal/` only.
- P4 Receptionist or billing clerk. Controls: patient details, uploads, bookings, invoice text, identifiers of other sites. Trusted for: non-clinical parts of any record, and operations at their own sites.
- P5 Nurse or doctor. Controls: clinical text, uploads, bookings, orders, reasons for emergency access. Trusted for: records of patients in their care, at the times that `Docs/Rules.md` gives.
- P6 Administrator, signed in with an authenticator app. Controls: accounts, sites and settings. Trusted for: managing the organisation. Not trusted for: clinical information, or changing the audit log.
- P7 Someone at an unlocked computer, or holding a stolen session cookie or an old email link. Controls: one session or one link. Trusted for: nothing beyond it.
- P8 Operator who holds the database owner's password and the server. Trusted for: everything.

## Assets
- A1 Patient records: clinical notes, results, medicines, allergies, contact details. Loss harms patients and breaks the law.
- A2 Correctness of clinical data. A silent change to a note, allergy or result can injure someone.
- A3 Staff and patient accounts, sessions, authenticator secrets and reset links. Each opens A1.
- A4 The audit log: who saw or changed what. Without it, misuse cannot be found.
- A5 Invoices, payments and stock. Loss is money or missing medicine.

## Wanted
- W1 A patient reads or changes anything of another patient. Where: S3, S4. Why: the owner's first requirement.
- W2 A doctor or nurse opens a record outside their care, or keeps access after it should end, without using emergency access. Where: S4, S5. Why: the owner's second requirement.
- W3 A role reaches clinical information or an action that the permission table does not give it. Where: S4, S5, S6, S7. Why: least privilege.
- W4 A session, reset link, invitation, authenticator step or closed account still works after it was ended, used or replaced. Where: S1, S2, S3. Why: it opens A1.
- W5 A patient record is viewed or changed with no audit event, or an audit event, signed note or issued document is changed. Where: S4, S5, S8. Why: A2 and A4.
- W6 Staff of one site read or change the operations of another site. Where: S6, S7. Why: `Docs/Rules.md`, Sites.
- W7 Patient information reaches a URL, an application log, an email or a third party. Where: S1, S4, S7. Why: A1.
- W8 Uploaded or typed content runs as code in another user's browser, spreadsheet or PDF reader. Where: S4, S5, S7, S9. Why: it takes over a colleague's session. (assumed)

## Not wanted
- N1 The gaps already listed under "Needs technical work before live use" in `Docs/COMPLIANCE.md`, when the finding adds nothing to that entry. Reason: known and tracked. Source: `Docs/COMPLIANCE.md`.
- N2 Allergies visible to administrators and billing in the patient banner. Reason: decided. Source: `Docs/Rules.md`, Permissions.
- N3 Invented medicines, interactions, lab tests and ranges that are clinically wrong. Reason: labelled sample data behind a replaceable interface. Source: `Docs/Rules.md`, Clinical safety.
- N4 The passwords of the demo accounts. Reason: published on purpose, and the accounts exist only in development databases. Source: `README.md`.

## Validation
- V1 A finding names the principal, the request they send, and the path in the code from the endpoint to the data or action.
- V2 An access finding names the check that is missing or wrong in `Security/`, or the query that goes around it.
- V3 Before a finding is closed, a test in `tests/Clinic.Tests` fails without the fix and passes with it. Run `dotnet run --project tests/Clinic.Tests`.
- V4 A denial of service counts if P1 or P3 can cause it with few requests.

## Surfaces
### S1 Sign-in, second step and session
- paths: `src/Clinic.Web/Features/Account/AccountEndpoints.cs`, `src/Clinic.Web/Security/Sessions.cs`, `src/Clinic.Web/Security/SessionAuthentication.cs`, `src/Clinic.Web/Security/CurrentUser.cs`, `src/Clinic.Web/Security/Attempts.cs`, `src/Clinic.Web/Features/Account/Demo.cs`, `src/Clinic.Domain/Access/UserSession.cs`, `web/src/app/session.ts`
- reached by: P1, P2, P3, P4, P5, P6, P7
- input: email, password, authenticator and recovery codes, the session cookie, the known-browser cookie, the background-request header
- invariants:
  - I1 The cookie holds a random 256-bit value, and the database holds only its hash. Enforced: `src/Clinic.Web/Security/Sessions.cs` `Start`.
  - I2 A session is refused when it is revoked, idle too long, too old, or its user is not active. Enforced: `src/Clinic.Web/Security/Sessions.cs` `FindAsync`.
  - I3 A session that still needs a code or an authenticator app reaches no endpoint that needs a permission. Enforced: `src/Clinic.Web/Security/Authorization.cs` `AccessHandler`.
  - I4 A session works only while the user's security stamp is the one it began with, so a new password, email, role or authenticator ends every older session, even one made at the same moment. Enforced: `src/Clinic.Web/Security/Sessions.cs` `FindAsync`.
  - I29 An administrator's session is refused unless the account has an authenticator. Enforced: `src/Clinic.Web/Security/Sessions.cs` `FindAsync`.
  - I30 Every guess is counted before it is checked, in one database step. A stranger's guesses do not lock a browser that the owner has used. Enforced: `src/Clinic.Web/Security/Attempts.cs`.
  - I31 Changing the password, the email or the authenticator from an open session needs the current password, and five wrong ones end the session. Enforced: `src/Clinic.Web/Features/Account/AccountEndpoints.cs` `WithPasswordAsync`.
  - I32 The screen never says that someone is signed out unless the server confirmed it. Enforced: `web/src/app/session.ts` `signOut`.
  - I44 A demo session, which anyone can start where `Demo:Enabled` is set, is never an administrator's and changes nothing. Enforced: `src/Clinic.Web/Features/Account/Demo.cs` `StartAsync`, `UseDemoLimits`.
  - I5 A failed sign-in gives the same answer for an unknown email, a wrong password, a locked and an inactive account. Enforced: `src/Clinic.Web/Features/Account/AccountEndpoints.cs` `SignIn`.
- sinks: creation of an active session

### S2 Password reset and invitations
- paths: `src/Clinic.Web/Features/Account/PasswordResetQueue.cs`, `web/src/features/account/ResetPassword.tsx`, `web/src/features/account/ForgotPassword.tsx`
- reached by: P1, P7
- input: any email address, a user identifier and a reset token
- invariants:
  - I6 The answer to a reset request does not depend on whether the email exists. Enforced: `src/Clinic.Web/Features/Account/PasswordResetQueue.cs` `Request`.
  - I7 The token travels only in the fragment of the link, so no server receives it in an address. Enforced: `src/Clinic.Web/Features/Account/PasswordResetQueue.cs` `SendLinkAsync`.
  - I8 A completed reset ends every session of that user, in the same transaction. Enforced: `src/Clinic.Web/Features/Account/AccountEndpoints.cs` `ResetPassword`.
  - I33 Only the newest link works, at most one is sent in two minutes, and the browser's address and history do not keep it. Enforced: `src/Clinic.Web/Features/Account/PasswordResetQueue.cs` `SendLinkAsync`, `web/src/features/account/ResetPassword.tsx`.
- sinks: change of a password

### S3 Patient portal
- paths: `src/Clinic.Web/Features/Portal/**`, `src/Clinic.Web/Security/PortalDb.cs`, `src/Clinic.Domain/Access/PatientAccount.cs`, `web/src/features/portal/**`
- reached by: P3, P4, P7
- input: the session, invoice identifiers, and the details of an invitation
- invariants:
  - I9 Portal reads use a database user that can only read, with row-level security that finds the patient from the session. Enforced: `src/Clinic.Web/Security/PortalDb.cs` `TellSession`, and `portal_patient()` in `src/Clinic.Web/Data/Migrations/20261227101220_PatientPortal.cs`.
  - I10 A patient session reaches no staff endpoint, and a staff session no portal endpoint. Enforced: `src/Clinic.Domain/Access/PermissionMatrix.cs` `Allows`.
  - I34 An account belongs to the address that was checked in person. Another address in the record closes it, and whoever entered that address cannot invite. Enforced: `src/Clinic.Web/Features/Portal/PatientAccountEndpoints.cs` `CloseIfAddressChangedAsync`, `Invite`.
- sinks: patient data returned as JSON and PDF

### S4 Patient records and access to them
- paths: `src/Clinic.Web/Features/Patients/**`, `src/Clinic.Web/Security/Records.cs`, `src/Clinic.Domain/Access/RecordAccess.cs`, `src/Clinic.Domain/Patients/**`, `web/src/features/patients/**`
- reached by: P3, P4, P5, P6
- input: patient identifiers, search text, details, uploaded files, reasons for emergency access
- invariants:
  - I11 Patient data is read and changed only through `Records`, which applies the rules for who may open a record. Enforced: `src/Clinic.Web/Security/Records.cs` `Visible`, `InCare`.
  - I12 A view is saved to the audit log before the data is returned. Enforced: `src/Clinic.Web/Security/Records.cs` `OpenAsync`, and `AuditViews` in `src/Clinic.Web/Data/ClinicDb.cs` for lists.
  - I35 Nothing that someone starts under emergency access makes their access last longer. Enforced: `src/Clinic.Web/Security/Records.cs` `Open`, `IsLastingAsync`.
  - I36 Giving or ending someone's access to a patient or site names that person in the audit log. Enforced: `src/Clinic.Web/Data/ClinicDb.cs` `AuditChanges`.
  - I37 Changes to allergies are made one at a time for each patient, so the status always matches the list. Enforced: `src/Clinic.Web/Security/Records.cs` `ForChangeAsync` with a lock.
  - I13 A record that does not exist and one that the user may not open give the same answer. Enforced: `src/Clinic.Web/Security/Records.cs` `OpenAsync`.
- sinks: clinical data returned, documents stored and downloaded, access granted

### S5 Clinical work
- paths: `src/Clinic.Web/Features/Visits/**`, `src/Clinic.Web/Features/Medicines/**`, `src/Clinic.Web/Features/Labs/**`, `src/Clinic.Web/Features/Referrals/**`, `src/Clinic.Domain/Visits/**`, `src/Clinic.Domain/Medicines/**`, `src/Clinic.Domain/Labs/**`, `src/Clinic.Domain/Referrals/**`
- reached by: P4, P5
- input: notes, diagnoses, vitals, prescriptions, results, letters, bookings, and identifiers of visits, notes and orders
- invariants:
  - I14 A signed note, its diagnoses and its amendments never change. Enforced: triggers in `src/Clinic.Web/Data/Migrations/20261226183046_Consultations.cs`.
  - I15 A booking made by a doctor or nurse needs a patient who is already in their care, so that booking cannot open a record. Enforced: `src/Clinic.Web/Security/Records.cs` `InCare`. A booking that clinicians made for themselves does not let them make the next one. Enforced: `src/Clinic.Web/Security/Records.cs` `MayBookAsync`.
  - I38 A note cannot be signed while its diagnoses change, or the other way round, and signing covers only the diagnoses that were on the screen. Enforced: `src/Clinic.Web/Features/Visits/ConsultationEndpoints.cs` `Sign`, and triggers in `src/Clinic.Web/Data/Migrations/20261228133539_SecurityAudit.cs`.
  - I39 The safety check and the prescription it allows happen under one lock, and every warning must have been accepted by name. Enforced: `src/Clinic.Web/Features/Medicines/PrescriptionEndpoints.cs` `Issue`.
  - I16 Issued medicines, allergy overrides and repeats never change. Enforced: triggers in `src/Clinic.Web/Data/Migrations/20261226192354_Prescriptions.cs`.
- sinks: clinical records written, medicines prescribed, PDF documents

### S6 Billing and stock
- paths: `src/Clinic.Web/Features/Billing/**`, `src/Clinic.Web/Features/Stock/**`, `src/Clinic.Domain/Billing/**`, `src/Clinic.Domain/Stock/**`
- reached by: P4, P5, P6
- input: invoice lines, amounts, references, stock movements, and identifiers of invoices, sites and batches
- invariants:
  - I17 Issued invoices, payments and credit notes never change. Enforced: triggers in `src/Clinic.Web/Data/Migrations/20261226220731_Billing.cs`.
  - I18 Stock changes only through movements that are never edited. Enforced: triggers in `src/Clinic.Web/Data/Migrations/20261227090603_Stock.cs`.
- sinks: money and stock recorded, PDF invoices

### S7 Organisation, administration and reports
- paths: `src/Clinic.Web/Features/Organisation/**`, `src/Clinic.Web/Features/Administration/**`, `src/Clinic.Web/Features/Reports/**`, `src/Clinic.Web/Security/SiteAccess.cs`, `src/Clinic.Domain/Organisation/**`
- reached by: P4, P5, P6
- input: site identifiers, dates, staff details, roles, settings, and recipients of a report
- invariants:
  - I19 Staff see operations only of active sites that they are assigned to. Enforced: `src/Clinic.Web/Security/SiteAccess.cs` `SitesFor`.
  - I20 Changing a person's role, closing their account or resetting their authenticator ends their sessions. A change of sites applies to their next request. Enforced: `src/Clinic.Web/Features/Organisation/StaffEndpoints.cs` `EndCredentials`.
  - I40 Giving or changing access needs an authenticator code from the last ten minutes. Enforced: `src/Clinic.Web/Security/CurrentUser.cs` `MustConfirm`.
  - I41 Once an account has been used, only its owner can change its email address, and nobody resets their own authenticator. Enforced: `src/Clinic.Web/Features/Organisation/StaffEndpoints.cs` `Edit`, `ResetAuthenticator`.
  - I42 An administrator cannot put a doctor whose account they set up on a care team, or review their own emergency access. Enforced: `src/Clinic.Web/Features/Patients/AccessEndpoints.cs` `AddToCareTeam`, `Review`.
  - I21 Report text that a spreadsheet would run as a formula is made harmless. Enforced: `src/Clinic.Web/Features/Reports/ReportTable.cs`.
- sinks: accounts and roles changed, CSV and PDF files, emailed links

### S8 Database schema and audit log
- paths: `src/Clinic.Web/Data/**`, `src/Clinic.Domain/Access/AuditEvent.cs`
- reached by: P3, P4, P5, P6
- input: values from every other surface
- invariants:
  - I22 Audit events are never changed or deleted by the application. Enforced: trigger and rights in `src/Clinic.Web/Data/Migrations/20261226143503_Foundation.cs`.
  - I23 A change to an audited entity and its audit event are saved in one transaction. Enforced: `src/Clinic.Web/Data/ClinicDb.cs`.
- sinks: SQL

### S9 Request handling and screens
- paths: `src/Clinic.Web/Program.cs`, `src/Clinic.Web/Security/RequestProtection.cs`, `src/Clinic.Web/Security/Authorization.cs`, `src/Clinic.Domain/Access/PermissionMatrix.cs`, `web/src/app/**`, `web/src/api/**`
- reached by: P1, P2, P3, P4, P5, P6
- input: every request, and the `next` address after sign-in
- invariants:
  - I24 A changing request without the `X-Clinic-Request` header is refused, and no CORS policy allows another website to send it. Enforced: `src/Clinic.Web/Security/RequestProtection.cs` `UseRequestProtection`.
  - I25 An endpoint that declares no access rule is refused to everyone. Enforced: `src/Clinic.Web/Program.cs` `SetFallbackPolicy`.
  - I26 After sign-in, only addresses inside the application are followed. Enforced: `web/src/app/App.tsx` `AfterSignIn`.
  - I43 A choice in a request must be one of the defined names. Enforced: `src/Clinic.Web/Program.cs` `JsonStringEnumConverter`.
- sinks: navigation, every endpoint

### S10 Outgoing messages
- paths: `src/Clinic.Web/Messaging/**`, `src/Clinic.Web/Features/Messages/**`, `src/Clinic.Domain/Messages/**`
- reached by: P4, P5
- input: patient email addresses and the kind of message
- invariants:
  - I27 The wording is fixed and holds no clinical information. Enforced: `src/Clinic.Domain/Messages/Message.cs`.
  - I28 Consent, address and appointment are checked again just before sending. Enforced: `src/Clinic.Web/Messaging/Outbox.cs` `WhyNotAsync`.
- sinks: email

## Global invariants
- G1 Every endpoint declares a permission, a session stage, or that it is public, and only the listed ones are public. Enforced: `tests/Clinic.Tests/Access/EndpointTests.cs`.
- G2 API answers are never stored by browsers or proxies. Enforced: `src/Clinic.Web/Security/RequestProtection.cs` `UseRequestProtection`.
- G3 Searches for patients are POST requests, so names do not reach addresses. Enforced: `src/Clinic.Web/Features/Patients/PatientEndpoints.cs`.
