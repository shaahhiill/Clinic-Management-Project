import { TextInput } from '@astryxdesign/core/TextInput';
import { fieldStatus } from '../../app/states';

type Props = { value: string; onChange: (value: string) => void; error: Error | null };

export const NewPasswordInput = ({ value, onChange, error }: Props) => (
  <TextInput
    label="New password"
    placeholder=" "
    description="At least 12 characters. A few unrelated words work well."
    type="password"
    htmlName="new-password"
    autoComplete="new-password"
    value={value}
    onChange={onChange}
    status={fieldStatus(error, 'newPassword')}
  />
);
