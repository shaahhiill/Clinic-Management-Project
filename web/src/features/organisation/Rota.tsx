import { AlertDialog } from '@astryxdesign/core/AlertDialog';
import { Button } from '@astryxdesign/core/Button';
import { CheckboxList, CheckboxListItem } from '@astryxdesign/core/CheckboxList';
import { DateInput } from '@astryxdesign/core/DateInput';
import { EmptyState } from '@astryxdesign/core/EmptyState';
import { IconButton } from '@astryxdesign/core/IconButton';
import { HStack, VStack } from '@astryxdesign/core/Layout';
import { NumberInput } from '@astryxdesign/core/NumberInput';
import { Selector } from '@astryxdesign/core/Selector';
import { Table, TableBody, TableCell, TableHeader, TableHeaderCell, TableRow } from '@astryxdesign/core/Table';
import { Text } from '@astryxdesign/core/Text';
import { useToast } from '@astryxdesign/core/Toast';
import { TimeInput } from '@astryxdesign/core/TimeInput';
import { createISOTimeString } from '@astryxdesign/core/utils';
import { ChevronLeftIcon, ChevronRightIcon } from '@heroicons/react/24/outline';
import { useQuery } from '@tanstack/react-query';
import { useState } from 'react';
import { api, call, type Schemas } from '../../api/client';
import { addDays, monday, showDate, showDay, showTime, today, type ISODate } from '../../app/dates';
import { EditDrawer, useSave } from '../../app/EditDrawer';
import { Page } from '../../app/Page';
import { useCan } from '../../app/session';
import { useSite } from '../../app/site';
import { fieldStatus, Loaded } from '../../app/states';
import { useSites, useStaff } from './queries';

type Shift = Schemas['ShiftResponse'];
type Absence = Schemas['AbsenceResponse'];
type Removing = { shift: Shift } | { absence: Absence };

const absenceWords = { AnnualLeave: 'Annual leave', Sickness: 'Sickness', Training: 'Training', Other: 'Other' } as const;
const absenceOptions = Object.entries(absenceWords).map(([value, label]) => ({ value, label }));

export function Rota() {
  const site = useSite();
  if (!site)
    return (
      <Page title="Rota">
        <EmptyState title="No site to show" description="You have not been assigned to an open site." headingLevel={2} />
      </Page>
    );
  return <SiteRota key={site.id} site={site} />;
}

function SiteRota({ site }: { site: Schemas['SiteName'] }) {
  const canEdit = useCan()('OrganisationWrite');
  const [from, setFrom] = useState(() => monday(today()));
  const [adding, setAdding] = useState<'shift' | 'absence'>();
  const [removing, setRemoving] = useState<Removing>();
  const staff = useStaff();
  const sites = useSites();
  const rota = useQuery({
    queryKey: ['rota', site.id, from],
    queryFn: () => call(api.GET('/api/rota', { params: { query: { siteId: site.id, from } } })),
  });
  const days = Array.from({ length: 7 }, (_, i) => addDays(from, i));
  const people = (staff.data ?? []).filter((s) => s.siteIds.includes(site.id) && s.isActive);
  const roomName = (id: string | null) => sites.data?.flatMap((s) => s.rooms).find((r) => r.id === id)?.name;

  return (
    <Page
      title={`Rota, ${site.name}`}
      actions={
        canEdit && (
          <HStack gap={2}>
            <Button label="Add absence" onClick={() => setAdding('absence')} />
            <Button label="Add shifts" variant="primary" onClick={() => setAdding('shift')} />
          </HStack>
        )
      }
    >
      <HStack gap={2} vAlign="center">
        <IconButton label="Previous week" variant="ghost" icon={<ChevronLeftIcon />} onClick={() => setFrom(addDays(from, -7))} />
        <IconButton label="Next week" variant="ghost" icon={<ChevronRightIcon />} onClick={() => setFrom(addDays(from, 7))} />
        <Text weight="medium" aria-live="polite">
          Week of {showDate(from)}
        </Text>
        <Button label="This week" variant="ghost" size="sm" onClick={() => setFrom(monday(today()))} />
      </HStack>
      <Loaded query={rota}>
        {({ shifts, absences }) =>
          staff.data && people.length === 0 ? (
            <EmptyState title="Nobody works at this site yet" description="Add the site to someone's staff record first." headingLevel={2} />
          ) : (
            <Table density="compact" dividers="grid" aria-label={`Rota for the week of ${showDate(from)}`} verticalAlign="top">
              <TableHeader>
                <TableRow>
                  <TableHeaderCell style={{ width: 170 }}>Person</TableHeaderCell>
                  {days.map((d) => (
                    <TableHeaderCell key={d}>
                      {showDay(d)}
                      {d === today() && ' (today)'}
                    </TableHeaderCell>
                  ))}
                </TableRow>
              </TableHeader>
              <TableBody>
                {people.map((p) => (
                  <TableRow key={p.id}>
                    <TableCell>
                      <VStack>
                        <Text weight="medium">{p.name}</Text>
                        <Text type="supporting">{p.jobTitle ?? p.role}</Text>
                      </VStack>
                    </TableCell>
                    {days.map((d) => {
                      const absence = absences.find((a) => a.userId === p.id && a.from <= d && d <= a.to);
                      return (
                        <TableCell key={d}>
                          <VStack gap={1} hAlign="start">
                            {absence && (
                              <Entry
                                text={absence.type ? `Away: ${absenceWords[absence.type]}` : 'Away'}
                                about={`${p.name}, ${showDay(d)}`}
                                onRemove={canEdit ? () => setRemoving({ absence }) : undefined}
                              />
                            )}
                            {shifts
                              .filter((s) => s.userId === p.id && s.date === d)
                              .map((s) => (
                                <Entry
                                  key={s.id}
                                  text={`${showTime(s.start)}–${showTime(s.end)}`}
                                  detail={roomName(s.roomId)}
                                  isOff={!!absence}
                                  about={`${p.name}, ${showDay(d)}`}
                                  onRemove={canEdit ? () => setRemoving({ shift: s }) : undefined}
                                />
                              ))}
                          </VStack>
                        </TableCell>
                      );
                    })}
                  </TableRow>
                ))}
              </TableBody>
            </Table>
          )
        }
      </Loaded>
      {adding === 'shift' && <ShiftForm siteId={site.id} week={from} people={people} onClose={() => setAdding(undefined)} />}
      {adding === 'absence' && <AbsenceForm people={people} onClose={() => setAdding(undefined)} />}
      {removing && <Remove item={removing} name={staff.data?.find((s) => s.id === userOf(removing))?.name} onClose={() => setRemoving(undefined)} />}
    </Page>
  );
}

const userOf = (item: Removing) => ('shift' in item ? item.shift.userId : item.absence.userId);

type EntryProps = { text: string; detail?: string; isOff?: boolean; about: string; onRemove?: () => void };

/** One shift or absence. A manager can press it to remove it. */
function Entry({ text, detail, isOff, about, onRemove }: EntryProps) {
  const body = (
    <VStack hAlign="start">
      <Text hasTabularNumbers color={isOff ? 'secondary' : 'primary'} hasStrikethrough={isOff}>
        {text}
      </Text>{' '}
      {detail && <Text type="supporting">{detail}</Text>}
    </VStack>
  );
  if (!onRemove) return body;
  return (
    <Button
      variant="ghost"
      size="sm"
      label={`${text}${detail ? ` ${detail}` : ''}, ${about}. Remove`}
      onClick={onRemove}
      style={{ height: 'auto', paddingInline: 'var(--spacing-1)', textAlign: 'start' }}
    >
      {body}
    </Button>
  );
}

function Remove({ item, name, onClose }: { item: Removing; name?: string; onClose: () => void }) {
  const isShift = 'shift' in item;
  const remove = useSave(
    () =>
      isShift
        ? call(api.DELETE('/api/rota/shifts/{id}', { params: { path: { id: item.shift.id } } }))
        : call(api.DELETE('/api/rota/absences/{id}', { params: { path: { id: item.absence.id } } })),
    { refresh: ['rota'], message: isShift ? 'Shift removed' : 'Absence removed', onDone: onClose },
  );
  const what = isShift
    ? `${showDay(item.shift.date)}, ${showTime(item.shift.start)} to ${showTime(item.shift.end)}`
    : `${showDate(item.absence.from)} to ${showDate(item.absence.to)}`;
  return (
    <AlertDialog
      isOpen
      onOpenChange={(open) => !open && onClose()}
      title={isShift ? 'Remove this shift?' : 'Remove this absence?'}
      description={remove.error?.message ?? `${name}: ${what}.`}
      cancelLabel="Keep"
      actionLabel="Remove"
      isActionLoading={remove.isPending}
      onAction={() => remove.mutate()}
    />
  );
}

type Person = Schemas['StaffListItem'];
const personOptions = (people: Person[]) => people.map((p) => ({ value: p.id, label: p.name }));
const dayNames = ['Monday', 'Tuesday', 'Wednesday', 'Thursday', 'Friday', 'Saturday', 'Sunday'];

function ShiftForm({ siteId, week, people, onClose }: { siteId: string; week: ISODate; people: Person[]; onClose: () => void }) {
  const rooms = useSites().data?.find((s) => s.id === siteId)?.rooms.filter((r) => r.isActive) ?? [];
  const [userId, setUserId] = useState<string>();
  const [roomId, setRoomId] = useState<string | null>(null);
  const [days, setDays] = useState<string[]>(['0', '1', '2', '3', '4']);
  const [weeks, setWeeks] = useState(1);
  const [start, setStart] = useState(createISOTimeString('09:00')!);
  const [end, setEnd] = useState(createISOTimeString('17:00')!);
  const dates = Array.from({ length: weeks }, (_, w) => days.map((d) => addDays(week, w * 7 + Number(d)))).flat();
  const save = useSave(
    () => call(api.POST('/api/rota/shifts', { body: { userId: userId!, siteId, roomId, dates, start: `${showTime(start)}:00`, end: `${showTime(end)}:00` } })),
    { refresh: ['rota'], message: dates.length === 1 ? 'Shift added' : `${dates.length} shifts added`, onDone: onClose },
  );
  return (
    <EditDrawer title="Add shifts" save={save} submitLabel={dates.length === 1 ? 'Add shift' : `Add ${dates.length} shifts`} onClose={onClose}>
      <PersonField people={people} value={userId} onChange={setUserId} error={save.error} />
      <Selector
        label="Room"
        options={rooms.map((r) => ({ value: r.id, label: r.name }))}
        value={roomId}
        onChange={setRoomId}
        hasClear
        isOptional
        status={fieldStatus(save.error, 'roomId')}
      />
      <TimeInput label="Start" hourFormat="24h" value={start} onChange={(v) => v && setStart(v)} />
      <TimeInput label="End" hourFormat="24h" value={end} onChange={(v) => v && setEnd(v)} status={fieldStatus(save.error, 'end')} />
      <CheckboxList label={`Days, starting the week of ${showDate(week)}`} value={days} onChange={setDays} status={fieldStatus(save.error, 'dates')}>
        {dayNames.map((d, i) => (
          <CheckboxListItem key={d} value={String(i)} label={d} />
        ))}
      </CheckboxList>
      <NumberInput label="Repeat for this many weeks" value={weeks} onChange={(v) => setWeeks(v ?? 1)} min={1} max={8} isIntegerOnly />
    </EditDrawer>
  );
}

function AbsenceForm({ people, onClose }: { people: Person[]; onClose: () => void }) {
  const toast = useToast();
  const [userId, setUserId] = useState<string>();
  const [from, setFrom] = useState<ISODate | undefined>(today());
  const [to, setTo] = useState<ISODate | undefined>(today());
  const [type, setType] = useState<keyof typeof absenceWords>('AnnualLeave');
  const save = useSave(() => call(api.POST('/api/rota/absences', { body: { userId: userId!, from: from!, to: to!, type } })), {
    refresh: ['rota', 'appointments'],
    message: 'Absence added',
    onDone: (count) => {
      if (count > 0) toast({ body: count === 1 ? '1 booked appointment now needs moving' : `${count} booked appointments now need moving`, isAutoHide: false });
      onClose();
    },
  });
  return (
    <EditDrawer title="Add absence" save={save} submitLabel="Add absence" onClose={onClose}>
      <PersonField people={people} value={userId} onChange={setUserId} error={save.error} />
      <DateInput label="First day away" value={from} onChange={setFrom} weekStartsOn="mon" status={fieldStatus(save.error, 'from')} />
      <DateInput label="Last day away" value={to} onChange={setTo} weekStartsOn="mon" status={fieldStatus(save.error, 'to')} />
      <Selector
        label="Reason"
        description="Only rota managers can see this."
        options={absenceOptions}
        value={type}
        onChange={(v) => setType(v as typeof type)}
      />
    </EditDrawer>
  );
}

const PersonField = ({ people, value, onChange, error }: { people: Person[]; value?: string; onChange: (v: string) => void; error: Error | null }) => (
  <Selector
    label="Person"
    options={personOptions(people)}
    value={value}
    onChange={onChange}
    status={fieldStatus(error, 'userId') ?? (error && !value ? { type: 'error', message: 'Choose a person.' } : undefined)}
  />
);
