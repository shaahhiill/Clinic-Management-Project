import { Button } from '@astryxdesign/core/Button';
import { HStack, VStack } from '@astryxdesign/core/Layout';
import { Heading, Text } from '@astryxdesign/core/Text';
import { TextInput } from '@astryxdesign/core/TextInput';
import { useQuery } from '@tanstack/react-query';
import { useState } from 'react';
import { api, call, type Schemas } from '../../api/client';
import { showDate, showWhen } from '../../app/dates';
import { EditDrawer, useSave } from '../../app/EditDrawer';
import { Part } from '../../app/Page';
import { useCan } from '../../app/session';
import { fieldStatus, Loaded, SaveError } from '../../app/states';
import { forPatient, usePatientId } from '../patients/queries';
import { GiveStock } from '../stock/GiveStock';

type Prescription = Schemas['PrescriptionResponse'];

export const Medicines = () => (
  <VStack maxWidth={920}>
    <PrescriptionList patientId={usePatientId()} />
  </VStack>
);

/** In a consultation, `consultationId` links the new prescription to the visit and only current medicines are listed. */
export function PrescriptionList({ patientId, consultationId }: { patientId: string; consultationId?: string }) {
  const canPrescribe = useCan()('PrescriptionsWrite');
  const list = useQuery({
    queryKey: ['patient', patientId, 'prescriptions'],
    queryFn: () => call(api.GET('/api/patients/{patientId}/prescriptions', forPatient(patientId))),
  });
  const prescribe = canPrescribe && (
    <Button
      label="Prescribe"
      variant={consultationId ? 'secondary' : 'primary'}
      href={`/patients/${patientId}/medicines/new${consultationId ? `?visit=${consultationId}` : ''}`}
    />
  );
  return (
    <Loaded query={list} rows={3}>
      {(all) => {
        const current = all.filter((p) => p.isCurrent);
        const past = all.filter((p) => !p.isCurrent);
        return (
          <VStack gap={8}>
            <Part title="Current medicines" actions={prescribe}>
              {current.length === 0 && <Text color="secondary">None prescribed here. Ask about medicines from elsewhere.</Text>}
              {current.map((p) => (
                <Entry key={p.id} patientId={patientId} prescription={p} isCompact={!!consultationId} />
              ))}
            </Part>
            {!consultationId && past.length > 0 && (
              <Part title="Past and cancelled">
                {past.map((p) => (
                  <Entry key={p.id} patientId={patientId} prescription={p} />
                ))}
              </Part>
            )}
          </VStack>
        );
      }}
    </Loaded>
  );
}

function Entry({ patientId, prescription: p, isCompact }: { patientId: string; prescription: Prescription; isCompact?: boolean }) {
  const canPrescribe = useCan()('PrescriptionsWrite');
  const canGive = useCan()('StockWrite');
  const [isCancelling, setIsCancelling] = useState(false);
  const [isGiving, setIsGiving] = useState(false);
  const next = p.repeatsIssued + 1;
  const repeat = useSave(
    () => call(api.POST('/api/patients/{patientId}/prescriptions/{id}/repeats', { params: { path: { patientId, id: p.id } }, body: { number: next } })),
    { refresh: ['patient'], message: `Repeat ${next} of ${p.repeatsAllowed} issued` },
  );
  return (
    <VStack gap={2} as="article" aria-label={p.items.map((i) => i.medicine).join(', ')} style={{ borderBlockEnd: '1px solid var(--color-border)', paddingBlockEnd: 'var(--spacing-3)' }}>
      {p.items.map((i) => (
        <VStack key={i.medicine}>
          <Heading level={3}>{i.medicine}</Heading>
          <Text>
            {[i.dose, i.frequency, i.route.toLowerCase(), i.durationDays ? `for ${i.durationDays} days` : 'continuing', i.quantity].join(', ')}
            {i.instructions && `. ${i.instructions}`}
          </Text>
          {i.overrideReasons.map((r) => (
            <Text key={r}>Allergy: {r}</Text>
          ))}
        </VStack>
      ))}
      <Text type="supporting">
        {p.prescriber}, {showWhen(p.issuedAt)}.
        {p.repeatsAllowed > 0 && ` Repeats: ${p.repeatsIssued} of ${p.repeatsAllowed} issued. Review by ${showDate(p.reviewDate!)}.`}
        {p.cancelReason && ` Cancelled: ${p.cancelReason}`}
      </Text>
      {p.supplies.map((s) => (
        <Text key={s.at + s.batch} type="supporting">
          Given from stock: {s.quantity} {s.unit} of {s.medicine}, batch {s.batch}, {s.by}, {showWhen(s.at)}.
        </Text>
      ))}
      <SaveError error={repeat.error} />
      {!isCompact && (
        <HStack gap={2} wrap="wrap">
          {canPrescribe && p.repeatsAllowed > 0 && !p.whyNoRepeat && (
            <Button size="sm" label={`Issue repeat ${next} of ${p.repeatsAllowed}`} isLoading={repeat.isPending} onClick={() => repeat.mutate()} />
          )}
          {canGive && p.isCurrent && <Button size="sm" label="Give from stock" onClick={() => setIsGiving(true)} />}
          <Button size="sm" label="Download to print" href={`/api/patients/${patientId}/prescriptions/${p.id}/print`} />
          {canPrescribe && !p.cancelReason && <Button size="sm" variant="ghost" label="Cancel prescription" onClick={() => setIsCancelling(true)} />}
        </HStack>
      )}
      {!isCompact && canPrescribe && p.whyNoRepeat && p.repeatsAllowed > 0 && !p.cancelReason && <Text>{p.whyNoRepeat}</Text>}
      {isGiving && <GiveStock patientId={patientId} prescriptionId={p.id} onClose={() => setIsGiving(false)} />}
      {isCancelling && <Cancel patientId={patientId} id={p.id} onClose={() => setIsCancelling(false)} />}
    </VStack>
  );
}

function Cancel({ patientId, id, onClose }: { patientId: string; id: string; onClose: () => void }) {
  const [reason, setReason] = useState('');
  const save = useSave(
    () => call(api.POST('/api/patients/{patientId}/prescriptions/{id}/cancel', { params: { path: { patientId, id } }, body: { reason } })),
    { refresh: ['patient'], message: 'Prescription cancelled', onDone: onClose },
  );
  return (
    <EditDrawer title="Cancel prescription" save={save} submitLabel="Cancel prescription" onClose={onClose}>
      <Text>It stays in the record with your reason. This does not recall a printed copy, so tell the patient and the pharmacy.</Text>
      <TextInput label="Reason" value={reason} onChange={setReason} status={fieldStatus(save.error, 'reason')} />
    </EditDrawer>
  );
}
