import { fieldStatus } from '../../app/states';
import { PasswordInput } from './PasswordInput';

type Props = { value: string; onChange: (value: string) => void; error: Error | null };

export const NewPasswordInput = ({ value, onChange, error }: Props) => (
  <PasswordInput
    label="New password"
    description="At least 12 characters. A few unrelated words work well."
    htmlName="new-password"
    autoComplete="new-password"
    value={value}
    onChange={onChange}
    status={fieldStatus(error, 'newPassword')}
  />
);
