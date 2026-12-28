import { Text } from '@astryxdesign/core/Text';
import type { CSSProperties } from 'react';
import type { Schemas } from '../../api/client';
import { showTime, today, type ISODate } from '../../app/dates';
import './calendar.css';
import { statusWords, typeWords, type Appointment } from './queries';

export type Column = {
  key: string;
  title: string;
  note?: string;
  date: ISODate;
  clinicianId: string;
  shifts: Schemas['ShiftResponse'][];
  visits: Appointment[];
};

const hour = (time: string) => Number(time.slice(0, 2)) + Number(time.slice(3, 5)) / 60;
const asTime = (h: number) => `${String(Math.floor(h)).padStart(2, '0')}:${h % 1 ? '30' : '00'}:00`;
const vars = (v: Record<string, number>) => Object.fromEntries(Object.entries(v).map(([k, x]) => [`--${k}`, x])) as CSSProperties;

type Props = { label: string; columns: Column[]; onOpen: (id: string) => void; onBook?: (slot: { clinicianId: string; date: ISODate; start: string }) => void };

/** Cancelled and missed visits are left out: they no longer take up time. The list view has everything. */
export function CalendarGrid({ label, columns, onOpen, onBook }: Props) {
  const spans = columns.flatMap((c) => [...c.shifts, ...c.visits]);
  const from = Math.floor(Math.min(9, ...spans.map((s) => hour(s.start))));
  const to = Math.ceil(Math.max(17, ...spans.map((s) => hour(s.end))));
  const hours = Array.from({ length: to - from }, (_, i) => from + i);
  const place = (s: { start: string; end: string }) => vars({ at: hour(s.start) - from, length: hour(s.end) - hour(s.start) });
  const now = `${today()} ${new Date().toLocaleTimeString('en-GB', { timeZone: 'Europe/London' })}`;

  return (
    <div className="calendar" role="group" aria-label={label} style={vars({ columns: columns.length, hours: hours.length })}>
      <div className="calendar-head" style={{ borderInlineStart: 0 }} />
      {columns.map((c) => (
        <div key={c.key} className="calendar-head">
          <Text weight="semibold" display="block">
            {c.title}
          </Text>
          <Text type="supporting">{c.note ?? '\u00a0'}</Text>
        </div>
      ))}
      <div className="calendar-hours" aria-hidden>
        {hours.map((h) => (
          <span key={h} style={vars({ at: h - from })}>
            {asTime(h).slice(0, 5)}
          </span>
        ))}
      </div>
      {columns.map((c) => (
        <div key={c.key} className="calendar-column" role="group" aria-label={`${c.title}, ${c.visits.length} appointments`}>
          {c.shifts.map((s) => (
            <div key={s.id} className="calendar-shift" style={place(s)} />
          ))}
          <div className="calendar-lines" />
          {/* A shortcut for the mouse. Keyboard and screen reader users have the Book button, which offers the same times. */}
          {onBook &&
            hours
              .flatMap((h) => [h, h + 0.5])
              .map((h) => ({ start: asTime(h), end: asTime(h + 0.5) }))
              .filter(
                (t) =>
                  `${c.date} ${t.start}` > now &&
                  c.shifts.some((s) => s.start <= t.start && t.end <= s.end) &&
                  !c.visits.some((v) => v.start < t.end && t.start < v.end),
              )
              .map((t) => (
                <button
                  key={t.start}
                  type="button"
                  tabIndex={-1}
                  aria-hidden
                  className="calendar-free"
                  style={place(t)}
                  onClick={() => onBook({ clinicianId: c.clinicianId, date: c.date, start: t.start })}
                >
                  Book {showTime(t.start)}
                </button>
              ))}
          {c.visits.map((v) => (
            <button
              key={v.id}
              type="button"
              className="calendar-visit"
              data-status={v.status}
              style={place(v)}
              aria-label={`${showTime(v.start)} ${v.patient} ${typeWords[v.type]}, ${statusWords[v.status].toLowerCase()}, until ${showTime(v.end)}${v.isClinicianAway ? ', clinician away' : ''}`}
              onClick={() => onOpen(v.id)}
            >
              <span>
                {v.isClinicianAway && '⚠ '}
                {showTime(v.start)} {v.patient}
              </span>{' '}
              <span>
                {typeWords[v.type]}
                {v.status !== 'Scheduled' && `, ${statusWords[v.status].toLowerCase()}`}
              </span>
            </button>
          ))}
        </div>
      ))}
    </div>
  );
}
