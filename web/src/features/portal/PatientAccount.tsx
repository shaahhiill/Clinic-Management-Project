import { Button } from '@astryxdesign/core/Button';
import { HStack } from '@astryxdesign/core/Layout';
import { RadioList, RadioListItem } from '@astryxdesign/core/RadioList';
import { Text } from '@astryxdesign/core/Text';
import { useQuery } from '@tanstack/react-query';
import { useState } from 'react';
import { api, call, type Schemas } from '../../api/client';
import { showWhen } from '../../app/dates';
import { EditDrawer, useSave } from '../../app/EditDrawer';
import { Part } from '../../app/Page';
import { fieldStatus, Loaded, SaveError } from '../../app/states';
import { forPatient } from '../patients/queries';

const checks: Record<Schemas['IdentityCheck'], string> = {
  Passport: 'Passport',
  DrivingLicence: 'Driving licence',
  OtherPhotoId: 'Another photo ID',
  KnownToStaff: 'Known personally to a member of staff',
};
const refresh = ['patient'];

/** For reception: the patient's own login. */
export function PatientAccount({ patientId }: { patientId: string }) {
  const [doing, setDoing] = useState<'invite' | 'end'>();
  const close = () => setDoing(undefined);
  const status = useQuery({
    queryKey: ['patient', patientId, 'portal'],
    queryFn: () => call(api.GET('/api/patients/{patientId}/portal', forPatient(patientId))),
  });
  const link = useSave(() => call(api.POST('/api/patients/{patientId}/portal/send-link', forPatient(patientId))), { refresh, message: 'A new link is on its way' });
  const account = status.data?.account;
  return (
    <Part
      title="Patient portal"
      actions={
        account ? (
          <HStack gap={2} wrap="wrap">
            <Button label="Send a new link" isLoading={link.isPending} onClick={() => link.mutate()} />
            <Button label="Close account" variant="ghost" onClick={() => setDoing('end')} />
          </HStack>
        ) : (
          status.data?.email && <Button label="Invite patient" onClick={() => setDoing('invite')} />
        )
      }
    >
      <Loaded query={status} rows={1}>
        {({ account: a, email }) =>
          a ? (
            <Text>
              {a.email} {a.hasSignedIn ? 'can sign in' : 'has been invited but has not chosen a password yet'}. Identity checked by {a.invitedBy}, {showWhen(a.invitedAt)}: {checks[a.identityCheck].toLowerCase()}.
            </Text>
          ) : (
            <Text>{email ? 'No account. With one, the patient can see their own appointments, medicines, released results and invoices.' : 'To invite this patient, add their email address to their details.'}</Text>
          )
        }
      </Loaded>
      <SaveError error={link.error} />
      {doing === 'invite' && status.data?.email && <Invite patientId={patientId} email={status.data.email} onClose={close} />}
      {doing === 'end' && <End patientId={patientId} onClose={close} />}
    </Part>
  );
}

function Invite({ patientId, email, onClose }: { patientId: string; email: string; onClose: () => void }) {
  const [identityCheck, setCheck] = useState<Schemas['IdentityCheck']>();
  const save = useSave(() => call(api.POST('/api/patients/{patientId}/portal', { ...forPatient(patientId), body: { identityCheck: identityCheck! } })), {
    refresh,
    message: 'Invitation on its way',
    onDone: onClose,
  });
  return (
    <EditDrawer title="Invite patient" save={save} submitLabel="Send invitation" onClose={onClose}>
      <Text>
        Whoever reads mail sent to {email} will be able to see this patient&apos;s record. Do this only with the patient in front of you. Read the address back to them, and check who they are.
      </Text>
      <RadioList
        label="How did you check who they are?"
        description="Do not write down the document's number."
        value={identityCheck ?? ''}
        onChange={(v) => setCheck(v as Schemas['IdentityCheck'])}
        status={fieldStatus(save.error, 'identityCheck') ?? (save.error && !identityCheck ? { type: 'error', message: 'Choose one.' } : undefined)}
      >
        {Object.entries(checks).map(([value, label]) => (
          <RadioListItem key={value} value={value} label={label} />
        ))}
      </RadioList>
    </EditDrawer>
  );
}

function End({ patientId, onClose }: { patientId: string; onClose: () => void }) {
  const save = useSave(() => call(api.POST('/api/patients/{patientId}/portal/end', forPatient(patientId))), { refresh, message: 'Account closed', onDone: onClose });
  return (
    <EditDrawer title="Close account" save={save} submitLabel="Close account" onClose={onClose}>
      <Text>The patient is signed out now and cannot sign in again. Their record does not change. To come back, they need a new invitation in person.</Text>
    </EditDrawer>
  );
}
