# Rebuild plan

**Status:** Phase 1 approved on 26 December 2026. Step 1 (foundation) in progress.

The old WinForms program is replaced by a web application whose server, rules, data access, documents and tests are written in C#. React is used only for the screens.

## Where to find things

| Question | Document |
|---|---|
| What was wrong with the old system? | [AUDIT.md](AUDIT.md) |
| What are we building, and for whom? | [PRD.md](PRD.md) |
| Stack, folders, database schema | [Architecture.md](Architecture.md) |
| Roles, permissions, business and clinical rules | [Rules.md](Rules.md) |
| Screen list and visual rules | [Design.md](Design.md) |
| What is done and what is next? | [Tasks.md](Tasks.md) |
| Why was something decided? | [Memory.md](Memory.md) |
| What stops this being used with real patients? | `COMPLIANCE.md`, written in Phase 2 |

Each fact lives in one document. If two disagree, the one listed here for that question is correct, and the other must be fixed.

## Summary

- **Stack:** C# on .NET 10, ASP.NET Core, EF Core, PostgreSQL 18. React 19, TypeScript and Astryx for the screens.
- **Why not Next.js and Prisma:** they were the default in the brief, but they would put the server logic in TypeScript. C# must be the main language.
- **Shape:** one application on one origin, divided by module.
- **Roles:** admin, doctor, nurse, receptionist, billing, and patient (view only).
- **Privacy:** patients see only their own record. Doctors see only patients they are assigned to, booked with or covering. Emergency access is time-limited and logged.
- **Sites:** several sites in one organisation.

## Build order

A module is finished only when its database, server, screens, tests and documents are all done.

| Step | Module | Depends on | Status |
|---|---|---|---|
| 0 | Phase 1 documents | – | Done |
| 1 | Foundation: tools, schema, sign-in, roles, audit, seed, app shell | 0 | In progress |
| 2 | Sites, staff, rooms, rotas | 1 | Not started |
| 3 | Patients and record access | 2 | Not started |
| 4 | Appointments and waiting queue | 3 | Not started |
| 5 | Consultations | 4 | Not started |
| 6 | Prescriptions | 5 | Not started |
| 7 | Billing, and the full core journey test | 5 | Not started |
| 8 | Labs | 5 | Not started |
| 9 | Referrals, follow-ups, messages | 5 | Not started |
| 10 | Pharmacy stock | 6 | Not started |
| 11 | Reports and exports, then the patient portal | 3 to 10 | Not started |
| 12 | Settings, audit viewer, search and command palette | 3 to 10 | Not started |
| 13 | Role dashboards completed | 3 to 12 | Not started |
| 14 | Landing page and sign-in visual | 1 | Not started |
| 15 | Verification, design passes, legacy removal, README | All | Not started |

Staff and rotas come before patients, unlike the order in the brief, because appointments cannot be booked without them.

## Points where work stops for a decision

1. Now: approval of these documents
2. When motion is finished: only the project owner can run `/review-animations`
3. When the Unslop fix plan is ready, before it is applied
4. Before anything irreversible or outside the agreed scope, including any push to GitHub

## Main risks

| Risk | Response |
|---|---|
| A permission mistake exposes a record | One shared access filter, tests for every endpoint and role, and database row-level security for patient logins |
| Two people book the same slot together | The database itself refuses overlapping appointments |
| Sample clinical data is mistaken for real guidance | Labelled on every screen and document that uses it, and replaceable |
| The appointment calendar is hard to use by keyboard or on a tablet | Built early in step 4, with an equivalent list view |
| TypeScript grows larger than C# | Split measured after each module and recorded in [Memory.md](Memory.md) |
