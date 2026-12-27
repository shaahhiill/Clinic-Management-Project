import { DateInput } from '@astryxdesign/core/DateInput';
import { Selector } from '@astryxdesign/core/Selector';
import { Switch } from '@astryxdesign/core/Switch';
import { TextArea } from '@astryxdesign/core/TextArea';
import { TextInput } from '@astryxdesign/core/TextInput';
import type { Schemas } from '../../api/client';
import { today, type ISODate } from '../../app/dates';
import { fieldStatus } from '../../app/states';

export type PatientInput = Omit<Schemas['PatientRequest'], 'dateOfBirth' | 'sex'> & {
  dateOfBirth?: string;
  sex?: Schemas['Sex'];
};

export const blankPatient: PatientInput = {
  firstName: '', lastName: '', nhsNumber: '', phone: '', email: '', address: '', nextOfKinName: '', nextOfKinPhone: '', allowsEmail: false, isActive: true, version: 0,
};

const sexes = [
  { value: 'Female', label: 'Female' },
  { value: 'Male', label: 'Male' },
  { value: 'Indeterminate', label: 'Indeterminate' },
  { value: 'NotKnown', label: 'Not known' },
];

type Props = { value: PatientInput; onChange: (value: PatientInput) => void; error: Error | null; prefix?: string };

export function PatientFields({ value, onChange, error, prefix = '' }: Props) {
  const status = (field: string) => fieldStatus(error, prefix + field);
  const text = (field: 'firstName' | 'lastName' | 'nhsNumber' | 'phone' | 'email' | 'address' | 'nextOfKinName' | 'nextOfKinPhone') => ({
    value: value[field] ?? '',
    onChange: (v: string) => onChange({ ...value, [field]: v }),
    status: status(field),
    // These describe someone else, so the browser must not offer the user's own details.
    autoComplete: 'off',
  });
  const needed = (isMissing: boolean, message: string) => (error && isMissing ? ({ type: 'error', message } as const) : undefined);
  return (
    <>
      <TextInput label="First name" {...text('firstName')} status={status('firstName') ?? needed(!value.firstName.trim(), 'Enter a first name.')} />
      <TextInput label="Last name" {...text('lastName')} status={status('lastName') ?? needed(!value.lastName.trim(), 'Enter a last name.')} />
      <DateInput
        label="Date of birth"
        placeholder="For example, 14 Mar 1984"
        max={today()}
        weekStartsOn="mon"
        value={value.dateOfBirth as ISODate | undefined}
        onChange={(dateOfBirth) => onChange({ ...value, dateOfBirth })}
        status={status('dateOfBirth') ?? needed(!value.dateOfBirth, 'Enter a date of birth.')}
      />
      <Selector
        label="Sex"
        options={sexes}
        value={value.sex}
        onChange={(v) => onChange({ ...value, sex: v as Schemas['Sex'] })}
        status={needed(!value.sex, 'Choose one.')}
      />
      <TextInput label="NHS number" description="10 digits" inputMode="numeric" isOptional {...text('nhsNumber')} />
      <TextInput label="Phone" description="Give at least one of phone, email or address." type="tel" {...text('phone')} />
      <TextInput label="Email" type="email" {...text('email')} />
      <Switch
        label="The patient agrees to be emailed"
        description="Appointment reminders, and requests to call or book. Never clinical details."
        value={value.allowsEmail}
        onChange={(allowsEmail) => onChange({ ...value, allowsEmail })}
      />
      <TextArea label="Address" rows={2} {...text('address')} />
      <TextInput label="Next of kin" isOptional {...text('nextOfKinName')} />
      <TextInput label="Next of kin phone" type="tel" isOptional {...text('nextOfKinPhone')} />
    </>
  );
}
