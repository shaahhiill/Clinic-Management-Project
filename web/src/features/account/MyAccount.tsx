import { Banner } from '@astryxdesign/core/Banner';
import { VStack } from '@astryxdesign/core/Layout';
import { SegmentedControl, SegmentedControlItem } from '@astryxdesign/core/SegmentedControl';
import { Text } from '@astryxdesign/core/Text';
import { TextInput } from '@astryxdesign/core/TextInput';
import { useMutation } from '@tanstack/react-query';
import { useState } from 'react';
import { api, call } from '../../api/client';
import { Page, Part } from '../../app/Page';
import { useRefreshSession, useSession } from '../../app/session';
import { fieldStatus } from '../../app/states';
import { setMode, useMode, type Mode } from '../../app/theme';
import { AuthenticatorSteps } from './AuthenticatorSetup';
import { Form } from './Form';
import { NewPasswordInput } from './NewPasswordInput';

export function MyAccount() {
  const { displayName, role, hasAuthenticator, email } = useSession();
  const mode = useMode();
  return (
    <Page title="My account">
      <VStack gap={8} maxWidth={440}>
        <Text>
          {displayName}
          {role !== 'Patient' && `, ${role}`}
        </Text>
        <Part title="Two-step sign-in">
          {hasAuthenticator ? (
            <Text>On. To change your phone, ask {role === 'Patient' ? 'reception for a new account' : 'an administrator to reset it'}.</Text>
          ) : (
            <TurnOnAuthenticator />
          )}
        </Part>
        <Part title="Password">
          <ChangePassword />
        </Part>
        <Part title="Email">
          <Text>You sign in with {email}.</Text>
          {role === 'Patient' ? <Text>To change it, ask reception.</Text> : <ChangeEmail />}
        </Part>
        <Part title="Appearance">
          <SegmentedControl label="Appearance" value={mode} onChange={(v) => setMode(v as Mode)}>
            <SegmentedControlItem value="system" label="Match device" />
            <SegmentedControlItem value="light" label="Light" />
            <SegmentedControlItem value="dark" label="Dark" />
          </SegmentedControl>
        </Part>
      </VStack>
    </Page>
  );
}

type PasswordProps = { value: string; onChange: (value: string) => void; error: Error | null };

const CurrentPassword = ({ value, onChange, error }: PasswordProps) => (
  <TextInput
    label="Current password"
    type="password"
    htmlName="current-password"
    autoComplete="current-password"
    value={value}
    onChange={onChange}
    status={fieldStatus(error, 'currentPassword')}
  />
);

function TurnOnAuthenticator() {
  const [password, setPassword] = useState('');
  const begin = useMutation({ mutationFn: () => call(api.POST('/api/auth/authenticator', { body: { password } })) });
  if (begin.data) return <AuthenticatorSteps setup={begin.data} />;
  return (
    <>
      <Text>Off. Turn it on to ask for a code from your phone at each sign-in.</Text>
      <Form save={begin} submitLabel="Set up authenticator app">
        <CurrentPassword value={password} onChange={setPassword} error={begin.error} />
      </Form>
    </>
  );
}

function ChangeEmail() {
  const [email, setEmail] = useState('');
  const [currentPassword, setCurrentPassword] = useState('');
  const refresh = useRefreshSession();
  const save = useMutation({
    mutationFn: () => call(api.POST('/api/auth/change-email', { body: { email, currentPassword } })),
    onSuccess: () => {
      setEmail('');
      setCurrentPassword('');
      return refresh();
    },
  });
  return (
    <>
      <Text>Password links go to this address. Changing it signs you out on every other device and tells the old address.</Text>
      {save.isSuccess && <Banner status="success" role="status" title="Email changed" />}
      <Form save={save} submitLabel="Change email">
        <TextInput label="New email" type="email" htmlName="email" autoComplete="email" value={email} onChange={setEmail} status={fieldStatus(save.error, 'email')} />
        <CurrentPassword value={currentPassword} onChange={setCurrentPassword} error={save.error} />
      </Form>
    </>
  );
}

function ChangePassword() {
  const [currentPassword, setCurrentPassword] = useState('');
  const [newPassword, setNewPassword] = useState('');
  const save = useMutation({
    mutationFn: () => call(api.POST('/api/auth/change-password', { body: { currentPassword, newPassword } })),
    onSuccess: () => {
      setCurrentPassword('');
      setNewPassword('');
    },
  });
  return (
    <>
      <Text>Changing it signs you out on every other device.</Text>
      {save.isSuccess && <Banner status="success" role="status" title="Password changed" />}
      <Form save={save} submitLabel="Change password">
        <CurrentPassword value={currentPassword} onChange={setCurrentPassword} error={save.error} />
        <NewPasswordInput value={newPassword} onChange={setNewPassword} error={save.error} />
      </Form>
    </>
  );
}
