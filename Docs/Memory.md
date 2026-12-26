# Memory

What a person or assistant needs in order to continue the work. Read this first, then [Tasks.md](Tasks.md).

## Current state

**Updated:** 26 December 2026

- Phase 1 documents are written and waiting for the project owner's approval.
- No application code has changed. Work is still on `master`, and nothing has been committed.
- The .NET SDK and PostgreSQL are not installed yet.

**Next step:** after approval, start step 1 in [Tasks.md](Tasks.md).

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
| 26 Dec 2026 | All documents in `Docs/` | Windows treats `docs` and `Docs` as the same folder |

## Proposed values awaiting review

These are defaults chosen during planning, not clinical or legal advice. They are marked **Proposed** in [Rules.md](Rules.md).

- Booking access from 7 days before to 30 days after a visit
- Emergency access for 4 hours
- Nurse access based on today's visits and open tasks
- Allergies visible to every role in the patient banner
- Reception may book outside a shift with a reason

## Known problems

- A contributor's email password is exposed in Git history ([AUDIT.md](AUDIT.md), S1).
- `/hairline-create` is not installed.
- `/review-animations` and `/ask-emil` can be run only by the project owner.

## Environment notes

- Windows 10, no administrator rights, no Docker, no Python. Node 24 is available.
- 7.8 GB of memory, so avoid running heavy tasks side by side.
- `prisma` and `@prisma/client` are not used.
- Keep TypeScript at 6.0 until the lint tools support 7.
- A private copy of the approved plan is in `plans/`, which Git ignores.

## Language split

Measured after each module. Generated files are excluded.

| Module | C# lines | TypeScript lines |
|---|---|---|
| – | – | – |
