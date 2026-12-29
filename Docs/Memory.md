# Memory

What a person or assistant needs in order to continue the work. Read this first, then [Tasks.md](Tasks.md).

## Current state

**Updated:** 29 December 2026

- Phase 1 is approved. `Develop` is the main branch. Every change starts on a `feat/`, `fix/` or `chore/` branch and returns by pull request. The project owner does all branching, committing and pushing.
- All 15 steps are done. In the order built: sign-in, roles, sessions, audit log, theme, app shell, sites, rooms, staff, rota, patients, record access, emergency access, history, documents, appointments, the waiting queue, consultations, notes, diagnoses, vitals, the timeline, prescriptions, invoices, payments, credit notes, and lab orders and results, referrals, follow-ups, messages, appointment reminders, pharmacy stock, reports, the patient portal, settings, the audit log viewer, search and the home page of each role.
- The old program is removed. It is in Git history, and the tag `legacy-v0` marks its last state.
- A security audit of the whole codebase found 76 problems, none critical or high. The fixes are merged, with tests. [THREAT-MODEL.md](../THREAT-MODEL.md) says what is protected, from whom and where. What is only partly solved is in [COMPLIANCE.md](COMPLIANCE.md).

- The product is called VitaLoom. The code keeps the name `Clinic`. The name shown at the top of each page is a setting.
- The site is live at https://vitaloom.onrender.com, on Render and Neon. See [Hosting.md](Hosting.md). Render builds `Develop` after each merge.
- Visitors can try a read-only demo there. It is off by default.
- Doctors have three optional AI helpers, on Groq's free plan. They are off until `Ai:Key` is set. See [Rules.md](Rules.md#ai-helpers).

**Next step:** email that works on Render's free plan, so that invitations arrive.

## Decisions

| Date | Decision | Reason |
|---|---|---|
| 26 Dec 2026 | C# is the predominant language | Project owner: it is the point of the project |
| 26 Dec 2026 | ASP.NET Core and EF Core instead of Next.js and Prisma | Follows from the decision above |
| 26 Dec 2026 | React with Vite for screens | Astryx requires React 19. A second server would duplicate security. |
| 26 Dec 2026 | .NET 10, not 11 | Long-term support |
| 26 Dec 2026 | PostgreSQL instead of MySQL | Requested in the brief. Can refuse overlapping bookings by itself. |
| 26 Dec 2026 | Build everything new, with no data import | Project owner |
| 26 Dec 2026 | UK defaults | Project owner |
| 26 Dec 2026 | Several sites, one organisation | Project owner |
| 26 Dec 2026 | Patients get a view-only login | Project owner |
| 26 Dec 2026 | Doctors open only assigned, booked or covered patients, with emergency access | Project owner |
| 26 Dec 2026 | Do not rewrite Git history to remove the exposed password | It would not undo the exposure and would break existing clones |
| 26 Dec 2026 | Staff details are columns on the user, not a separate `StaffProfile` table | One person has one account, so a second table added a join and nothing else |
| 26 Dec 2026 | Clashes are refused by database constraints and translated to words in `Conflicts.cs` | A check in code alone loses when two requests arrive together |
| 27 Dec 2026 | Sample medicines have invented names | Real names beside invented warnings could be mistaken for advice |
| 27 Dec 2026 | The treatment plan is part of the clinical note, not its own table | It is written, signed and locked with the note |
| 27 Dec 2026 | A mistaken payment is reversed by a refund with a reason | One rule covers both money given back and typing errors, and nothing is rewritten |
| 27 Dec 2026 | Lab steps and results are append-only rows, and only the order's status changes | Corrections and repeat reviews stay in the record |
| 27 Dec 2026 | The lab worklist logs a view of each patient it lists | It shows what was tested and how many results are out of range |
| 27 Dec 2026 | Emails have fixed wording, with no free text | It is the only way to be sure that they contain nothing clinical |
| 27 Dec 2026 | Patients are emailed only after agreeing, and the default is no | Nobody was asked before, so silence is not agreement |
| 27 Dec 2026 | Messages wait in the database and are sent by a background job | A restart loses nothing, and a slow mail server does not hold up a screen |
| 27 Dec 2026 | The reorder level belongs to a medicine at a site, not to a batch | A batch runs out for good, but the medicine must still be ordered |
| 27 Dec 2026 | Stock is given to a patient only against a prescription | The allergy check and the batch stay together in the record |
| 27 Dec 2026 | Reports show patients by clinic ID only | A downloaded file leaves the protection of the system |
| 27 Dec 2026 | The database finds the portal's patient from the session | If the application named the patient, one wrong ID in the code would open another record |
| 27 Dec 2026 | Settings are one typed row, not keys and values | The compiler and the database can both check it |
| 27 Dec 2026 | The landing page figure is the "month tray", chosen by the project owner | It is in `web/src/landing/hairline/`, with a copy of the Hairline engine and its licence, so the npm package is not needed |
| 28 Dec 2026 | `/` shows the landing page when signed out. Signing out or timing out goes to `/sign-in` | Staff who were just working should not have to pass a public page |
| 28 Dec 2026 | The sign-in page has no picture apart from the logo | It is used many times a day and is quicker without one |
| 28 Dec 2026 | The landing page pictures are screenshots of the real screens with sample data, in `web/src/landing/images/` | Take them again if those screens change |
| 28 Dec 2026 | Home pages reuse the lists and addresses of the pages they lead to | Two versions of a list could disagree |
| 28 Dec 2026 | Work started under emergency access is allowed, but does not extend it | Refusing to let someone write a note in an emergency would be worse than the leak |
| 28 Dec 2026 | A browser that has been used before has its own count of wrong passwords | A lock on the account alone lets anyone who knows an email address keep its owner out |
| 28 Dec 2026 | Administrators cannot change the email address of an account in use | Whoever has the mailbox can set the password, and so open every record the person can |
| 28 Dec 2026 | Lab orders still have no time limit for the reviewer | A limit could hide a result that nobody has looked at |
| 28 Dec 2026 | The name is VitaLoom | Project owner. Medfolio was the first choice, but other clinic software uses it |
| 28 Dec 2026 | Render and Neon, as a free demonstration | Project owner. Google Cloud Run is faster but can charge |
| 29 Dec 2026 | AI helpers use Groq's free plan | Project owner: it must be free. Gemini's terms forbid clinical use, and free use for people in the UK |
| 29 Dec 2026 | The AI drafts a message for the patient, and a doctor releases it | A patient cannot tell when an AI is wrong |
| 29 Dec 2026 | The AI sorts a note but does not rewrite it | Then it cannot add or lose anything in a clinical record |
| 28 Dec 2026 | Nobody can register for an account by themselves | Anyone could call themselves a doctor. Administrators invite staff, and reception invites patients in person |
| 28 Dec 2026 | Changes to the hosted database are made from the owner's computer | The owner's password never reaches the host, and the site wakes faster |
| 27 Dec 2026 | Browser tests use the Microsoft Edge already installed | No browser download. Set `CLINIC_BROWSER` to use another. |
| 26 Dec 2026 | All documents in `Docs/` | Windows treats `docs` and `Docs` as the same folder |

## Proposed values awaiting review

These are defaults chosen during planning, not clinical or legal advice. They are marked **Proposed** in [Rules.md](Rules.md).

- Booking access from 7 days before to 30 days after a visit
- Emergency access for 4 hours
- Nurse access based on today's visits and open tasks
- Allergies visible to every role in the patient banner
- Reception may book outside a shift with a reason
- Invoices are due 30 days after issue
- A follow-up opens the record to the responsible person from 7 days before it is due
- Appointment reminders go from 2 days to 3 hours before the visit
- A batch is shown as expiring soon in its last 60 days
- One email address opens one patient record, for good
- An open lab order keeps the record open to its reviewer and to nurses at its site
- Clinicians cannot book again on the strength of a booking they made themselves
- Whoever changes a patient's email address cannot also send the portal invitation
- An administrator cannot add a doctor whose account they made to a care team

## Known problems

- A contributor's email password is exposed in Git history ([AUDIT.md](AUDIT.md), S1).
- Password and invitation emails are sent directly and are not in the message log. A failure is written to the server log only.
- `npm audit` shows 4 high findings in the Astryx command-line tool only. The offered fix is a downgrade, so it is accepted.
- `/review-animations` and `/ask-emil` can be run only by the project owner.

## Environment notes

- Astryx reads typed dates by locale. `main.tsx` sets `en-GB`, so 3/4/1980 is 3 April. Do not remove it.
- The content security policy allows one Astryx style block by its hash. If an upgrade changes it, the browser console shows the new hash. See `RequestProtection.cs`.
- `npx astryx` takes up to 40 seconds to start here. The component docs are also in `web/node_modules/@astryxdesign/core/src/<Name>/<Name>.doc.mjs`.
- Windows 10, no administrator rights, no Docker, no Python. Node 24 is available.
- Browser test: `npm run build` in `web/`, then `dotnet run --project tests/Clinic.E2E`. It does the core journey with the keyboard only, then opens every screen in light, dark and four widths. Set `CLINIC_SCREENSHOTS` to a folder to keep the pictures. If a run is stopped by force, end the `Clinic.E2E` process too, because it keeps a browser open.
- Without a mail server, development writes each message to `artifacts/mail`, which Git ignores. Set `Mail:Host` to send for real. `Mail:PollSeconds` is how often the job runs, and 0 stops it.
- 7.8 GB of memory, so avoid running heavy tasks side by side.
- `prisma` and `@prisma/client` are not used.
- Keep ESLint at 9 until `eslint-plugin-jsx-a11y` supports a later version.
- Keep TypeScript at 5.9 until `openapi-typescript` supports a later version.
- A private copy of the approved plan is in `plans/`, which Git ignores.

## Language split

Measured after each module. Generated files are excluded.

| Module | C# lines | TypeScript lines |
|---|---|---|
| 1. Foundation | 1,407 | 830 |
| 2. Organisation | 2138 | 1549 |
| 3. Patients | 3250 | 2572 |
| 4. Appointments | 3937 | 3417 |
| 5. Consultations | 4682 | 4028 |
| 6. Prescriptions | 5410 | 4340 |
| 7. Billing | 6513 | 5003 |
| 8. Labs | 7417 | 5570 |
| 9. Referrals, follow-ups, messages | 8518 | 6349 |
| 10. Pharmacy stock | 9103 | 6746 |
| 11a. Reports | 9687 | 6924 |
| 11b. Patient portal | 10226 | 7312 |
| 12. Settings, audit log, search | 10432 | 7622 |
| 13. Home pages | 10579 | 7817 |
| 14. Landing page | 10580 | 7997 |
| 15. Verify and finish | 10812 | 8096 |
| 16. Security audit | 12191 | 8251 |
| 17. Hosting and demo | 12557 | 8444 |
