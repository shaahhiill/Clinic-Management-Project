import { AlertDialog } from '@astryxdesign/core/AlertDialog';
import { Button } from '@astryxdesign/core/Button';
import { EmptyState } from '@astryxdesign/core/EmptyState';
import { HStack, VStack } from '@astryxdesign/core/Layout';
import { NumberInput } from '@astryxdesign/core/NumberInput';
import { Selector } from '@astryxdesign/core/Selector';
import { pixel, proportional, Table } from '@astryxdesign/core/Table';
import { Text } from '@astryxdesign/core/Text';
import { TextArea } from '@astryxdesign/core/TextArea';
import { TextInput } from '@astryxdesign/core/TextInput';
import { useQuery } from '@tanstack/react-query';
import { useState } from 'react';
import { api, call, type Schemas } from '../../api/client';
import { showWhen } from '../../app/dates';
import { EditDrawer, useSave } from '../../app/EditDrawer';
import { Part } from '../../app/Page';
import { useCan } from '../../app/session';
import { fieldStatus, Loaded } from '../../app/states';
import { VitalsPart } from '../consultations/Vitals';
import { forPatient, useBanner, usePatientId } from './queries';

type Allergy = Schemas['AllergyResponse'];
type Entry = Schemas['HistoryItem'];

export const History = () => (
  <VStack gap={8} maxWidth={920}>
    <Allergies />
    <Conditions />
    <VitalsPart patientId={usePatientId()} />
  </VStack>
);

function Allergies() {
  const patientId = usePatientId();
  const patient = useBanner(patientId).data!;
  const canEdit = useCan()('AllergiesWrite');
  const [editing, setEditing] = useState<'new' | 'none' | Allergy>();
  const close = () => setEditing(undefined);
  const none = useSave(() => call(api.POST('/api/patients/{patientId}/allergies/none-known', forPatient(patientId))), {
    refresh: ['patient'],
    message: 'Recorded: no known allergies',
    onDone: close,
  });
  return (
    <Part
      title="Allergies"
      actions={
        canEdit && (
          <HStack gap={2}>
            {patient.allergyStatus === 'NotRecorded' && <Button label="No known allergies" onClick={() => setEditing('none')} />}
            <Button label="Add allergy" onClick={() => setEditing('new')} />
          </HStack>
        )
      }
    >
      {patient.allergyStatus === 'NoneKnown' ? (
        <Text>No known allergies.</Text>
      ) : patient.allergyStatus === 'NotRecorded' ? (
        <Text>Not recorded. Ask the patient before prescribing.</Text>
      ) : (
        <Table
          data={patient.allergies}
          idKey="id"
          density="compact"
          aria-label="Allergies"
          columns={[
            { key: 'substance', header: 'Allergic to', width: proportional(1, { minWidth: 100 }) },
            { key: 'reaction', header: 'Reaction', width: proportional(1, { minWidth: 100 }) },
            { key: 'severity', header: 'Severity', width: pixel(120) },
            ...(canEdit
              ? [
                  {
                    key: 'end',
                    header: 'Actions',
                    width: pixel(110),
                    renderCell: (a: Allergy) => (
                      <Button size="sm" variant="ghost" label={`End ${a.substance} allergy`} onClick={() => setEditing(a)}>
                        End
                      </Button>
                    ),
                  },
                ]
              : []),
          ]}
        />
      )}
      {editing === 'new' && <AllergyForm onClose={close} />}
      {typeof editing === 'object' && <EndAllergy allergy={editing} onClose={close} />}
      {editing === 'none' && (
        <AlertDialog
          isOpen
          onOpenChange={(open) => !open && close()}
          title="Has the patient confirmed this?"
          description={none.error?.message ?? 'Record "no known allergies" only after asking. Prescribing relies on it.'}
          actionLabel="Yes, no known allergies"
          actionVariant="primary"
          isActionLoading={none.isPending}
          onAction={() => none.mutate()}
        />
      )}
    </Part>
  );
}

function AllergyForm({ onClose }: { onClose: () => void }) {
  const patientId = usePatientId();
  const [substance, setSubstance] = useState('');
  const [reaction, setReaction] = useState('');
  const [severity, setSeverity] = useState<Schemas['Severity']>();
  const save = useSave(() => call(api.POST('/api/patients/{patientId}/allergies', { ...forPatient(patientId), body: { substance, reaction, severity: severity! } })), {
    refresh: ['patient'],
    message: `${substance} allergy added`,
    onDone: onClose,
  });
  return (
    <EditDrawer title="Add allergy" save={save} submitLabel="Add allergy" onClose={onClose}>
      <TextInput label="Allergic to" value={substance} onChange={setSubstance} status={fieldStatus(save.error, 'substance')} autoComplete="off" />
      <TextInput label="Reaction" description="What happens" value={reaction} onChange={setReaction} status={fieldStatus(save.error, 'reaction')} autoComplete="off" />
      <Selector
        label="Severity"
        options={['Mild', 'Moderate', 'Severe']}
        value={severity}
        onChange={(v) => setSeverity(v as Schemas['Severity'])}
        status={save.error && !severity ? { type: 'error', message: 'Choose one.' } : undefined}
      />
    </EditDrawer>
  );
}

function EndAllergy({ allergy, onClose }: { allergy: Allergy; onClose: () => void }) {
  const patientId = usePatientId();
  const [reason, setReason] = useState('');
  const save = useSave(
    () => call(api.POST('/api/patients/{patientId}/allergies/{id}/end', { params: { path: { patientId, id: allergy.id } }, body: { reason } })),
    { refresh: ['patient'], message: `${allergy.substance} allergy ended`, onDone: onClose },
  );
  return (
    <EditDrawer title={`End ${allergy.substance} allergy`} save={save} submitLabel="End allergy" onClose={onClose}>
      <Text>It will no longer be shown or checked when prescribing. The entry and your reason stay in the record.</Text>
      <TextInput label="Reason" value={reason} onChange={setReason} status={fieldStatus(save.error, 'reason')} />
    </EditDrawer>
  );
}

function Conditions() {
  const patientId = usePatientId();
  const canEdit = useCan()('ClinicalHistoryWrite');
  const [editing, setEditing] = useState<'new' | Entry>();
  const history = useQuery({
    queryKey: ['patient', patientId, 'history'],
    queryFn: () => call(api.GET('/api/patients/{patientId}/history', forPatient(patientId))),
  });
  return (
    <Part title="Medical history" actions={canEdit && <Button label="Add condition" onClick={() => setEditing('new')} />}>
      <Loaded query={history} rows={3}>
        {(entries) => (
          <Table
            data={entries}
            idKey="id"
            density="compact"
            verticalAlign="top"
            className="first-line"
            aria-label="Medical history"
            emptyState={<EmptyState title="Nothing recorded" isCompact />}
            columns={[
              { key: 'condition', header: 'Condition', width: proportional(1, { minWidth: 100 }) },
              { key: 'onsetYear', header: 'Since', width: pixel(66), renderCell: (h) => h.onsetYear ?? '–' },
              { key: 'status', header: 'Status', width: pixel(84) },
              { key: 'notes', header: 'Notes', width: proportional(1, { minWidth: 80 }), renderCell: (h) => h.notes ?? '–' },
              {
                key: 'recordedBy',
                header: 'Recorded', width: proportional(1.5, { minWidth: 110 }), renderCell: (h) => (
                  <VStack>
                    <Text>{h.recordedBy}, {showWhen(h.recordedAt)}</Text>
                    {h.updatedBy && <Text type="supporting">Changed by {h.updatedBy}, {showWhen(h.updatedAt!)}</Text>}
                  </VStack>
                ),
              },
              ...(canEdit
                ? [
                    {
                      key: 'edit',
                      header: 'Actions',
                      width: pixel(76),
                      renderCell: (h: Entry) => (
                        <Button size="sm" variant="ghost" label={`Edit ${h.condition}`} onClick={() => setEditing(h)}>
                          Edit
                        </Button>
                      ),
                    },
                  ]
                : []),
            ]}
          />
        )}
      </Loaded>
      {editing && <ConditionForm entry={editing === 'new' ? undefined : editing} onClose={() => setEditing(undefined)} />}
    </Part>
  );
}

function ConditionForm({ entry, onClose }: { entry?: Entry; onClose: () => void }) {
  const patientId = usePatientId();
  const [condition, setCondition] = useState(entry?.condition ?? '');
  const [onsetYear, setOnsetYear] = useState<number | null>(entry?.onsetYear ?? null);
  const [status, setStatus] = useState<Entry['status']>(entry?.status ?? 'Active');
  const [notes, setNotes] = useState(entry?.notes ?? '');
  const save = useSave(
    () =>
      entry
        ? call(api.PUT('/api/patients/{patientId}/history/{id}', { params: { path: { patientId, id: entry.id } }, body: { status, notes, version: entry.version } }))
        : call(api.POST('/api/patients/{patientId}/history', { ...forPatient(patientId), body: { condition, onsetYear, status, notes } })),
    { refresh: ['patient'], message: `${condition} saved`, onDone: onClose },
  );
  return (
    <EditDrawer title={entry ? entry.condition : 'Add condition'} save={save} onClose={onClose}>
      {!entry && (
        <>
          <TextInput label="Condition" value={condition} onChange={setCondition} status={fieldStatus(save.error, 'condition')} autoComplete="off" />
          <NumberInput label="Year it began" value={onsetYear} onChange={setOnsetYear} isIntegerOnly isOptional status={fieldStatus(save.error, 'onsetYear')} />
        </>
      )}
      <Selector label="Status" options={['Active', 'Resolved']} value={status} onChange={(v) => setStatus(v as typeof status)} />
      <TextArea label="Notes" value={notes} onChange={setNotes} rows={4} isOptional />
      {entry && entry.earlier.length > 0 && (
        <VStack gap={2} as="section" aria-label="Earlier versions">
          <Text weight="medium">Earlier versions</Text>
          {entry.earlier.map((e) => (
            <VStack key={e.at}>
              <Text>{e.status}. {e.notes ?? 'No notes.'}</Text>
              <Text type="supporting">{e.by}, {showWhen(e.at)}</Text>
            </VStack>
          ))}
        </VStack>
      )}
    </EditDrawer>
  );
}
