import { TextInput } from '@astryxdesign/core/TextInput';

type Props = { label: string; description?: string; value: string; onChange: (value: string) => void };

export const CodeInput = (props: Props) => (
  <TextInput {...props} placeholder=" " htmlName="code" autoComplete="one-time-code" autoCapitalize="off" hasAutoCorrect={false} hasSpellCheck={false} />
);
