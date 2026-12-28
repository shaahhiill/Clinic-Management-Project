import { Button } from '@astryxdesign/core/Button';
import { Banner } from '@astryxdesign/core/Banner';
import { DrawerHeader } from '@astryxdesign/core/Drawer';
import { HStack, Layout, LayoutContent, VStack } from '@astryxdesign/core/Layout';
import { MetadataList, MetadataListItem } from '@astryxdesign/core/MetadataList';
import { Heading, Text } from '@astryxdesign/core/Text';
import { TextInput } from '@astryxdesign/core/TextInput';
import { useQuery } from '@tanstack/react-query';
import { useState } from 'react';
import { api, call, type Schemas } from '../../api/client';
import { showDate, showDay, showTime, showWhen, today, type ISODate } from '../../app/dates';
import { EditDrawer, useSave } from '../../app/EditDrawer';
import { useCan } from '../../app/session';
import { SideDrawer } from '../../app/SideDrawer';
import { fieldStatus, Loaded, SaveError } from '../../app/states';
import { StartConsultation } from '../consultations/StartConsultation';
import { useSites } from '../organisation/queries';
import { statusWords, typeWords } from './queries';
import { newSlot, SlotFields, toRequest } from './SlotFields';

type Details = Schemas['AppointmentDetails'];
const refresh = ['appointments', 'appointment', 'patient', 'patients'];

/** One appointment and everything that can be done with it. Opened from the calendar, the list, the queue and the record. */
export function AppointmentDrawer({ id, onClose }: { id: string; onClose: () => void }) {
  const [doing, setDoing] = useState<'move' | 'cancel'>();
  const details = useQuery({
    queryKey: ['appointment', id],
    queryFn: () => call(api.GET('/api/appointments/{id}', { params: { path: { id } } })),
  });
  if (details.data && doing === 'move') return <Move details={details.data} onClose={onClose} />;
  if (details.data && doing === 'cancel') return <Cancel details={details.data} onClose={onClose} />;
  return (
    <SideDrawer onOpenChange={(open) => !open && onClose()} label="Appointment" width={440}>
      <Layout
        header={<DrawerHeader title="Appointment" onOpenChange={(open) => !open && onClose()} />}
        content={
          <LayoutContent>
            <Loaded query={details}>{(d) => <Body details={d} onDo={setDoing} />}</Loaded>
          </LayoutContent>
        }
      />
    </SideDrawer>
  );
}

function Body({ details, onDo }: { details: Details; onDo: (what: 'move' | 'cancel') => void }) {
  const { appointment: a, reason, outsideRotaReason, changes } = details;
  const can = useCan();
  const room = useSites().data?.flatMap((s) => s.rooms).find((r) => r.id === a.roomId);
  const path = { params: { path: { id: a.id } } };
  const arrive = useSave(() => call(api.POST('/api/appointments/{id}/arrive', path)), { refresh, message: 'Checked in' });
  const missed = useSave(() => call(api.POST('/api/appointments/{id}/did-not-attend', path)), { refresh, message: 'Marked as did not attend' });

  const isBooked = a.status === 'Scheduled';
  const isToday = a.date === today();
  const hasStarted = `${a.date}T${a.start}` <= `${today()}T${new Date().toLocaleTimeString('en-GB', { timeZone: 'Europe/London' })}`;
  const canChange = can('AppointmentsWrite') && a.canOpen;

  return (
    <VStack gap={5}>
      <VStack gap={1}>
        <Heading level={3}>{a.patient}</Heading>
        <Text>
          Born {showDate(a.dateOfBirth)}, {a.clinicId}
        </Text>
      </VStack>
      {a.isClinicianAway && <Banner status="warning" title={`${a.clinician} is away that day`} description="Move this appointment or cancel it." />}
      <MetadataList>
        <MetadataListItem label="When">
          {showDay(a.date)}, {showTime(a.start)} to {showTime(a.end)}
        </MetadataListItem>
        <MetadataListItem label="With">{a.clinician}</MetadataListItem>
        <MetadataListItem label="Room">{room?.name ?? 'Not set'}</MetadataListItem>
        <MetadataListItem label="Type">{typeWords[a.type]}</MetadataListItem>
        <MetadataListItem label="Status">{statusWords[a.status]}</MetadataListItem>
        {reason && <MetadataListItem label="Reason">{reason}</MetadataListItem>}
        {outsideRotaReason && <MetadataListItem label="Outside rota">{outsideRotaReason}</MetadataListItem>}
      </MetadataList>
      <SaveError error={arrive.error ?? missed.error} />
      <HStack gap={2} wrap="wrap">
        <StartConsultation visit={a} />
        {canChange && isBooked && isToday && <Button variant="primary" label="Check in" isLoading={arrive.isPending} onClick={() => arrive.mutate()} />}
        {a.canOpen && can('DemographicsRead') && <Button label="Open record" href={`/patients/${a.patientId}`} />}
        {canChange && isBooked && <Button label="Move" onClick={() => onDo('move')} />}
        {canChange && isBooked && hasStarted && <Button label="Did not attend" isLoading={missed.isPending} onClick={() => missed.mutate()} />}
        {canChange && (isBooked || a.status === 'Arrived') && <Button label="Cancel appointment" onClick={() => onDo('cancel')} />}
      </HStack>
      {changes.length > 0 && (
        <VStack gap={2}>
          <Heading level={4}>Changes</Heading>
          {changes.map((c) => (
            <Text key={c.at}>
              {statusWords[c.to]}, {showWhen(c.at)}, {c.by}
              {c.reason && `: ${c.reason}`}
            </Text>
          ))}
        </VStack>
      )}
    </VStack>
  );
}

function Move({ details: { appointment: a, siteId, outsideRotaReason, version }, onClose }: { details: Details; onClose: () => void }) {
  const minutes = (t: string) => Number(t.slice(0, 2)) * 60 + Number(t.slice(3, 5));
  const [slot, setSlot] = useState(() =>
    newSlot({
      clinicianId: a.clinicianId,
      roomId: a.roomId,
      date: a.date as ISODate,
      start: a.start,
      minutes: minutes(a.end) - minutes(a.start),
      isOutsideRota: !!outsideRotaReason,
      outsideRotaReason: outsideRotaReason ?? '',
    }),
  );
  const save = useSave(() => call(api.PUT('/api/appointments/{id}/slot', { params: { path: { id: a.id } }, body: { slot: toRequest(slot), version } })), {
    refresh,
    message: 'Appointment moved',
    onDone: onClose,
  });
  return (
    <EditDrawer title="Move appointment" save={save} submitLabel="Move appointment" onClose={onClose}>
      <Text>
        {a.patient}, now {showDay(a.date)} at {showTime(a.start)} with {a.clinician}
      </Text>
      <SlotFields siteId={siteId} value={slot} onChange={setSlot} error={save.error} except={a.id} />
    </EditDrawer>
  );
}

function Cancel({ details: { appointment: a }, onClose }: { details: Details; onClose: () => void }) {
  const [reason, setReason] = useState('');
  const save = useSave(() => call(api.POST('/api/appointments/{id}/cancel', { params: { path: { id: a.id } }, body: { reason } })), {
    refresh,
    message: 'Appointment cancelled',
    onDone: onClose,
  });
  return (
    <EditDrawer title="Cancel appointment" save={save} submitLabel="Cancel appointment" onClose={onClose}>
      <Text>
        {a.patient}, {showDay(a.date)} at {showTime(a.start)} with {a.clinician}
      </Text>
      <TextInput label="Reason" value={reason} onChange={setReason} status={fieldStatus(save.error, 'reason')} hasAutoFocus />
    </EditDrawer>
  );
}
