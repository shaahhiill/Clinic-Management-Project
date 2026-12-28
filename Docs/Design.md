# Design

Calm, clinical and quick for people who use it all day. The patient and the next action stand out; everything else stays quiet.

## Name and logo

VitaLoom. Two loops of thread, woven over and under each other, make a medical cross. It is drawn in `web/src/app/Logo.tsx`, and again in `web/public/favicon.svg` for the browser tab. It appears at the top left of every page, and large on the screens before sign-in.

## Order of priority

1. Accessibility
2. Astryx
3. Other design tools

## Foundations

- **Components:** Astryx for the whole application. Read `npx astryx component <Name>` before using one.
- **Theme:** start from Astryx `neutral`, the maintained theme, extended in `web/src/themes/clinic/clinicTheme.ts`. Rebuild it with `npx astryx theme build src/themes/clinic/clinicTheme.ts` after a change.
- **Tokens only:** no fixed colours, spacing or sizes in application code.
- **Light and dark:** follows the device. A button at the top of every page, signed in or not, changes it, and the choice is remembered in that browser. Changing back to the device's own colours also goes back to following the device.
- **Text:** 14 px base. Numbers in tables use equal-width figures and align right.
- **Dates:** `26 Dec 2026`, 24-hour time. Never a purely numeric date.

### Theme values

| Role | Light | Dark | Contrast (light, dark) |
|---|---|---|---|
| Accent: links, primary button, selection | `#0f6a73` | `#7ccad1` | 6.3:1, 8.1:1 on the surface |
| Text on accent | `#ffffff` | `#08272b` | 6.3:1, 8.4:1 |
| Border of inputs | `#767c7e` | `#8b9193` | 4.2:1, 4.7:1. The original theme was below the required 3:1. |
| Information banner | `#e4eef2` | Accent at 12% | Text 9.2:1 in light |

Information is deliberately pale, so that red and amber stand out.

## Colour meaning

| Use | Colour | Always paired with |
|---|---|---|
| Severe allergy, critical result, urgent | Red | Icon and words |
| Out of range, overdue, expiring, low stock | Amber | Icon and words |
| Completed, paid | Neutral or quiet green | Words |
| Selected, primary action | Accent | Shape or position |

Red and amber are never used for decoration, branding or ordinary buttons. Form errors use Astryx's error state with a message and icon. Destructive actions are confirmed in words.

## Layout

- App shell with side navigation, a slim top bar (site, search, account) and the page.
- Navigation shows only what the role can use.
- Lists are dense tables with sticky headers, filters above and server paging. Cards are not used for ordinary data.
- Drawers are for quick work that keeps the page in view, such as booking. Dialogs are for short decisions. Longer work has its own page.
- One primary action per view.

### Patient banner

Fixed at the top of every patient screen:

```
OKAFOR, Amara        Born 14 Mar 1984 (42)     Clinic ID C-004821    NHS 999 000 1235
[!] ALLERGY  Penicillin: anaphylaxis (severe)  |  Latex: rash
```

- "No known allergies" and "Allergy status not recorded" look different and use words.
- On a phone it takes two lines and never hides allergies.
- Emergency access adds a line with the time remaining.

### Dashboards

Lists of work, not rows of statistic cards:

| Role | First thing shown |
|---|---|
| Admin | Emergency access to review, patients whose doctor has left, and account, rota and message problems |
| Doctor | Today's patients, unsigned notes, results to review |
| Nurse | Waiting queue, samples to collect, stock alerts |
| Reception | Who is waiting, who is expected, next free times |
| Billing | Overdue invoices, completed visits not yet invoiced |
| Patient | Next appointment, recently released results |

## Required states

| State | Behaviour |
|---|---|
| Loading | Skeleton in the shape of the content, with no layout shift |
| Empty | What would appear here and the action that adds it, if permitted |
| Error | What failed, whether work was saved, and a retry |
| No permission | A plain statement and a way back. For a patient record, how to request access. |

## Accessibility

Target: WCAG 2.2 AA.

- Everything works by keyboard, including the calendar, which also has a list view.
- Focus is always visible and is never covered by the banner or header.
- Targets are at least 24 by 24 px, and larger on touch screens.
- Dragging always has an alternative.
- Status changes are announced. Errors are linked to their fields and summarised at the top of long forms.
- Pages work at 200% text size and at 320 px wide. Data tables may scroll sideways.
- The session warning is announced, can be extended by keyboard, and saves drafts first.

## Motion

- Used only to show where something came from or went: drawers, dialogs, menus, toasts.
- Astryx duration and easing tokens, except where a part leaves the page: drawers slide out in 200 ms with `cubic-bezier(0.32, 0.72, 0, 1)`.
- Use `SideDrawer` for every drawer. It adds the closing motion, and one drawer replacing another does not move.
- Changing between light and dark happens at once, with no fades.
- None on keyboard shortcuts, the command palette, table rows, tab changes or other frequent actions.
- Never delays input. Reduced-motion settings are respected.

## Words

- Plain British English in sentence case.
- Buttons name the action: "Book appointment", "Sign note".
- No emoji, exclamation marks, filler or invented claims.
- No NHS or HHS logos, colours, typefaces or implied approval. "NHS number" is used only as a field label.

## Avoid

Purple gradients, glows, glass effects, emoji icons, decorative statistic cards, oversized headings in the app, and charts where a number or table is clearer.

## Screens

| Area | Screens |
|---|---|
| Public | Landing, sign in, try the demo, authenticator code, forgotten password, reset password, accept invitation |
| Shared | Dashboard, command palette, my account, not found |
| Patients | List and search, register, and the record: Summary, Timeline, History, Documents, Medicines, Labs, Appointments, Billing |
| Access | Request emergency access |
| Appointments | Calendar (day, week, list), booking drawer, waiting queue |
| Clinical | Consultation workspace, prescription form, prescription print, lab worklist, lab order, referrals, follow-ups |
| Billing | Invoices, invoice, outstanding balances, services |
| Operations | Stock, batch, staff, staff member, rooms, rotas, messages, reports |
| Admin | Users, sites, settings, audit log, emergency access review |
| Patient portal | Overview, my details, appointments, prescriptions, results, invoices |

The appointment day and week grid is the one large custom component, because Astryx has a date picker but no scheduler.

## Tools

| Tool | Used for | State on 26 Dec 2026 |
|---|---|---|
| Astryx | Whole application | Set up in `web/`, all parts at 0.7.36 |
| `/hallmark` | Landing page only | Used in step 14 |
| `/hairline-create` | One landing figure | Used in step 14: the month tray |
| `/apple-design` | Drawers, sheets, tabs, dialogs | Available. A general Apple guidelines skill, not clearly Emil Kowalski's. |
| `/animate` | Purposeful transitions | Available |
| `/review-animations`, `/ask-emil` | Motion review and questions | Reviewed on 28 Dec 2026 and the findings fixed. Only the project owner can run them. |
| `/unslop` | Final pass, with its fix plan shown first | Done on 28 Dec 2026: four small alignment fixes |
