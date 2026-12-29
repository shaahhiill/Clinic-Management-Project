import { CheckboxInput } from '@astryxdesign/core/CheckboxInput';
import { VStack } from '@astryxdesign/core/Layout';
import { NumberInput } from '@astryxdesign/core/NumberInput';
import { Text } from '@astryxdesign/core/Text';
import { TextArea } from '@astryxdesign/core/TextArea';
import { TextInput } from '@astryxdesign/core/TextInput';
import { useState } from 'react';
import { api, call } from '../../api/client';
import { EditDrawer, useSave } from '../../app/EditDrawer';
import { useCan } from '../../app/session';
import { fieldStatus } from '../../app/states';
import { DraftMessage } from '../ai/DraftMessage';
import { ResultValue, showRange, showValue, type Item, type Order } from './queries';

type Form = { patientId: string; order: Order; onClose: () => void };
const at = ({ patientId, order }: Form) => ({ params: { path: { patientId, id: order.id } } });
const refresh = ['patient', 'labs'];

type Entered = { value: number | null; text: string };
const nothing: Entered = { value: null, text: '' };
const isFilled = (e?: Entered) => !!e && (e.value != null || e.text.trim() !== '');

/** A number, or words. Some samples cannot be measured, and the reason then stands in for the number. */
function ResultFields({ item, value: v, onChange, error, index }: { item: Item; value: Entered; onChange: (v: Entered) => void; error: Error | null; index: number }) {
  return (
    <>
      {item.unit && (
        <NumberInput label={item.test} units={item.unit} step={null} isWheelEnabled={false} value={v.value} onChange={(value) => onChange({ ...v, value })} status={fieldStatus(error, `results[${index}].value`)} />
      )}
      {v.value == null && (
        <TextInput
          label={item.unit ? `${item.test}, if there is no number` : item.test}
          description={item.unit ? 'Say why, such as sample damaged' : undefined}
          isOptional={!!item.unit}
          value={v.text}
          onChange={(text) => onChange({ ...v, text })}
          status={fieldStatus(error, `results[${index}].text`)}
        />
      )}
    </>
  );
}

const toRequest = (item: Item, e: Entered, correctionReason: string | null) => ({ itemId: item.id, value: e.value, text: e.value == null ? e.text : null, correctionReason });

export function EnterResults(form: Form) {
  const missing = form.order.items.filter((i) => i.results.length === 0);
  const [entered, setEntered] = useState<Record<string, Entered>>({});
  const filled = missing.filter((i) => isFilled(entered[i.id]));
  const save = useSave(
    () =>
      call(
        api.POST('/api/patients/{patientId}/labs/{id}/results', {
          ...at(form),
          body: { results: filled.map((i) => toRequest(i, entered[i.id]!, null)), version: form.order.version },
        }),
      ),
    { refresh, message: 'Results saved', onDone: form.onClose },
  );
  return (
    <EditDrawer title="Enter results" save={save} submitLabel="Save results" onClose={form.onClose}>
      <Text>Leave out any that are not in yet. Check each unit against the laboratory&apos;s report.</Text>
      {fieldStatus(save.error, 'results') && <Text>{fieldStatus(save.error, 'results')!.message}</Text>}
      {missing.map((i) => (
        <ResultFields key={i.id} item={i} index={filled.indexOf(i)} value={entered[i.id] ?? nothing} onChange={(v) => setEntered({ ...entered, [i.id]: v })} error={save.error} />
      ))}
    </EditDrawer>
  );
}

export function CorrectResult({ item, ...form }: Form & { item: Item }) {
  const [entered, setEntered] = useState(nothing);
  const [reason, setReason] = useState('');
  const save = useSave(
    () => call(api.POST('/api/patients/{patientId}/labs/{id}/results', { ...at(form), body: { results: [toRequest(item, entered, reason)], version: form.order.version } })),
    { refresh, message: 'Result corrected', onDone: form.onClose },
  );
  return (
    <EditDrawer title={`Correct ${item.test}`} save={save} submitLabel="Save correction" onClose={form.onClose}>
      <Text>
        Now {showValue(item.results[0]!)}. It stays in the record, crossed out. A doctor must review the order again
        {form.order.status === 'Released' && ', and the patient cannot see the results until it is released again'}.
      </Text>
      <ResultFields item={item} index={0} value={entered} onChange={setEntered} error={save.error} />
      <TextInput label="Why it needs correcting" value={reason} onChange={setReason} status={fieldStatus(save.error, 'results[0].correctionReason')} />
    </EditDrawer>
  );
}

const Summary = ({ order }: { order: Order }) => (
  <VStack gap={2}>
    {order.items.map((i) => (
      <VStack key={i.id}>
        <Text>{i.test}</Text>
        <ResultValue result={i.results[0]!} />
        {i.results[0]!.value != null && <Text type="supporting">Range {showRange(i.results[0]!)}{i.previous && `. Previous ${i.previous.value}`}</Text>}
      </VStack>
    ))}
  </VStack>
);

export function Review(form: Form) {
  const [note, setNote] = useState('');
  const save = useSave(() => call(api.POST('/api/patients/{patientId}/labs/{id}/review', { ...at(form), body: { note, version: form.order.version } })), {
    refresh,
    message: 'Results reviewed',
    onDone: form.onClose,
  });
  return (
    <EditDrawer title="Review results" save={save} submitLabel="Mark as reviewed" onClose={form.onClose}>
      <Summary order={form.order} />
      <TextArea label="Comment for staff" description="The patient does not see this" isOptional value={note} onChange={setNote} status={fieldStatus(save.error, 'note')} />
    </EditDrawer>
  );
}

export function Release(form: Form) {
  const can = useCan();
  const [note, setNote] = useState('');
  /** Undefined until the AI has written something. Then the doctor must say that they checked it. */
  const [isChecked, setIsChecked] = useState<boolean>();
  const release = async () => {
    if (isChecked === false && note.trim()) throw new Error('Read the message, then tick the box to say that you checked it.');
    return call(api.POST('/api/patients/{patientId}/labs/{id}/release', { ...at(form), body: { note, version: form.order.version } }));
  };
  const save = useSave(release, {
    refresh,
    message: 'Results released',
    onDone: form.onClose,
  });
  return (
    <EditDrawer title="Release to patient" save={save} submitLabel="Release" onClose={form.onClose}>
      <Text>Marks these results as ones the patient may see, with your message. If they need explaining, speak to the patient first.</Text>
      <Summary order={form.order} />
      {can('AiAssist') && (
        <DraftMessage
          patientId={form.patientId}
          orderId={form.order.id}
          onDraft={(text) => {
            setNote(text);
            setIsChecked(false);
          }}
        />
      )}
      <TextArea label="Message to patient" isOptional rows={note ? 12 : 3} maxLength={1000} value={note} onChange={setNote} status={fieldStatus(save.error, 'note')} />
      {isChecked !== undefined && <CheckboxInput label="I have checked every word of this message" value={isChecked} onChange={setIsChecked} />}
    </EditDrawer>
  );
}

export function CancelOrder(form: Form) {
  const [reason, setReason] = useState('');
  const save = useSave(() => call(api.POST('/api/patients/{patientId}/labs/{id}/cancel', { ...at(form), body: { reason, version: form.order.version } })), {
    refresh,
    message: 'Order cancelled',
    onDone: form.onClose,
  });
  return (
    <EditDrawer title="Cancel order" save={save} submitLabel="Cancel order" onClose={form.onClose}>
      <Text>It stays in the record with your reason. If a sample has been sent, tell the laboratory too.</Text>
      <TextInput label="Reason" value={reason} onChange={setReason} status={fieldStatus(save.error, 'reason')} />
    </EditDrawer>
  );
}
