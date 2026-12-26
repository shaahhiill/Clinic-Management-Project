import { Banner } from '@astryxdesign/core/Banner';
import { Button } from '@astryxdesign/core/Button';
import { VStack } from '@astryxdesign/core/Layout';
import { SegmentedControl, SegmentedControlItem } from '@astryxdesign/core/SegmentedControl';
import { Heading, Text } from '@astryxdesign/core/Text';
import { TextInput } from '@astryxdesign/core/TextInput';
import { useMutation } from '@tanstack/react-query';
import { useState, type ReactNode } from 'react';
import { api, call } from '../../api/client';
import { Page } from '../../app/Page';
import { useSession } from '../../app/session';
import { fieldStatus } from '../../app/states';
import { setMode, useMode, type Mode } from '../../app/theme';
import { AuthenticatorSteps } from './AuthenticatorSetup';
import { Form } from './Form';
import { NewPasswordInput } from './NewPasswordInput';

export function MyAccount() {
  const { displayName, role, hasAuthenticator } = useSession();
  const [isSettingUp, setIsSettingUp] = useState(false);
  const mode = useMode();
  return (
    <Page title="My account">
      <VStack gap={8} maxWidth={440}>
        <Text>
          {displayName}, {role}
        </Text>
        <Part title="Two-step sign-in">
          {hasAuthenticator ? (
            <Text>On. To change your phone, ask an administrator to reset it.</Text>
          ) : isSettingUp ? (
            <AuthenticatorSteps />
          ) : (
            <>
              <Text>Off. Turn it on to ask for a code from your phone at each sign-in.</Text>
              <Button label="Set up authenticator app" onClick={() => setIsSettingUp(true)} style={{ alignSelf: 'start' }} />
            </>
          )}
        </Part>
        <Part title="Password">
          <ChangePassword />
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

const Part = ({ title, children }: { title: string; children: ReactNode }) => (
  <VStack gap={3} as="section">
    <Heading level={2}>{title}</Heading>
    {children}
  </VStack>
);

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
        <TextInput
          label="Current password"
          type="password"
          htmlName="current-password"
          autoComplete="current-password"
          value={currentPassword}
          onChange={setCurrentPassword}
          status={fieldStatus(save.error, 'currentPassword')}
        />
        <NewPasswordInput value={newPassword} onChange={setNewPassword} error={save.error} />
      </Form>
    </>
  );
}
