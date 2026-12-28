import { Button } from '@astryxdesign/core/Button';
import { EmptyState } from '@astryxdesign/core/EmptyState';
import { HStack, VStack } from '@astryxdesign/core/Layout';
import { NumberInput } from '@astryxdesign/core/NumberInput';
import { pixel, proportional, Table } from '@astryxdesign/core/Table';
import { Text } from '@astryxdesign/core/Text';
import { TextInput } from '@astryxdesign/core/TextInput';
import { useQuery } from '@tanstack/react-query';
import { useState } from 'react';
import { api, call, type Schemas } from '../../api/client';
import { showWhen } from '../../app/dates';
import { EditDrawer, useSave } from '../../app/EditDrawer';
import { Part } from '../../app/Page';
import { useCan } from '../../app/session';
import { fieldStatus, Loaded } from '../../app/states';
import { forPatient } from '../patients/queries';

type Vitals = Schemas['VitalsItem'];
type Field = 'systolic' | 'diastolic' | 'pulse' | 'temperature' | 'breathingRate' | 'oxygenSaturation' | 'weightKg' | 'heightCm';

const fields: { key: Field; label: string; units: string; step?: number }[] = [
  { key: 'pulse', label: 'Pulse', units: 'per minute' },
  { key: 'temperature', label: 'Temperature', units: '°C', step: 0.1 },
  { key: 'breathingRate', label: 'Breathing rate', units: 'per minute' },
  { key: 'oxygenSaturation', label: 'Oxygen saturation', units: '%' },
  { key: 'weightKg', label: 'Weight', units: 'kg', step: 0.1 },
  { key: 'heightCm', label: 'Height', units: 'cm', step: 0.1 },
];

/** Only what was measured, in words. It never says whether a value is normal. */
function describe(v: Vitals) {
  return [
    v.systolic && `BP ${v.systolic}/${v.diastolic} mmHg`,
    ...fields.map((f) => v[f.key] != null && `${f.label.toLowerCase()} ${v[f.key]}${f.units === '%' ? '%' : ` ${f.units}`}`),
  ]
    .filter(Boolean)
    .join(', ');
}

export function VitalsPart({ patientId, appointmentId, isCompact }: { patientId: string; appointmentId?: string; isCompact?: boolean }) {
  const canEdit = useCan()('VitalsWrite');
  const [doing, setDoing] = useState<'add' | Vitals>();
  const vitals = useQuery({
    queryKey: ['patient', patientId, 'vitals'],
    queryFn: () => call(api.GET('/api/patients/{patientId}/vitals', forPatient(patientId))),
  });
  const close = () => setDoing(undefined);
  return (
    <Part title="Vitals" actions={canEdit && <Button label="Record vitals" onClick={() => setDoing('add')} />}>
      <Loaded query={vitals} rows={2}>
        {(list) =>
          isCompact ? (
            <VStack gap={2}>
              {list.filter((v) => !v.withdrawnReason).slice(0, 3).map((v) => (
                <VStack key={v.id}>
                  <Text hasTabularNumbers>{describe(v)}</Text>
                  <Text type="supporting">
                    {showWhen(v.takenAt)}, {v.takenBy}
                  </Text>
                </VStack>
              ))}
              {list.every((v) => v.withdrawnReason) && <Text color="secondary">None recorded.</Text>}
            </VStack>
          ) : (
            <Table
              data={list}
              idKey="id"
              density="compact"
              verticalAlign="top"
              className="first-line"
              aria-label="Vitals"
              emptyState={<EmptyState title="None recorded" isCompact />}
              columns={[
                { key: 'takenAt', header: 'Taken', width: pixel(170), renderCell: (v) => showWhen(v.takenAt) },
                {
                  key: 'values',
                  header: 'Measurements',
                  width: proportional(2, { minWidth: 200 }),
                  renderCell: (v) => (
                    <VStack>
                      <Text hasTabularNumbers hasStrikethrough={!!v.withdrawnReason}>
                        {describe(v)}
                      </Text>
                      {v.withdrawnReason && <Text>Withdrawn: {v.withdrawnReason}</Text>}
                    </VStack>
                  ),
                },
                { key: 'takenBy', header: 'By', width: proportional(1, { minWidth: 120 }) },
                ...(canEdit
                  ? [
                      {
                        key: 'withdraw',
                        header: 'Actions',
                        width: pixel(120),
                        renderCell: (v: Vitals) =>
                          !v.withdrawnReason && (
                            <Button size="sm" variant="ghost" label={`Withdraw vitals from ${showWhen(v.takenAt)}`} onClick={() => setDoing(v)}>
                              Withdraw
                            </Button>
                          ),
                      },
                    ]
                  : []),
              ]}
            />
          )
        }
      </Loaded>
      {doing === 'add' && <VitalsForm patientId={patientId} appointmentId={appointmentId} onClose={close} />}
      {typeof doing === 'object' && <Withdraw patientId={patientId} vitals={doing} onClose={close} />}
    </Part>
  );
}

function VitalsForm({ patientId, appointmentId, onClose }: { patientId: string; appointmentId?: string; onClose: () => void }) {
  const [values, setValues] = useState<Partial<Record<Field, number | null>>>({});
  const save = useSave(
    () => {
      const body = Object.fromEntries((['systolic', 'diastolic', ...fields.map((f) => f.key)] as Field[]).map((k) => [k, values[k] ?? null]));
      return call(api.POST('/api/patients/{patientId}/vitals', { ...forPatient(patientId), body: { appointmentId: appointmentId ?? null, ...body } as Schemas['VitalsRequest'] }));
    },
    { refresh: ['patient'], message: 'Vitals recorded', onDone: onClose },
  );
  const input = (key: Field, label: string, units: string, step = 1) => (
    <NumberInput
      key={key}
      label={label}
      units={units}
      step={step}
      isIntegerOnly={step === 1}
      value={values[key] ?? null}
      onChange={(v) => setValues({ ...values, [key]: v })}
      status={fieldStatus(save.error, key)}
    />
  );
  return (
    <EditDrawer title="Record vitals" save={save} submitLabel="Save vitals" onClose={onClose}>
      <Text>Leave out anything you did not measure.</Text>
      <HStack gap={3}>
        {input('systolic', 'Blood pressure, first number', 'mmHg')}
        {input('diastolic', 'Second number', 'mmHg')}
      </HStack>
      {fields.map((f) => input(f.key, f.label, f.units, f.step))}
    </EditDrawer>
  );
}

function Withdraw({ patientId, vitals, onClose }: { patientId: string; vitals: Vitals; onClose: () => void }) {
  const [reason, setReason] = useState('');
  const save = useSave(
    () => call(api.POST('/api/patients/{patientId}/vitals/{id}/withdraw', { params: { path: { patientId, id: vitals.id } }, body: { reason } })),
    { refresh: ['patient'], message: 'Vitals withdrawn', onDone: onClose },
  );
  return (
    <EditDrawer title="Withdraw vitals" save={save} submitLabel="Withdraw" onClose={onClose}>
      <Text>{describe(vitals)}</Text>
      <Text>They stay in the record, crossed out, with your reason.</Text>
      <TextInput label="Reason" value={reason} onChange={setReason} status={fieldStatus(save.error, 'reason')} />
    </EditDrawer>
  );
}
