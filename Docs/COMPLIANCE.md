# Compliance gaps

This software makes no claim of HIPAA, UK GDPR, DTAC, DCB0129 or NHS compliance. **Do not use it with real patient data** until the gaps below are closed by the organisation that would run it.

## Needs people, not code

| Gap | Who | Why it matters |
|---|---|---|
| Independent penetration test | Qualified tester | The controls have been tested by their author and reviewed by an automated audit. Neither replaces a person who tries to break in |
| Clinical safety case and hazard log (DCB0129 and DCB0160 in England) | Clinical safety officer | Required for health software in NHS use |
| Data protection impact assessment, lawful basis, privacy notices | Data protection officer | Health data is special category data |
| Contracts with hosting, email and support suppliers | Organisation | They would process patient data |
| Retention and disposal schedule | Records manager | The software never deletes patient records or audit events |
| Review of access rules marked **Proposed** in [Rules.md](Rules.md) | Clinic leadership | Time limits and nurse access are software defaults, not policy |
| Procedures for joiners, leavers, lost phones and breaches | Organisation | Software can support these but not replace them |
| Real medicine, allergy, interaction and lab reference data | Licensed supplier, clinical review | The supplied data is sample data. Lab ranges do not vary by age or sex, and results are typed in by hand. |
| Accessibility test with disabled users | Specialist | Automated checks find only some barriers |

## Needs technical work before live use

| Gap | Detail |
|---|---|
| Encryption at rest | Relies on the disk or hosting provider. Not configured here. |
| Backups and tested recovery | No schedule or restore test exists |
| Reverse proxy settings | Behind a proxy, sign-in limits need the visitor's address from a header. `render.yaml` sets this for Render. Another host needs its own value: see [Hosting.md](Hosting.md) |
| Monitoring and alerts | Refusals and lockouts are logged but nobody is notified |
| Tamper evidence outside the database | The application cannot change the audit log, but the database owner could. Copy events to separate storage. |
| Two administrators for new clinical accounts | An administrator can create a doctor's account for a mailbox they control and then ask for emergency access. The software logs and shows this, refuses to put that doctor on a care team by the same administrator, and refuses reviews of one's own access. It does not ask a second person to approve the account. Until it does, someone other than the administrators should compare new accounts with the staff list. |
| Email address given at registration | The receptionist who registers a patient can also invite them to the portal. Only later changes of the address need a colleague. |
| Shared internet address | People on the clinic's own network, such as guests on its Wi-Fi, share its limit of 20 sign-in requests a minute and could use it up. Keep guest and staff networks apart. |
| Amount of stock given | The quantity on a prescription is free text, so the software cannot stop someone giving more than was prescribed within a course. Every supply is logged and shown. |
| Authenticator code reuse | A code stays valid for its short window after use. It is not yet blocked from a second use. |
| Phishing-resistant sign-in | Passkeys or NHS Care Identity are not supported |
| Medicine safety checks | The sample check knows only invented medicines. A licensed medicines database must replace `SampleMedicationSafety`. |
| Prescription format | The printed copy is a plain document. It is not an official prescription form and is not sent to any pharmacy. |
| PDF library licence | QuestPDF is used under its Community licence, which is free only below a revenue limit. Check it before commercial use. |
| Invoices and VAT | The invoice does not show a VAT registration number. A part credit on an invoice with several VAT rates splits the VAT in proportion. An accountant should review both. |
| Public demo | `Demo__Enabled` opens the sample records to anyone, read-only. It must stay off where there are real patients, and the software cannot tell. Each view is still logged, so visitors make the audit log grow. |
| AI helpers | With `Ai__Key` set, parts of the record go to Groq in the United States. Known identifiers are removed, but free text can still identify someone. It must stay off where there are real patients, until there is a contract, an impact assessment and a clinical safety case. AI that summarises records may also count as a medical device. The quality of the answers has not been tested by clinicians. |
| Email delivery | Sent means accepted by the mail server. Messages that bounce later are not detected. Referral letters are printed or sent by staff outside the system. |
| Virus scanning of uploads | Files are checked by size and type only |
| Dependency checks | `npm audit` reports 4 high findings in one chain used only by the Astryx command-line tool. They are not in the shipped application. |

## In place

Controls and the tests behind them are described in [Architecture.md](Architecture.md) and [Rules.md](Rules.md). They reduce risk but do not amount to certification.
