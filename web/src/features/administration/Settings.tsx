import { Button } from '@astryxdesign/core/Button';
import { FormLayout } from '@astryxdesign/core/FormLayout';
import { VStack } from '@astryxdesign/core/Layout';
import { NumberInput } from '@astryxdesign/core/NumberInput';
import { Heading, Text } from '@astryxdesign/core/Text';
import { TextInput } from '@astryxdesign/core/TextInput';
import { useQuery } from '@tanstack/react-query';
import { useState } from 'react';
import { api, call, type Schemas } from '../../api/client';
import { useSave } from '../../app/EditDrawer';
import { Page } from '../../app/Page';
import { fieldStatus, Loaded, SaveError } from '../../app/states';

type Model = Schemas['SettingsModel'];
type NumberField = Exclude<keyof Model, 'organisationName' | 'version'>;

const groups: { title: string; fields: { key: NumberField; label: string; description: string; units: string }[] }[] = [
  {
    title: 'Who can open a record',
    fields: [
      { key: 'bookingDaysBefore', label: 'Before a visit', description: 'A booking opens the record to the clinician this long before. 0 to 14.', units: 'days' },
      { key: 'bookingDaysAfter', label: 'After a visit', description: 'And keeps it open this long after. 1 to 90.', units: 'days' },
      { key: 'emergencyHours', label: 'Emergency access', description: 'How long it lasts. 1 to 12.', units: 'hours' },
      { key: 'followUpDaysAhead', label: 'Follow-ups', description: 'Shown as due, and open to the person responsible, this long before the date. 1 to 30.', units: 'days' },
    ],
  },
  {
    title: 'Everything else',
    fields: [
      { key: 'invoiceDaysToPay', label: 'Time to pay an invoice', description: 'For invoices issued from now on. 0 to 90.', units: 'days' },
      { key: 'stockExpiringDays', label: 'Stock expiring soon', description: 'Shown as expiring soon this long before the last day. 7 to 180.', units: 'days' },
      { key: 'reminderHoursBefore', label: 'Appointment reminders', description: 'Emailed this long before a visit. 4 to 168.', units: 'hours' },
    ],
  },
];

export function Settings() {
  const settings = useQuery({ queryKey: ['settings'], queryFn: () => call(api.GET('/api/settings')) });
  return (
    <Page title="Settings">
      <Loaded query={settings}>{(s) => <Form key={s.version} start={s} />}</Loaded>
    </Page>
  );
}

function Form({ start }: { start: Model }) {
  const [values, setValues] = useState(start);
  const save = useSave(() => call(api.PUT('/api/settings', { body: values })), { refresh: ['settings', 'session'], message: 'Settings saved' });
  return (
    <form
      noValidate
      onSubmit={(e) => {
        e.preventDefault();
        if (!save.isPending) save.mutate();
      }}
    >
      <VStack gap={8} maxWidth={520}>
        <Text>Changes apply at once, at every site. The starting values are suggestions. Agree them with whoever is responsible for patient safety and privacy before real use.</Text>
        <TextInput label="Name of the organisation" description="Shown at the top of every page" value={values.organisationName} onChange={(organisationName) => setValues({ ...values, organisationName })} status={fieldStatus(save.error, 'organisationName')} />
        {groups.map((g) => (
          <VStack key={g.title} gap={3} as="section" aria-label={g.title}>
            <Heading level={2}>{g.title}</Heading>
            <FormLayout>
              {g.fields.map((f) => (
                <NumberInput key={f.key} label={f.label} description={f.description} units={f.units} isIntegerOnly isWheelEnabled={false} value={values[f.key]} onChange={(v) => setValues({ ...values, [f.key]: v })} status={fieldStatus(save.error, f.key)} />
              ))}
            </FormLayout>
          </VStack>
        ))}
        <SaveError error={save.error} />
        <Button type="submit" variant="primary" label="Save settings" isLoading={save.isPending} style={{ alignSelf: 'start' }} />
      </VStack>
    </form>
  );
}
