import { Button } from '@astryxdesign/core/Button';
import { DateInput } from '@astryxdesign/core/DateInput';
import { EmptyState } from '@astryxdesign/core/EmptyState';
import { IconButton } from '@astryxdesign/core/IconButton';
import { HStack } from '@astryxdesign/core/Layout';
import { SegmentedControl, SegmentedControlItem } from '@astryxdesign/core/SegmentedControl';
import { Selector } from '@astryxdesign/core/Selector';
import { ChevronLeftIcon, ChevronRightIcon } from '@heroicons/react/24/outline';
import { keepPreviousData, useQuery } from '@tanstack/react-query';
import { useState } from 'react';
import { api, call, type Schemas } from '../../api/client';
import { addDays, monday, showDate, showDay, today } from '../../app/dates';
import { Page } from '../../app/Page';
import { useCan, useSession } from '../../app/session';
import { useSite } from '../../app/site';
import { Loaded } from '../../app/states';
import { useStaff } from '../organisation/queries';
import { AppointmentDrawer } from './AppointmentDrawer';
import { AppointmentTable } from './AppointmentTable';
import { BookAppointment } from './BookAppointment';
import { CalendarGrid, type Column } from './CalendarGrid';
import { useAppointments, type Appointment } from './queries';
import type { Slot } from './SlotFields';

type View = 'day' | 'week' | 'list';

export function Appointments() {
  const site = useSite();
  if (!site)
    return (
      <Page title="Appointments">
        <EmptyState title="No site to show" description="You have not been assigned to an open site." headingLevel={2} />
      </Page>
    );
  return <SiteAppointments key={site.id} site={site} />;
}

function SiteAppointments({ site }: { site: Schemas['SiteName'] }) {
  const can = useCan();
  const canSeeRota = can('OrganisationRead');
  const canBook = can('AppointmentsWrite');
  // Seven columns do not fit on a phone, and without the rota there is no grid to draw.
  const [view, setView] = useState<View>(() => (!canSeeRota || matchMedia('(max-width: 640px)').matches ? 'list' : 'day'));
  const [date, setDate] = useState(today);
  const [openId, setOpenId] = useState<string>();
  const [booking, setBooking] = useState<Partial<Slot>>();
  const [from, to] = view === 'week' ? [monday(date), addDays(monday(date), 6)] : [date, date];
  const visits = useAppointments(site.id, from, to);
  const step = view === 'week' ? 7 : 1;

  return (
    <Page title={`Appointments, ${site.name}`} actions={canBook && <Button label="Book appointment" variant="primary" onClick={() => setBooking({ date: date < today() ? today() : date })} />}>
      <HStack gap={3} vAlign="end" wrap="wrap">
        <HStack gap={1} vAlign="end">
          <IconButton label={view === 'week' ? 'Previous week' : 'Previous day'} variant="ghost" icon={<ChevronLeftIcon />} onClick={() => setDate(addDays(date, -step))} />
          <DateInput label={view === 'week' ? 'Week of' : 'Day'} weekStartsOn="mon" format={(d) => showDate(d)} width={170} value={from} onChange={(d) => d && setDate(d)} />
          <IconButton label={view === 'week' ? 'Next week' : 'Next day'} variant="ghost" icon={<ChevronRightIcon />} onClick={() => setDate(addDays(date, step))} />
        </HStack>
        <Button label="Today" variant="ghost" onClick={() => setDate(today())} />
        {canSeeRota && (
          <SegmentedControl label="View" value={view} onChange={(v) => setView(v as View)}>
            <SegmentedControlItem value="day" label="Day" />
            <SegmentedControlItem value="week" label="Week" />
            <SegmentedControlItem value="list" label="List" />
          </SegmentedControl>
        )}
      </HStack>
      <Loaded query={visits} rows={10}>
        {(items) =>
          view === 'list' ? (
            <AppointmentTable label={`Appointments on ${showDay(date)}`} items={items} empty="No appointments this day" onOpen={setOpenId} hides={['date']} />
          ) : (
            <Grid key={view} siteId={site.id} view={view} days={view === 'week' ? Array.from({ length: 7 }, (_, i) => addDays(from, i)) : [date]} items={items} onOpen={setOpenId} onBook={canBook ? setBooking : undefined} />
          )
        }
      </Loaded>
      {openId && <AppointmentDrawer id={openId} onClose={() => setOpenId(undefined)} />}
      {booking && <BookAppointment siteId={site.id} slot={booking} onClose={() => setBooking(undefined)} />}
    </Page>
  );
}

type GridProps = {
  siteId: string;
  view: 'day' | 'week';
  days: ReturnType<typeof today>[];
  items: Appointment[];
  onOpen: (id: string) => void;
  onBook?: (slot: Partial<Slot>) => void;
};

function Grid({ siteId, view, days, items, onOpen, onBook }: GridProps) {
  const { displayName } = useSession();
  const staff = useStaff();
  const start = monday(days[0]!);
  const rota = useQuery({
    queryKey: ['rota', siteId, start],
    queryFn: () => call(api.GET('/api/rota', { params: { query: { siteId, from: start } } })),
    placeholderData: keepPreviousData,
  });
  const clinicians = (staff.data ?? []).filter((s) => (s.role === 'Doctor' || s.role === 'Nurse') && s.siteIds.includes(siteId) && s.isActive);
  const [chosen, setChosen] = useState<string>();
  const clinician = clinicians.find((c) => c.id === chosen) ?? clinicians.find((c) => c.name === displayName) ?? clinicians[0];

  return (
    <Loaded query={rota} rows={10}>
      {({ shifts, absences }) => {
        const column = (key: string, title: string, clinicianId: string, date: (typeof days)[number], role?: string): Column => {
          const isAway = absences.some((a) => a.userId === clinicianId && a.from <= date && date <= a.to);
          const working = isAway ? [] : shifts.filter((s) => s.userId === clinicianId && s.date === date);
          return {
            key,
            title,
            date,
            clinicianId,
            note: isAway ? 'Away' : working.length === 0 ? 'Not working' : role,
            shifts: working,
            visits: items.filter((v) => v.clinicianId === clinicianId && v.date === date && v.status !== 'Cancelled' && v.status !== 'DidNotAttend'),
          };
        };
        if (view === 'week')
          return !clinician ? (
            <EmptyState title="No clinicians work at this site" headingLevel={2} />
          ) : (
            <>
              <Selector label="Clinician" options={clinicians.map((c) => ({ value: c.id, label: c.name }))} value={clinician.id} onChange={setChosen} width={260} />
              <CalendarGrid
                label={`${clinician.name}, week of ${showDate(days[0]!)}`}
                columns={days.map((d) => column(d, d === today() ? `${showDay(d)} (today)` : showDay(d), clinician.id, d))}
                onOpen={onOpen}
                onBook={onBook}
              />
            </>
          );
        const day = days[0]!;
        const columns = clinicians.map((c) => column(c.id, c.name, c.id, day, c.specialty ?? c.role ?? undefined)).filter((c) => c.shifts.length > 0 || c.visits.length > 0);
        return columns.length === 0 ? (
          <EmptyState title="Nobody is working this day" description="Add shifts on the rota to take bookings." headingLevel={2} />
        ) : (
          <CalendarGrid label={showDay(day)} columns={columns} onOpen={onOpen} onBook={onBook} />
        );
      }}
    </Loaded>
  );
}
