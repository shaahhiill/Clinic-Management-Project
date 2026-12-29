# Tasks

A box is ticked only when the work is finished and checked, in the same commit as the work.

**Every module also needs:** migration, server, screens with all required states, rule tests, permission tests for every role, accessibility check, documents updated, and type check, lint, tests and production build passing.

## Outside the code

- [ ] Account owner: change the exposed Gmail password and check account activity ([AUDIT.md](AUDIT.md), S1)
- [x] Project owner: install `/hairline-create` before step 14
- [ ] Project owner: check QuestPDF licence terms before any commercial use

## 0. Phase 1

- [x] Audit the legacy application
- [x] Write the project documents
- [x] Approval

## 1. Foundation

- [x] Tag `legacy-v0`, create `rebuild`, move the old code to `legacy/`
- [x] Install the .NET 10 SDK and PostgreSQL 18 for the current user
- [x] Solution, projects, build rules, `scripts/dev.ps1`
- [x] Move the package files to `web/`, match Astryx versions, run its `init`
- [x] Database users, first migration, append-only audit
- [x] Sign-in, authenticator, sessions, idle timeout, password reset
- [x] Permission system, and the test that every endpoint declares one
- [x] Generated API types
- [x] App shell, theme, shared states
- [x] Fictional seed data for every role
- [x] `COMPLIANCE.md`

## 2. Sites, staff, rooms, rotas

- [x] Sites and rooms
- [x] Staff profiles and site assignments
- [x] Shifts and absences

## 3. Patients

- [x] Record access filter, assignment, cover, emergency access
- [x] Register, with duplicate check and NHS number validation
- [x] Search and list
- [x] Record with patient banner
- [x] Allergies and medical history
- [x] Documents

## 4. Appointments

- [x] Overlap protection, tested with simultaneous bookings
- [x] Day, week and list views
- [x] Book, reschedule, cancel
- [x] Check-in and waiting queue
- [x] Add bookings to the record access rules for doctors and nurses (`Records.Visible`)

## 5. Consultations

- [x] Vitals
- [x] Notes: draft, sign, amend
- [x] Diagnoses and treatment plan
- [x] Patient timeline

## 6. Prescriptions

- [x] Sample medicines behind a replaceable interface
- [x] Allergy block with recorded reason
- [x] Repeats and cancellation
- [x] Printable PDF

## 7. Billing

- [x] Services and prices
- [x] Invoices and credit notes
- [x] Payments and outstanding balances
- [x] Full journey test: register, book, check in, consult, prescribe, invoice, pay

## 8. Labs

- [x] Orders and collection
- [x] Results, flags, review, release

## 9. Referrals, follow-ups, messages

- [x] Referrals
- [x] Follow-ups and reminders
- [x] Message log and delivery

## 10. Pharmacy stock

- [x] Batches and movements
- [x] Low-stock and expiry alerts

## 11. Reports and patient portal

- [x] Reports, with CSV and PDF export
- [x] Send report link
- [x] Portal invitation and sign-in
- [x] Portal screens
- [x] Row-level security, tested directly in the database

## 12. Settings, audit, search

- [x] Settings
- [x] Audit log viewer and emergency access review
- [x] Global search and command palette

## 13. Dashboards

- [x] Admin, doctor, nurse, reception, billing

## 14. Landing page

- [x] Landing page
- [x] Hairline figure

## 15. Verify and finish

- [x] Every endpoint against every role, signed out, and wrong site
- [x] Keyboard-only core journey, and axe on every screen in light and dark
- [x] Every screen viewed at 1440 and 820 px, key tasks at 390 px
- [x] Motion review (project owner runs `/review-animations`)
- [x] Light and dark switch at the top of every page
- [x] Unslop plan shown, approved, applied
- [x] Legacy code removed
- [x] README with setup, architecture, demo logins, screenshots
- [x] Final report: what works, what was tested, what remains

## 16. Security audit

- [x] Threat model
- [x] Audit of the whole codebase
- [x] Fixes for sign-in, staff accounts, record access, simultaneous changes, clinical safety and the audit log
- [x] A test for each group of fixes
- [x] Name and hosting files
- [x] Published on Render and Neon
- [x] Read-only demo for visitors, and a button that shows a password
- [x] AI helpers for doctors, on a free service
- [x] AI answers tried with the real service
- [ ] Email that works on Render's free plan
- [ ] A second person approves new clinical accounts
- [ ] Assumed points in the threat model confirmed by the project owner
