import { Banner } from '@astryxdesign/core/Banner';
import { Button } from '@astryxdesign/core/Button';
import { CheckboxInput } from '@astryxdesign/core/CheckboxInput';
import { DateInput } from '@astryxdesign/core/DateInput';
import { HStack, VStack } from '@astryxdesign/core/Layout';
import { NumberInput } from '@astryxdesign/core/NumberInput';
import { Selector } from '@astryxdesign/core/Selector';
import { Heading, Text } from '@astryxdesign/core/Text';
import { TextInput } from '@astryxdesign/core/TextInput';
import { useQuery } from '@tanstack/react-query';
import { useState } from 'react';
import { useNavigate, useSearchParams } from 'react-router';
import { api, ApiError, call, type Schemas } from '../../api/client';
import { addDays, today, type ISODate } from '../../app/dates';
import { useSave } from '../../app/EditDrawer';
import { fieldStatus, Loaded, LoadError, SaveError } from '../../app/states';
import { forPatient, useBanner, usePatientId } from '../patients/queries';

type Line = { key: number; medicationId?: string; dose: string; frequency: string; route: string; durationDays: number | null; quantity: string; instructions: string };

const routes = ['By mouth', 'Inhaled', 'On the skin', 'Eye drops', 'Ear drops', 'Injection', 'Other'];
const blank = (key: number): Line => ({ key, dose: '', frequency: '', route: 'By mouth', durationDays: null, quantity: '', instructions: '' });

export function Prescribe() {
  const patientId = usePatientId();
  const patient = useBanner(patientId).data!;
  const visit = useSearchParams()[0].get('visit');
  const back = visit ? `/consultations/${visit}` : `/patients/${patientId}/medicines`;
  const navigate = useNavigate();

  // Made once, so that pressing the button twice issues one prescription.
  const [id] = useState(() => crypto.randomUUID());
  const [lines, setLines] = useState<Line[]>([blank(0)]);
  const [repeatsAllowed, setRepeats] = useState(0);
  const [reviewDate, setReviewDate] = useState<ISODate | undefined>(() => addDays(today(), 180));
  const [reasons, setReasons] = useState<Record<string, string>>({});
  const [accepted, setAccepted] = useState<Schemas['InteractionWarning'][]>([]);

  const medicines = useQuery({ queryKey: ['medications'], queryFn: () => call(api.GET('/api/medications')), staleTime: 60_000 });
  const medicationIds = [...new Set(lines.flatMap((l) => l.medicationId ?? []))].sort();
  const check = useQuery({
    queryKey: ['patient', patientId, 'prescriptions', 'check', medicationIds],
    queryFn: () => call(api.POST('/api/patients/{patientId}/prescriptions/check', { ...forPatient(patientId), body: { medicationIds } })),
    enabled: medicationIds.length > 0,
    staleTime: 0,
  });
  const report = medicationIds.length > 0 ? check.data?.report : undefined;

  const save = useSave(
    () =>
      call(
        api.POST('/api/patients/{patientId}/prescriptions', {
          ...forPatient(patientId),
          body: {
            id,
            consultationId: visit,
            items: lines.map((l) => ({
              medicationId: l.medicationId,
              dose: l.dose,
              frequency: l.frequency,
              route: l.route,
              durationDays: l.durationDays,
              quantity: l.quantity,
              instructions: l.instructions,
            })) as Schemas['PrescriptionItemRequest'][],
            repeatsAllowed,
            reviewDate: repeatsAllowed > 0 ? (reviewDate ?? null) : null,
            overrides: (report?.allergies ?? []).map((m) => ({
              medicationId: m.medicationId,
              allergyId: m.allergyId,
              reason: reasons[m.medicationId + m.allergyId] ?? '',
            })),
            acceptedInteractions: accepted,
          },
        }),
      ),
    { refresh: ['patient'], message: 'Prescription issued', onDone: () => void navigate(back) },
  );

  if (patient.allergyStatus === 'NotRecorded')
    return (
      <Banner
        status="warning"
        title="Ask about allergies first"
        description="Nothing can be prescribed until the answer is recorded, even if it is “no known allergies”."
        endContent={<Button label="Record allergies" href={`/patients/${patientId}/history`} />}
      />
    );

  const change = (key: number, next: Partial<Line>) => {
    setLines(lines.map((l) => (l.key === key ? { ...l, ...next } : l)));
    // A different set of medicines may bring different warnings.
    if ('medicationId' in next) setAccepted([]);
  };
  const general = save.error instanceof ApiError ? (save.error.fields.overrides ?? save.error.fields.acceptedInteractions ?? save.error.fields.items) : undefined;

  return (
    <form
      noValidate
      onSubmit={(e) => {
        e.preventDefault();
        // After a refusal the check runs again, so that a warning which has just appeared is shown.
        if (!save.isPending) save.mutate(undefined, { onError: () => void (medicationIds.length > 0 && check.refetch()) });
      }}
    >
      <VStack gap={6} maxWidth={760}>
        <Heading level={2}>Prescribe</Heading>
        <Loaded query={medicines} rows={3}>
          {(list) => (
            <>
              {list.some((m) => m.isSample) && <Text>Sample data, not for clinical use. These medicines are invented.</Text>}
              {lines.map((line, i) => {
                const status = (field: string) => fieldStatus(save.error, `items[${i}].${field}`);
                const text = (field: 'dose' | 'frequency' | 'quantity' | 'instructions') => ({
                  value: line[field],
                  onChange: (v: string) => change(line.key, { [field]: v }),
                  status: status(field),
                  autoComplete: 'off',
                });
                return (
                  <VStack key={line.key} gap={3} as="fieldset" aria-label={`Medicine ${i + 1}`} style={{ border: 0, margin: 0, padding: 0, minWidth: 0 }}>
                    <HStack gap={2} hAlign="between" vAlign="end">
                      <Selector
                        label={lines.length > 1 ? `Medicine ${i + 1}` : 'Medicine'}
                        options={list.map((m) => ({ value: m.id, label: m.name }))}
                        value={line.medicationId}
                        // A dose belongs to one medicine. Keeping it for another could be dangerous.
                        onChange={(medicationId) => change(line.key, { ...blank(line.key), medicationId })}
                        hasSearch
                        width="100%"
                        status={save.error && !line.medicationId ? { type: 'error', message: 'Choose a medicine.' } : undefined}
                      />
                      {lines.length > 1 && <Button label={`Remove medicine ${i + 1}`} variant="ghost" style={{ flexShrink: 0 }} onClick={() => setLines(lines.filter((l) => l.key !== line.key))}>Remove</Button>}
                    </HStack>
                    <HStack gap={3} wrap="wrap">
                      <TextInput label="Dose" description="Such as 1 tablet" width={200} {...text('dose')} />
                      <TextInput label="How often" description="Such as twice a day" width={220} {...text('frequency')} />
                      <Selector label="How it is taken" description="Route" options={routes} value={line.route} onChange={(route) => change(line.key, { route })} width={180} />
                      <NumberInput label="Days" description="Empty if continuing" isOptional isIntegerOnly min={1} max={365} width={170} value={line.durationDays} onChange={(durationDays) => change(line.key, { durationDays })} status={status('durationDays')} />
                      <TextInput label="Quantity" description="Such as 28 tablets" width={180} {...text('quantity')} />
                    </HStack>
                    <TextInput label="Instructions" isOptional {...text('instructions')} />
                  </VStack>
                );
              })}
              <Button label="Add another medicine" onClick={() => setLines([...lines, blank(Math.max(...lines.map((l) => l.key)) + 1)])} style={{ alignSelf: 'start' }} />
            </>
          )}
        </Loaded>

        <VStack gap={3} aria-live="polite">
          {check.error && medicationIds.length > 0 && <LoadError error={check.error} retry={() => void check.refetch()} />}
          {report?.allergies.map((m) => (
            <VStack key={m.medicationId + m.allergyId} gap={3}>
              <Banner status="error" title={`Allergy: ${m.medicine}`} description={`This patient has a recorded allergy to ${m.allergy}. It cannot be issued without a reason.`} />
              <TextInput
                label={`Reason for prescribing ${m.medicine} anyway`}
                value={reasons[m.medicationId + m.allergyId] ?? ''}
                onChange={(v) => setReasons({ ...reasons, [m.medicationId + m.allergyId]: v })}
                status={save.error && !reasons[m.medicationId + m.allergyId]?.trim() ? { type: 'error', message: 'Enter a reason, or remove this medicine.' } : undefined}
              />
            </VStack>
          ))}
          {report && report.interactions.length > 0 && (
            <>
              {report.interactions.map((w) => (
                <Banner key={w.first + w.second} status="warning" title={`Interaction: ${w.first} and ${w.second}`} description={`${w.text} ${report.source}.`} />
              ))}
              <CheckboxInput label="I have read this and want to go on" value={report.interactions.every((w) => accepted.some((a) => a.first === w.first && a.second === w.second && a.text === w.text))} onChange={(v) => setAccepted(v ? report.interactions : [])} />
            </>
          )}
          {report && report.allergies.length === 0 && report.interactions.length === 0 && (
            <Text>No match found. {report.source}. Use your own judgement.</Text>
          )}
          {report && report.notChecked.length > 0 && <Text>Not covered by this check: allergy to {report.notChecked.join(', ')}. Check it yourself.</Text>}
        </VStack>

        <HStack gap={3} wrap="wrap">
          <NumberInput label="Repeats" description="How many more times it may be issued" isIntegerOnly min={0} max={12} width={260} value={repeatsAllowed} onChange={setRepeats} status={fieldStatus(save.error, 'repeatsAllowed')} />
          {repeatsAllowed > 0 && (
            <DateInput label="Review by" description="No repeats after this date" weekStartsOn="mon" min={addDays(today(), 1)} width={260} value={reviewDate} onChange={setReviewDate} status={fieldStatus(save.error, 'reviewDate')} />
          )}
        </HStack>
        {general ? <Banner status="error" role="alert" title={general} /> : <SaveError error={save.error} />}
        <HStack gap={2}>
          {/* Never offered while the safety check is unfinished or has failed. */}
          <Button
            type="submit"
            variant="primary"
            label="Issue prescription"
            isLoading={save.isPending}
            isDisabled={medicationIds.length > 0 && !report}
          />
          <Button label="Go back" href={back} />
        </HStack>
      </VStack>
    </form>
  );
}
