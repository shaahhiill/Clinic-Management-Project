import { Button } from '@astryxdesign/core/Button';
import { HStack, VStack } from '@astryxdesign/core/Layout';
import { SegmentedControl, SegmentedControlItem } from '@astryxdesign/core/SegmentedControl';
import { Text } from '@astryxdesign/core/Text';
import { TextInput } from '@astryxdesign/core/TextInput';
import { useState } from 'react';
import { api, call, type Schemas } from '../../api/client';
import { EditDrawer, useSave } from '../../app/EditDrawer';
import { Part } from '../../app/Page';
import { useCan } from '../../app/session';
import { fieldStatus, SaveError } from '../../app/states';

const refresh = ['consultation', 'patient'];

export function Diagnoses({ visit }: { visit: Schemas['ConsultationResponse'] }) {
  const canChange = useCan()('MedicalNotesWrite') && visit.canChangeDiagnoses;
  const [isAdding, setIsAdding] = useState(false);
  return (
    <Part title="Diagnoses" actions={canChange && <Button label="Add diagnosis" onClick={() => setIsAdding(true)} />}>
      {visit.diagnoses.length === 0 && <Text color="secondary">None recorded.</Text>}
      {visit.diagnoses.map((d) => (
        <Entry key={d.id} consultationId={visit.id} diagnosis={d} canRemove={canChange && d.canRemove} />
      ))}
      {isAdding && <Add consultationId={visit.id} onClose={() => setIsAdding(false)} />}
    </Part>
  );
}

function Entry({ consultationId: id, diagnosis: d, canRemove }: { consultationId: string; diagnosis: Schemas['DiagnosisItem']; canRemove: boolean }) {
  const remove = useSave(() => call(api.DELETE('/api/consultations/{id}/diagnoses/{diagnosisId}', { params: { path: { id, diagnosisId: d.id } } })), {
    refresh,
    message: `${d.description} removed`,
  });
  return (
    <VStack gap={1}>
      <HStack gap={2} hAlign="between" vAlign="center">
        <Text>
          {d.description} ({d.certainty.toLowerCase()}){d.code && `, ${d.code}`}
        </Text>
        {canRemove && (
          <Button size="sm" variant="ghost" label={`Remove ${d.description}`} isLoading={remove.isPending} onClick={() => remove.mutate()}>
            Remove
          </Button>
        )}
      </HStack>
      <SaveError error={remove.error} />
    </VStack>
  );
}

function Add({ consultationId, onClose }: { consultationId: string; onClose: () => void }) {
  const [description, setDescription] = useState('');
  const [code, setCode] = useState('');
  const [certainty, setCertainty] = useState<Schemas['Certainty']>('Suspected');
  const save = useSave(
    () => call(api.POST('/api/consultations/{id}/diagnoses', { params: { path: { id: consultationId } }, body: { description, code, certainty } })),
    { refresh, message: `${description} added`, onDone: onClose },
  );
  return (
    <EditDrawer title="Add diagnosis" save={save} submitLabel="Add diagnosis" onClose={onClose}>
      <TextInput label="Diagnosis" value={description} onChange={setDescription} status={fieldStatus(save.error, 'description')} autoComplete="off" />
      <SegmentedControl label="Certainty" value={certainty} onChange={(v) => setCertainty(v as typeof certainty)}>
        <SegmentedControlItem value="Suspected" label="Suspected" />
        <SegmentedControlItem value="Confirmed" label="Confirmed" />
      </SegmentedControl>
      <TextInput label="Code" description="If your clinic uses a coding system. It is not checked." value={code} onChange={setCode} isOptional autoComplete="off" />
    </EditDrawer>
  );
}
