import { DateInput } from '@astryxdesign/core/DateInput';
import { Selector } from '@astryxdesign/core/Selector';
import { Switch } from '@astryxdesign/core/Switch';
import { TextInput } from '@astryxdesign/core/TextInput';
import { TimeInput } from '@astryxdesign/core/TimeInput';
import { createISOTimeString } from '@astryxdesign/core/utils';
import { useQuery } from '@tanstack/react-query';
import { api, call, type Schemas } from '../../api/client';
import { showTime, today, type ISODate } from '../../app/dates';
import { useCan } from '../../app/session';
import { fieldStatus } from '../../app/states';
import { useSites, useStaff } from '../organisation/queries';

export type Slot = {
  clinicianId?: string;
  roomId: string | null;
  date?: ISODate;
  start?: string;
  minutes: number;
  isOutsideRota: boolean;
  outsideRotaReason: string;
};

export const newSlot = (from: Partial<Slot> = {}): Slot => ({
  roomId: null,
  date: today(),
  minutes: 15,
  isOutsideRota: false,
  outsideRotaReason: '',
  ...from,
});

export const toRequest = (s: Slot): Schemas['SlotRequest'] => ({
  clinicianId: s.clinicianId!,
  roomId: s.roomId,
  date: s.date!,
  start: s.start && `${showTime(s.start)}:00`,
  minutes: s.minutes,
  outsideRotaReason: s.isOutsideRota ? s.outsideRotaReason : null,
}) as Schemas['SlotRequest'];

const lengths = [10, 15, 20, 30, 45, 60, 90, 120];

type Props = {
  siteId: string;
  value: Slot;
  onChange: (value: Slot) => void;
  error: Error | null;
  /** The appointment being moved. Its own time counts as free. */
  except?: string;
};

export function SlotFields({ siteId, value: slot, onChange, error, except }: Props) {
  const canOverride = useCan()('AppointmentsOverrideRota');
  const staff = useStaff();
  const rooms = useSites().data?.find((s) => s.id === siteId)?.rooms.filter((r) => r.isActive) ?? [];
  const free = useQuery({
    queryKey: ['appointments', 'free', siteId, slot.date, slot.minutes, except],
    queryFn: () => call(api.GET('/api/appointments/free', { params: { query: { siteId, date: slot.date!, minutes: slot.minutes, except } } })),
    enabled: !!slot.date,
    staleTime: 0,
  });
  const change = (next: Partial<Slot>) => onChange({ ...slot, ...next });
  const status = (field: string) => fieldStatus(error, `slot.${field}`);
  const needed = (isMissing: boolean, message: string) => (error && isMissing ? ({ type: 'error', message } as const) : undefined);

  const clinicians = (staff.data ?? []).filter((s) => (s.role === 'Doctor' || s.role === 'Nurse') && s.isActive && s.siteIds.includes(siteId));
  const timesOf = (id?: string) => free.data?.find((f) => f.clinicianId === id)?.times ?? [];
  const times = timesOf(slot.clinicianId);

  return (
    <>
      <DateInput label="Date" min={today()} weekStartsOn="mon" value={slot.date} onChange={(date) => change({ date, start: undefined })} />
      <Selector
        label="Length"
        options={lengths.map((m) => ({ value: String(m), label: `${m} minutes` }))}
        value={String(slot.minutes)}
        onChange={(v) => change({ minutes: Number(v) })}
      />
      <Selector
        label="Clinician"
        options={clinicians.map((c) => {
          const count = timesOf(c.id).length;
          return {
            value: c.id,
            label: c.name,
            description: [c.specialty, free.data && (count ? `${count} free times` : 'no free times that day')].filter(Boolean).join(', '),
          };
        })}
        value={slot.clinicianId}
        onChange={(clinicianId) => change({ clinicianId, start: undefined })}
        status={status('clinicianId') ?? needed(!slot.clinicianId, 'Choose a clinician.')}
      />
      {slot.isOutsideRota ? (
        <>
          <TimeInput
            label="Time"
            hourFormat="24h"
            value={slot.start ? (createISOTimeString(showTime(slot.start)) ?? undefined) : undefined}
            onChange={(start) => change({ start })}
            status={status('start') ?? needed(!slot.start, 'Enter a time.')}
          />
          <TextInput
            label="Reason for booking outside the rota"
            value={slot.outsideRotaReason}
            onChange={(outsideRotaReason) => change({ outsideRotaReason })}
            status={status('outsideRotaReason')}
          />
        </>
      ) : (
        <Selector
          label="Time"
          options={times.map((t) => ({ value: t, label: showTime(t) }))}
          // A time that is no longer free is dropped, so it cannot be sent by mistake.
          value={times.includes(slot.start ?? '') ? slot.start : undefined}
          onChange={(start) => change({ start })}
          isLoading={free.isFetching && !free.data}
          emptyText={slot.clinicianId ? 'No free times. Try another day or clinician.' : 'Choose a clinician first.'}
          status={status('start') ?? status('outsideRotaReason') ?? needed(!times.includes(slot.start ?? ''), 'Choose a time.')}
        />
      )}
      {canOverride && (
        <Switch label="Book outside the rota" value={slot.isOutsideRota} onChange={(isOutsideRota) => change({ isOutsideRota })} />
      )}
      <Selector
        label="Room"
        description="Left empty, it uses the room on the rota."
        options={rooms.map((r) => ({ value: r.id, label: r.name }))}
        value={slot.roomId}
        onChange={(roomId) => change({ roomId })}
        hasClear
        isOptional
        status={status('roomId')}
      />
    </>
  );
}
