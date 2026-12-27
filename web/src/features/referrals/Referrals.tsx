import { Button } from '@astryxdesign/core/Button';
import { Collapsible } from '@astryxdesign/core/Collapsible';
import { DateInput } from '@astryxdesign/core/DateInput';
import { HStack, VStack } from '@astryxdesign/core/Layout';
import { Switch } from '@astryxdesign/core/Switch';
import { Heading, Text } from '@astryxdesign/core/Text';
import { TextArea } from '@astryxdesign/core/TextArea';
import { TextInput } from '@astryxdesign/core/TextInput';
import { useQuery } from '@tanstack/react-query';
import { useState } from 'react';
import { api, call } from '../../api/client';
import { showDate, showWhen, type ISODate } from '../../app/dates';
import { EditDrawer, useSave } from '../../app/EditDrawer';
import { Part } from '../../app/Page';
import { useCan } from '../../app/session';
import { useSite } from '../../app/site';
import { fieldStatus, Loaded } from '../../app/states';
import { Urgent } from '../labs/queries';
import { forPatient, usePatientId } from '../patients/queries';
import { PatientFollowUps } from './FollowUps';
import { statusWords, type Referral } from './queries';

const refresh = ['patient', 'referrals'];

export function PatientFollowUp() {
  const patientId = usePatientId();
  return (
    <VStack gap={8} maxWidth={920}>
      <PatientFollowUps patientId={patientId} />
      <Referrals patientId={patientId} />
    </VStack>
  );
}

function Referrals({ patientId }: { patientId: string }) {
  const canWrite = useCan()('ReferralsWrite');
  const [isWriting, setIsWriting] = useState(false);
  const list = useQuery({
    queryKey: ['patient', patientId, 'referrals'],
    queryFn: () => call(api.GET('/api/patients/{patientId}/referrals', forPatient(patientId))),
  });
  return (
    <Part title="Referrals" actions={canWrite && <Button label="Write referral" onClick={() => setIsWriting(true)} />}>
      <Loaded query={list} rows={2}>
        {(all) =>
          all.length === 0 ? (
            <Text color="secondary">None written here.</Text>
          ) : (
            <VStack gap={6}>
              {all.map((r) => (
                <Entry key={r.id} patientId={patientId} referral={r} />
              ))}
            </VStack>
          )
        }
      </Loaded>
      {isWriting && <Write patientId={patientId} onClose={() => setIsWriting(false)} />}
    </Part>
  );
}

type Doing = 'sent' | 'booked' | 'close' | 'cancel';

function Entry({ patientId, referral: r }: { patientId: string; referral: Referral }) {
  const can = useCan();
  const [doing, setDoing] = useState<Doing>();
  const canWrite = can('ReferralsWrite');
  const isOpen = r.status === 'Written' || r.status === 'Sent' || r.status === 'Booked';
  const isSent = r.status === 'Sent' || r.status === 'Booked';
  const form = { patientId, referral: r, onClose: () => setDoing(undefined) };
  return (
    <VStack gap={2} as="article" aria-label={r.specialty ?? `Referral, ${showWhen(r.writtenAt)}`}>
      <HStack gap={3} vAlign="center" wrap="wrap">
        <Heading level={3}>{r.specialty ? `${r.specialty}, ${r.destination}` : 'Referral'}</Heading>
        {r.urgency === 'Urgent' && <Urgent />}
      </HStack>
      <Text>
        {statusWords[r.status]}
        {r.status === 'Booked' && ` for ${showDate(r.appointmentOn!)}`}
      </Text>
      <VStack as="ol" gap={1} aria-label="Steps" style={{ listStyle: 'none', margin: 0, padding: 0 }}>
        {r.steps.map((s) => (
          <li key={s.at + s.status}>
            <Text type="supporting">
              {stepWords[s.status]}
              {s.appointmentOn && ` ${showDate(s.appointmentOn)}`}, {showWhen(s.at)}, {s.by}.
            </Text>
            {s.note && <Text style={{ whiteSpace: 'pre-wrap' }}> {s.note}</Text>}
          </li>
        ))}
      </VStack>
      {r.letter && (
        <Collapsible trigger="Letter" defaultIsOpen={false}>
          <Text style={{ whiteSpace: 'pre-wrap' }}>{r.letter}</Text>
        </Collapsible>
      )}
      <HStack gap={2} wrap="wrap">
        {can('ReferralsRead') && <Button size="sm" label="Download letter" href={`/api/patients/${patientId}/referrals/${r.id}/print`} />}
        {canWrite && r.status === 'Written' && <Button size="sm" label="Mark as sent" onClick={() => setDoing('sent')} />}
        {canWrite && isSent && <Button size="sm" label={r.status === 'Booked' ? 'Change appointment' : 'Add appointment'} onClick={() => setDoing('booked')} />}
        {canWrite && isSent && <Button size="sm" label="Close" onClick={() => setDoing('close')} />}
        {canWrite && isOpen && <Button size="sm" variant="ghost" label="Cancel referral" onClick={() => setDoing('cancel')} />}
      </HStack>
      {doing === 'sent' && <Sent {...form} />}
      {doing === 'booked' && <Booked {...form} />}
      {(doing === 'close' || doing === 'cancel') && <Finish {...form} what={doing} />}
    </VStack>
  );
}

const stepWords: Record<Referral['status'], string> = { Written: 'Written', Sent: 'Sent', Booked: 'Appointment on', Closed: 'Closed', Cancelled: 'Cancelled' };

function Write({ patientId, onClose }: { patientId: string; onClose: () => void }) {
  const site = useSite();
  // Made once, so that pressing the button twice saves one letter.
  const [id] = useState(() => crypto.randomUUID());
  const [specialty, setSpecialty] = useState('');
  const [destination, setDestination] = useState('');
  const [letter, setLetter] = useState('');
  const [isUrgent, setIsUrgent] = useState(false);
  const save = useSave(
    () =>
      call(
        api.POST('/api/patients/{patientId}/referrals', {
          ...forPatient(patientId),
          body: { id, siteId: site!.id, urgency: isUrgent ? 'Urgent' : 'Routine', specialty, destination, letter },
        }),
      ),
    { refresh, message: 'Referral saved', onDone: onClose },
  );
  if (!site) return null;
  return (
    <EditDrawer title="Write referral" save={save} submitLabel="Save letter" onClose={onClose}>
      <Text>The patient&apos;s details, allergies and your name are added to the letter. It cannot be edited once saved, and it is not sent for you.</Text>
      <TextInput label="Specialty" value={specialty} onChange={setSpecialty} status={fieldStatus(save.error, 'specialty')} />
      <TextInput label="To" description="Hospital, clinic or person" value={destination} onChange={setDestination} status={fieldStatus(save.error, 'destination')} />
      <Switch label="Urgent" value={isUrgent} onChange={setIsUrgent} />
      <TextArea label="Letter" rows={12} value={letter} onChange={setLetter} status={fieldStatus(save.error, 'letter')} />
    </EditDrawer>
  );
}

type Form = { patientId: string; referral: Referral; onClose: () => void };
const at = ({ patientId, referral }: Form) => ({ params: { path: { patientId, id: referral.id } } });

function Sent(form: Form) {
  const [how, setHow] = useState('');
  const save = useSave(() => call(api.POST('/api/patients/{patientId}/referrals/{id}/sent', { ...at(form), body: { how, version: form.referral.version } })), {
    refresh,
    message: 'Referral marked as sent',
    onDone: form.onClose,
  });
  return (
    <EditDrawer title="Mark as sent" save={save} submitLabel="Mark as sent" onClose={form.onClose}>
      <Text>This records that you have sent the letter. It does not send it.</Text>
      <TextInput label="How it was sent" description="Such as by post" isOptional value={how} onChange={setHow} status={fieldStatus(save.error, 'how')} />
    </EditDrawer>
  );
}

function Booked(form: Form) {
  const [on, setOn] = useState<ISODate | undefined>((form.referral.appointmentOn as ISODate | null) ?? undefined);
  const save = useSave(() => call(api.POST('/api/patients/{patientId}/referrals/{id}/booked', { ...at(form), body: { on: on!, version: form.referral.version } })), {
    refresh,
    message: 'Appointment saved',
    onDone: form.onClose,
  });
  return (
    <EditDrawer title="Appointment with the other service" save={save} onClose={form.onClose}>
      <DateInput label="Date" weekStartsOn="mon" value={on} onChange={setOn} status={fieldStatus(save.error, 'on') ?? (save.error && !on ? { type: 'error', message: 'Choose a date.' } : undefined)} />
    </EditDrawer>
  );
}

function Finish({ what, ...form }: Form & { what: 'close' | 'cancel' }) {
  const [outcome, setOutcome] = useState('');
  const isClosing = what === 'close';
  const save = useSave(
    () => {
      const options = { ...at(form), body: { outcome, version: form.referral.version } };
      return call(isClosing ? api.POST('/api/patients/{patientId}/referrals/{id}/close', options) : api.POST('/api/patients/{patientId}/referrals/{id}/cancel', options));
    },
    { refresh, message: isClosing ? 'Referral closed' : 'Referral cancelled', onDone: form.onClose },
  );
  return (
    <EditDrawer title={isClosing ? 'Close referral' : 'Cancel referral'} save={save} submitLabel={isClosing ? 'Close referral' : 'Cancel referral'} onClose={form.onClose}>
      {!isClosing && form.referral.status !== 'Written' && <Text>The letter has already gone, so tell the other service too.</Text>}
      <TextArea label={isClosing ? 'What came of it' : 'Reason'} value={outcome} onChange={setOutcome} status={fieldStatus(save.error, 'outcome')} />
    </EditDrawer>
  );
}
