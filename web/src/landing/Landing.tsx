import { Button } from '@astryxdesign/core/Button';
import { useEffect, useRef } from 'react';
import { useMode } from '../app/theme';
import { mountMonthTray } from './hairline/monthTray';
import calendarDark from './images/calendar-dark.jpg';
import calendarLight from './images/calendar-light.jpg';
import portalDark from './images/portal-dark.jpg';
import portalLight from './images/portal-light.jpg';
import recordDark from './images/record-dark.jpg';
import recordLight from './images/record-light.jpg';
import './landing.css';

const VISIT = [
  ['Register', 'Reception', 'A new patient is checked against existing records first.'],
  ['Book', 'Reception', 'A clinician or a room cannot be booked twice for the same time.'],
  ['Check in', 'Reception', 'The patient joins the waiting queue for that site.'],
  ['Consult', 'Doctor', 'Signed notes stay as written. Later changes are added beside them.'],
  ['Prescribe', 'Doctor', 'An allergy match stops the prescription until a reason is given.'],
  ['Pay', 'Billing', 'The invoice starts from the visit and records each payment.'],
] as const;

const ACCESS = [
  ['Doctor', 'Their own patients: assigned, booked or covered'],
  ['Nurse', 'Patients with a visit or a task at their site'],
  ['Reception and billing', 'Contact details, bookings and invoices, with allergies in view'],
  ['Administrator', 'Contact details, with allergies in view, but no clinical notes'],
  ['Patient', 'Their own record, to read only'],
] as const;

export default function Landing() {
  return (
    <div className="landing">
      <title>Clinic</title>
      <meta name="description" content="Bookings, notes, prescriptions and billing for a clinic with several sites." />

      <header className="landing-nav landing-wide">
        <strong>Clinic</strong>
        <Button label="Sign in" href="/sign-in" />
      </header>

      <main>
        <section className="landing-hero landing-wide">
          <div>
            <h1>The clinic day, in one place</h1>
            <p>Bookings, notes, prescriptions and billing, shared across every site you run.</p>
            <Button label="Sign in" href="/sign-in" variant="primary" size="lg" />
          </div>
          <MonthTray />
        </section>

        <section className="landing-calendar landing-wide">
          <h2>Every clinician’s day, side by side</h2>
          <p>Reception sees who is free, who is away and who is waiting.</p>
          <Shot
            light={calendarLight}
            dark={calendarDark}
            width={2160}
            height={1215}
            alt="The appointments screen: one column for each of three clinicians, with the day’s bookings at their times."
          />
        </section>

        <section className="landing-visit landing-wide">
          <h2>One visit, from the front desk to the invoice</h2>
          <ol>
            {VISIT.map(([step, who, what]) => (
              <li key={step}>
                <h3>{step}</h3>
                <span>{who}</span>
                <p>{what}</p>
              </li>
            ))}
          </ol>
        </section>

        <section className="landing-record landing-wide">
          <div>
            <h2>Allergies stay in sight</h2>
            <p>Name, date of birth, clinic ID and allergies stay at the top of every patient screen.</p>
          </div>
          <Shot
            light={recordLight}
            dark={recordDark}
            width={1536}
            height={1152}
            alt="A patient record: two allergies under the patient’s name, and a timeline of visits, tests and vitals below."
          />
        </section>

        <section className="landing-access landing-wide">
          <h2 id="access">Not everyone can open every record</h2>
          <table aria-labelledby="access">
            <thead>
              <tr>
                <th scope="col">Role</th>
                <th scope="col">What they can open</th>
              </tr>
            </thead>
            <tbody>
              {ACCESS.map(([role, what]) => (
                <tr key={role}>
                  <th scope="row">{role}</th>
                  <td>{what}</td>
                </tr>
              ))}
            </tbody>
          </table>
          <p>
            In an emergency, a doctor or nurse can open another record by giving a reason. Access ends by itself, and an administrator
            reviews it. Every time a record is opened, it is logged.
          </p>
        </section>

        <section className="landing-portal landing-wide">
          <Shot
            light={portalLight}
            dark={portalDark}
            width={780}
            height={1560}
            alt="The patient’s view on a phone: released test results with the usual range beside each one."
          />
          <div>
            <h2>Patients see their own record</h2>
            <p>Appointments, medicines, invoices and the results a doctor has released, on a phone or a computer. Staff set up each login in person.</p>
          </div>
        </section>

        <section className="landing-close">
          <div className="landing-wide">
            <h2>Ready for today’s list?</h2>
            <Button label="Sign in" href="/sign-in" variant="primary" size="lg" />
          </div>
        </section>
      </main>

      <footer className="landing-footer landing-wide">
        <p>Demonstration software, not certified for clinical use. Every patient, medicine and result shown is invented.</p>
        <p>
          Month tray drawn with{' '}
          <a href="https://github.com/lucasmarkes/hairline" rel="noreferrer">
            Hairline
          </a>
          .
        </p>
      </footer>
    </div>
  );
}

/** Decoration that answers the pointer. It says nothing the page does not, so screen readers pass over it. */
function MonthTray() {
  const stage = useRef<HTMLDivElement>(null);
  const words = useRef<HTMLParagraphElement>(null);
  useEffect(
    () =>
      mountMonthTray(stage.current!, (day) => {
        words.current!.textContent = day || REST;
      }),
    [],
  );
  return (
    <div className="landing-tray" aria-hidden="true">
      <div ref={stage} data-hairline="" />
      <p ref={words}>{REST}</p>
    </div>
  );
}
const REST = 'Point at a day to lift its records';

/** A picture of the real application, in the colours the reader is using. */
function Shot({ light, dark, alt, width, height }: { light: string; dark: string; alt: string; width: number; height: number }) {
  const mode = useMode();
  return (
    <figure>
      <picture>
        {mode === 'system' && <source media="(prefers-color-scheme: dark)" srcSet={dark} />}
        <img src={mode === 'dark' ? dark : light} alt={alt} width={width} height={height} loading="lazy" />
      </picture>
      <figcaption>Shown with invented people.</figcaption>
    </figure>
  );
}
