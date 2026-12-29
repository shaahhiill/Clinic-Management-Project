# Rules

Business, access, safety and coding rules. The rules marked **Proposed** are software defaults that a real clinic must review. They are not clinical guidance.

## Permissions

F = full, W = create and update, R = read, – = none

| Area | Admin | Doctor | Nurse | Reception | Billing |
|---|---|---|---|---|---|
| Demographics | R | W | W | W | R |
| Allergies | – | W | W | R | – |
| History, clinical documents | – | W | W | – | – |
| Administrative documents | – | R | R | W | R |
| Appointments, queue | R | W | W | F | R |
| Vitals | – | W | W | – | – |
| Notes, diagnoses, plans | – | W, sign, amend own | R; own nursing notes | – | – |
| Prescriptions | – | F | R | – | – |
| Lab orders and results | – | F | W, no sign-off | – | – |
| Referrals, follow-ups | – | F | W | R (dates only) | – |
| Invoices, payments | R | – | – | R; take payment | F |
| Service prices | F | – | – | – | W |
| Pharmacy stock | R | R | W | – | – |
| Staff, rooms, rotas | F | R | R | R | – |
| Assigned doctor and cover | F | R | R | W | – |
| Patient portal invitations | – | – | – | W | – |
| Messages | R | W | W | W | W |
| AI helpers | – | Use | – | – | – |
| Reports | Operational, financial | Own clinical | Own site clinical | Appointments | Financial |
| Settings, users, audit log | F | – | – | – | – |

The patient banner (name, date of birth, IDs, allergies) appears on every patient screen for every role. Admin and billing therefore see allergies there, and no other clinical information. **Proposed**

**Patients** can only read: their own details, allergies, appointments, prescriptions, invoices and released results. They cannot see clinical notes. Corrections go through reception.

A person has one role. Someone who does two jobs needs a decision from the administrator about which role applies.

## Who can open a patient record

Permissions say what a role may do. These rules say to whom, and both must pass.

| Who | Which records |
|---|---|
| Patient | Only the one linked to their login |
| Doctor | Patients they are assigned to, are named cover for, or are booked to see. A booking gives access from 7 days before to 30 days after the visit. **Proposed** |
| Nurse | Patients with a visit today or an open task at a site the nurse is assigned to. **Proposed** |
| Reception, billing | Non-clinical parts of any record |
| Admin | Demographics of any record |

1. **Emergency access:** a doctor or nurse can open another record by entering a reason. Access lasts 4 hours, is logged, is visible on the record and waits for an administrator's review. Nobody reviews their own. **Proposed**
   Nothing started during emergency access makes it last longer: not a note, a lab order, a result or a closed follow-up.
2. A cancelled booking gives no access.
3. A clinician who creates a record is asked to name the assigned doctor. Creating it gives no lasting access.
4. Search results for a record the user cannot open show only name, date of birth and clinic ID, enough to identify the person and request access.
5. A blocked record returns "not found" from a direct link.
6. The rules apply equally to search, lists, exports, documents, the timeline and PDFs.

## Sites

- A patient has one record across the organisation.
- Appointments, rooms, shifts, stock and invoices belong to one site.
- Staff see operational data only for their assigned sites. Administrators see all sites.

## Business rules

### Patients
- Required: first name, last name, date of birth, sex, and one way to make contact.
- Date of birth cannot be in the future.
- The NHS number is optional. If given, it must be unique, have 10 digits and pass its check digit.
- Before saving, likely duplicates are shown, based on NHS number, or similar name with the same date of birth or phone. Staff may continue after confirming, and this is logged.
- A change to a condition in the medical history keeps the earlier text, with who wrote it and when.
- A document is stored under the ending of what it really is, whatever the uploaded file was called.
- Allergy status is one of: not recorded, no known allergies, or a list. "Not recorded" is always shown and is never presented as "none".
- Patients are deactivated, never deleted.

### Appointments
- Status changes allowed:

```
Scheduled -> Arrived -> In consultation -> Completed
Scheduled -> Cancelled
Scheduled -> Did not attend
Arrived   -> Cancelled (left before being seen)
```

- A clinician or a room can have only one active appointment at a time, across all sites.
- New appointments cannot start in the past and must fit the clinician's shift. Reception may book outside a shift with a reason. **Proposed**
- Cancelling requires a reason and keeps the record.
- Doctors and nurses can book, move or cancel only for patients already in their care. Emergency access does not count. Otherwise a booking would be a way to open any record. Reception can book anyone. **Proposed**
- A clinician whose only link to a patient is a booking they made or moved themselves cannot book again. Reception, or an assigned doctor, can. Otherwise clinicians could keep a record open for ever on their own. **Proposed**
- Nobody can be booked with a clinician who is away. An absence added later leaves existing bookings in place and marks them for moving.
- A shift with bookings cannot be removed until they are moved or cancelled.
- Everyone at a site can see who is booked and when. The reason for the visit is shown only to reception and to clinicians who can open the record.

### Consultations and notes
- A consultation starts from an arrived appointment. The clinician who is booked can start it, or any doctor who may open the record. **Proposed**
- Only the person who started a consultation can finish it. It needs at least one signed note and no unsigned ones.
- Notes are draft, then signed. Only the author can sign or amend.
- Each person writes one note per visit. Drafts save by themselves and are shown to others as "Draft, not signed".
- Diagnoses belong to the medical note and lock with it when it is signed. Signing is refused if they changed since the author last saw them.
- A diagnosis can be removed only by the person who recorded it or the person who runs the visit.
- A note can be signed or amended only in the kind of role it was written in. A person's role cannot change while they have unsigned notes.
- An unsigned note keeps the record open to its author until it is signed, even after other access ends. One started under emergency access does not. **Proposed**
- A signed note never changes. An amendment is added with its author, time and reason, and the original stays visible.
- A consultation cannot be completed while its note is unsigned.
- Vitals outside a possible range are refused as typing errors. No clinical interpretation is given.
- Vitals are never edited. A wrong set is withdrawn with a reason and stays visible, crossed out.

### Prescriptions
- Only a doctor can prescribe.
- If the allergy status is "not recorded", it must be recorded before issue.
- A medicine matching a recorded allergy cannot be issued until the doctor enters a reason.
- An issued prescription cannot be edited. It is cancelled and replaced.
- Repeats stop at the allowed number or the review date, whichever comes first. At most 12 repeats. **Proposed**
- Every repeat checks allergies again. If an allergy was added since, the repeat is refused.
- Interaction warnings must be read and accepted before issue, and accepting is logged. A warning that appeared after the doctor accepted the others must be read too.
- "No match found" never means "safe". The screen names the source of the check and any recorded allergy the check does not cover.
- The sample medicines are invented names, so that no warning can be mistaken for real advice.

### Billing
- An invoice is draft, not paid, part paid, paid, credited or refund due. The status is worked out from the money, never set by hand.
- A draft shows today's prices. They are copied to the invoice when it is issued, and later price changes do not affect it. If a price changed after the draft was opened, issuing stops until the new total has been seen.
- Numbers are given on issue, in order and without gaps.
- Payment is due 30 days after issue. **Proposed**
- Issued invoices are corrected by credit note, not edited. Drafts can be edited or deleted.
- A payment cannot be more than the balance, and a refund cannot be more than what was paid.
- Payments are never edited. One recorded by mistake is reversed with a refund and a reason.
- Reception can record payments. Only billing can issue invoices, credit notes and refunds.
- A finished visit stays on the list to invoice until it has an invoice or is marked "do not charge" with a reason. It can have only one live invoice.
- VAT rate is set per service. The system does not decide whether a service is exempt. VAT is rounded to the penny on each line.
- Card numbers are never stored. A payment reference that looks like one is refused.
- Staff see invoices from the sites they work at. Debts at a closed site stay visible to its staff.

### Labs
- Order steps: ordered, collected, resulted, reviewed, released. An order can be cancelled with a reason until its first result is in.
- Every order names the doctor who will review it. Any other doctor who may open the record can review it too.
- Results can arrive in parts. An order is ready to review when every test has one.
- A number is flagged low or high against the range stored with that result. The ends of the range count as inside it.
- A result in words, or without a range, is never flagged and is never described as in range. If there is no number, the reason is entered in words.
- Results are never edited. A correction needs a reason, and the original stays visible, crossed out.
- A corrected order must be reviewed again. If it had been released, the patient cannot see it until it is released again.
- Only a doctor can review and release. Patients see released results only. The comment made at review is for staff, and the message written at release is for the patient.
- An order can be placed only if the patient is in the care of the person ordering or of the reviewing doctor. The same goes for correcting a result that was already reviewed. Emergency access does not count.
- An open order keeps the record open to the reviewing doctor until it is reviewed, and to nurses at its site until its results are in. Anyone who moved an order on keeps access until the end of that day, unless they did it under emergency access. This does not allow booking. **Proposed**
- The sample tests and their ranges are invented. Real ranges can depend on age, sex and laboratory, which this version does not handle.

### AI helpers
- They are off unless a key is set. Only doctors can use them, only for records they may open, and each use is logged.
- The AI saves nothing and decides nothing. It is not used for diagnosis, allergy checks, prescribing or the range of a result.
- The patient's name, NHS number, clinic ID, contact details and next of kin are removed before anything is sent, and the age is sent instead of the date of birth. Free text can hold other clues.
- **Summary:** every line names the entries it came from. A line without a source, with a number that is not in its source, or that gives advice is left out, and the screen says how many were. Allergies and medicines are copied from the record. Unsigned notes are not read.
- **Notes:** the AI only says which section each sentence belongs in. The words stay exactly as typed, and what it cannot place is left for the doctor.
- **Message to a patient:** can be drafted only after a doctor has reviewed the results. Which results are in or out of range comes from the stored flags. If the AI adds comfort, alarm, an illness, a treatment, a next step or a number that the doctor's points do not contain, or if it leaves out a number, a treatment or a next step that they do contain, its wording is not used. Common shorthand, such as "rv 6/12", is written out before the AI sees it. These checks look for known words, so they cannot catch everything.
- The patient sees a message only when a doctor releases it. The screen asks the doctor to confirm that they checked a drafted one, and the draft says that AI helped.
- Each person can ask 20 times a day. Visitors to a demo are counted by their connection.

### Stock
- Stock changes only through a movement with a person and reason: delivered, used, given to a patient, disposed of, or counted. Movements are never edited. A mistake is put right with a count.
- Quantity cannot go below zero. A batch can be used on its expiry date, but not after. An expired batch can only be disposed of.
- The batch expiring soonest is suggested first. It is shown as expiring soon in its last 60 days. **Proposed**
- Each site sets when to order more of each medicine. Stock is low when what can still be used reaches that number. Expired stock does not count.
- Stock is given to a patient only for a course that a doctor issued and that has not ended, and never after the review date. Repeats that are allowed but not issued do not count. Allergies are checked again first. The batch is kept in the patient's record, so that a recall can reach them.
- A count is refused if the batch changed after the person opened it.
- Stock history names a patient only to clinicians who may open that record.

### Referrals
- Steps: written, sent, appointment made, closed. The appointment can be changed. An open referral can be cancelled with a reason.
- A letter cannot be edited once saved. A wrong one is cancelled and written again.
- Sending is recorded by a person. The system does not send letters.
- Reception sees the dates and status of a referral. It does not see the specialty, the destination or the letter.

### Follow-ups
- A follow-up has a due date, one responsible doctor or nurse, and a reason. Closing it needs a few words on what was done or why it is not needed.
- It appears on the responsible person's home page from 7 days before it is due until it is closed, and is marked overdue after its date. **Proposed**
- It opens the record to that person for the same time, and until the end of the day they close it. So it can be planned only for patients in the planner's care. Emergency access does not count. A nurse who no longer works at the site loses it, and the home page of an administrator asks for someone else. **Proposed**
- Reception sees who and when, to book the visit, but not why.

### Patient portal
- Reception opens an account after checking who the patient is, in person. The kind of check is recorded, and the document's details are not.
- The invitation goes to the email address in the patient's details. The link works once, for one hour. "Forgotten your password?" sends another.
- Whoever last changed the patient's email address cannot also send the invitation. A colleague checks it. This does not cover the address entered at registration. **Proposed**
- Changing the email address closes an open account, because the account belongs to the address that was checked. The patient needs a new invitation in person.
- One address opens one record, for good. Families who share an address need one each. **Proposed**
- Patients read only: their details, current allergies, appointments, medicines, released results with the doctor's message, and issued invoices. They do not see reasons for visits, cancelled prescriptions, drafts, or anything staff wrote for each other.
- A corrected result disappears until a doctor releases it again.
- Closing an account ends its sessions at once and spoils unused links. Opening it again needs a new check, and the old password does not come back.
- Everything a patient opens is logged, like any other view.

### Reports
- Each report belongs to one permission, and shows one site the reader works at. The screen, the CSV file and the PDF are made from the same figures.
- Administrators see appointments, schedules, attendance, income, money owed and stock. Reception sees the first three, and billing the two about money.
- Doctors see their own clinical activity. Nurses see that of everyone at their site.
- Patients appear by clinic ID only, never by name. Opening, downloading and sending a report are logged.
- A report covers a year at most. A PDF has at most 2,000 rows.
- Text in a CSV file that a spreadsheet would run as a formula is made harmless.
- Sending a report emails a link, never figures, and only to staff who could already open it. The answer says whether the mail server accepted it.

### Messages
- Status is waiting, sent, recorded or failed. "Sent" means the mail server accepted it. "Recorded" means no mail server is set up, so nothing was sent, and the screen says so.
- Messages contain no clinical information. The wording is fixed, so nobody can type any. They give the site's name and phone number, and a reminder gives the time of the visit.
- Only patients who agreed to be emailed get messages. The patient's details record this, and it starts as "no".
- An appointment reminder is sent once, from 2 days to 3 hours before the visit. A moved appointment gets a new one. **Proposed**
- Just before sending, the patient's agreement, address and appointment are checked again. Nothing is sent to an inactive patient.
- A failed message is tried 3 times. After that a person at that site decides whether to try again.

### Accounts and sign-in
- A session ends after 15 minutes without activity or after 12 hours. It also ends when the password, email, role or authenticator of its user changes.
- Five wrong passwords stop sign-in for 15 minutes. A browser that the person has signed in with before has a count of its own, so a stranger cannot lock them out of it. Wrong authenticator codes are counted separately, and do not end sessions that are already open.
- Turning on an authenticator, changing the password and changing the email need the current password. Five wrong ones end the session.
- Only the newest password link works. Another can be sent after 2 minutes. Using one also ends a lock.
- An administrator needs a code from the last 10 minutes to add staff, send an invitation, reset an authenticator, or change a role, an email address or whether an account is active.
- Nobody can reset their own authenticator. Another administrator does it.
- Once someone has used an account, only they can change its email address. If they lose the mailbox, the account is closed and a new one made.
- Closing an account ends its password and authenticator. Opening it again starts with a new link.
- Where the demo is turned on, anyone can look around as any role except administrator. A demo session can read what its role can read, and the server refuses every change. It is off unless a setting turns it on, and must stay off where there are real patients.
- An administrator cannot put a doctor on a care team if they made that doctor's account, or last changed its role or email. **Proposed**

## Clinical safety

1. Patient name, date of birth, ID and allergies stay visible on every patient screen.
2. No clinical rule, medicine interaction or lab range is invented and presented as real. Sample data is labelled "Sample data, not for clinical use" on screens and documents.
3. Warnings use words and an icon as well as colour.
4. If a safety check cannot run, the action stops with an explanation. A failed check is never treated as "no problem found".
5. Clinical records are never silently deleted or overwritten.

## Settings

An administrator can change these without a new version of the software. The starting values are the ones marked **Proposed** above. The database refuses anything outside the limits.

| Setting | Starts at | Limits |
|---|---|---|
| A booking opens the record before the visit | 7 days | 0 to 14 |
| A booking keeps the record open after the visit | 30 days | 1 to 90 |
| Emergency access lasts | 4 hours | 1 to 12 |
| A follow-up is shown, and opens the record, before its date | 7 days | 1 to 30 |
| An invoice is due after | 30 days | 0 to 90 |
| Stock is shown as expiring soon | 60 days | 7 to 180 |
| An appointment reminder is sent before the visit | 48 hours | 4 to 168 |

- A change applies to the next request, at every site. Emergency access already given, and invoices already issued, keep their dates.
- Idle time, session length and password rules are fixed in the code, so that no one can relax them from a screen.

## Search

- Ctrl or Cmd+K opens search on every page. It offers only the pages a person's role can open.
- It finds patients by the same rules as the Patients page, and each search is logged. Someone not in a clinician's care leads to that page, where access is requested.

## Audit

- Every view and change of a patient record is logged with person, role, time, action and patient. So is every attempt that was refused, and every list that names patients.
- The calendar is logged once in 15 minutes for the site and days shown, not for each patient.
- Giving, moving or ending someone's access to a patient or site names that member of staff.
- Events name the fields changed, never the clinical values.
- Sign-ins, failures, access refusals, exports, prints and emergency access are also logged.
- The log is append-only and enforced by the database.
- Only administrators can read it, by date, person, action or patient. Reading it is logged too.

## Coding rules

1. Rules, permissions, calculations and documents are written in C#. TypeScript only displays and collects.
2. Every endpoint declares its permission.
3. Patient data is queried only through the shared access filter.
4. Input is validated on the server, even when the screen also checks it.
5. No secrets or real patient data in the repo. Test NHS numbers come from the 999 range, and phone numbers from the ranges reserved for fiction.
6. Use what the platform, Astryx or an installed library provides before writing or adding anything.
7. C# builds with nullable checks on and warnings as errors. TypeScript is strict, with no `any`.
8. Every rule in this document has a test. Every endpoint is tested for every role.
9. No placeholder buttons, invented figures or unfinished work shown as finished.
10. Work is committed in small steps. Each finished module updates the documents in the same commit.
