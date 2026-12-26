import { Selector } from '@astryxdesign/core/Selector';
import { Text } from '@astryxdesign/core/Text';
import { TextInput } from '@astryxdesign/core/TextInput';
import { Typeahead, type SearchableItem } from '@astryxdesign/core/Typeahead';
import { useState } from 'react';
import { api, call } from '../../api/client';
import { showDate, showDay, showTime } from '../../app/dates';
import { EditDrawer, useSave } from '../../app/EditDrawer';
import { fieldStatus } from '../../app/states';
import { typeWords, type Appointment } from './queries';
import { newSlot, SlotFields, toRequest, type Slot } from './SlotFields';

/** Clinicians can book only patients in their care, so nobody else is offered. */
const patients = {
  async search(text: string): Promise<SearchableItem[]> {
    const { items } = await call(api.POST('/api/patients/search', { body: { text, page: 1 } }));
    return items
      .filter((p) => p.canOpen && p.isActive)
      .map((p) => ({ id: p.id, label: `${p.lastName}, ${p.firstName}, born ${showDate(p.dateOfBirth)}, ${p.clinicId}` }));
  },
  bootstrap: () => [],
};

const typeOptions = Object.entries(typeWords).map(([value, label]) => ({ value, label }));

type Props = { siteId: string; patient?: SearchableItem; slot?: Partial<Slot>; onClose: () => void };

export function BookAppointment({ siteId, patient: known, slot: suggested, onClose }: Props) {
  const [patient, setPatient] = useState<SearchableItem | null>(known ?? null);
  const [slot, setSlot] = useState(() => newSlot(suggested));
  const [type, setType] = useState<Appointment['type']>('Consultation');
  const [reason, setReason] = useState('');
  const save = useSave(
    () => call(api.POST('/api/appointments', { body: { patientId: patient?.id as string, siteId, slot: toRequest(slot), type, reason } })),
    {
      refresh: ['appointments', 'patient', 'patients'],
      message: `Booked for ${slot.date && showDay(slot.date)} at ${slot.start && showTime(slot.start)}`,
      onDone: onClose,
    },
  );
  return (
    <EditDrawer title="Book appointment" save={save} submitLabel="Book appointment" onClose={onClose}>
      {known ? (
        <Text weight="medium">{known.label}</Text>
      ) : (
        <Typeahead
          label="Patient"
          description="Name, date of birth, phone, NHS number or clinic ID"
          placeholder=""
          searchSource={patients}
          value={patient}
          onChange={setPatient}
          minQueryLength={2}
          debounceMs={250}
          emptySearchText="Nobody found that you can book"
          status={fieldStatus(save.error, 'patientId') ?? (save.error && !patient ? { type: 'error', message: 'Choose a patient.' } : undefined)}
        />
      )}
      <SlotFields siteId={siteId} value={slot} onChange={setSlot} error={save.error} />
      <Selector label="Type" options={typeOptions} value={type} onChange={(v) => setType(v as typeof type)} />
      <TextInput
        label="Reason for visit"
        description="Seen by reception and by clinicians who can open the record."
        value={reason}
        onChange={setReason}
        isOptional
        autoComplete="off"
        status={fieldStatus(save.error, 'reason')}
      />
    </EditDrawer>
  );
}
