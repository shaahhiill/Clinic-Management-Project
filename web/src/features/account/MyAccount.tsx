import { Button } from '@astryxdesign/core/Button';
import { Card } from '@astryxdesign/core/Card';
import { Divider } from '@astryxdesign/core/Divider';
import { HStack, VStack } from '@astryxdesign/core/Layout';
import { Heading, Text } from '@astryxdesign/core/Text';
import { TextInput } from '@astryxdesign/core/TextInput';
import { useState, type ReactNode } from 'react';
import { api, call, type Schemas } from '../../api/client';
import { EditDrawer, useSave } from '../../app/EditDrawer';
import { Page } from '../../app/Page';
import { useSession } from '../../app/session';
import { fieldStatus } from '../../app/states';
import { AuthenticatorSteps } from './AuthenticatorSetup';
import { NewPasswordInput } from './NewPasswordInput';
import { PasswordInput } from './PasswordInput';

export function MyAccount() {
  const { displayName, role, hasAuthenticator, email } = useSession();
  const [editing, setEditing] = useState<'email' | 'password' | 'authenticator'>();
  const [setup, setSetup] = useState<Schemas['AuthenticatorSetup']>();
  const close = () => setEditing(undefined);
  const isPatient = role === 'Patient';
  return (
    <VStack width="100%" maxWidth={760} style={{ marginInline: 'auto' }}>
      <Page title="My account">
        <Card padding={0}>
          <Row title="Name">
            {displayName}
            {!isPatient && `, ${role}`}
          </Row>
          <Divider />
          <Row
            title="Email"
            note={isPatient ? 'To change it, ask reception.' : 'You sign in with this address, and password links go to it.'}
            action={!isPatient && <Button label="Change email" onClick={() => setEditing('email')} />}
          >
            {email}
          </Row>
          <Divider />
          <Row
            title="Password"
            note="Changing it signs you out on every other device."
            action={<Button label="Change password" onClick={() => setEditing('password')} />}
          />
          <Divider />
          <Row
            title="Two-step sign-in"
            note={
              hasAuthenticator
                ? `To change your phone, ask ${isPatient ? 'reception for a new account' : 'an administrator to reset it'}.`
                : 'Turn it on to ask for a code from your phone at each sign-in.'
            }
            action={!hasAuthenticator && !setup && <Button label="Set up" onClick={() => setEditing('authenticator')} />}
          >
            {hasAuthenticator ? 'On' : 'Off'}
          </Row>
          {setup && (
            <VStack maxWidth={440} padding={5} style={{ marginInline: 'auto', paddingBlockStart: 0 }}>
              <AuthenticatorSteps setup={setup} />
            </VStack>
          )}
        </Card>
      </Page>
      {editing === 'email' && <ChangeEmail onClose={close} />}
      {editing === 'password' && <ChangePassword onClose={close} />}
      {editing === 'authenticator' && <TurnOnAuthenticator onClose={close} onReady={setSetup} />}
    </VStack>
  );
}

type RowProps = { title: string; note?: string; action?: ReactNode; children?: ReactNode };

const Row = ({ title, note, action, children }: RowProps) => (
  <HStack as="section" aria-label={title} gap={4} padding={5} hAlign="between" vAlign="center" wrap="wrap">
    <VStack gap={1} style={{ flex: '1 1 240px', minWidth: 0 }}>
      <Heading level={2}>
        {title}
      </Heading>
      {children && <Text wordBreak="break-word">{children}</Text>}
      {note && <Text type="supporting">{note}</Text>}
    </VStack>
    {action}
  </HStack>
);

type PasswordProps = { value: string; onChange: (value: string) => void; error: Error | null };

const CurrentPassword = ({ value, onChange, error }: PasswordProps) => (
  <PasswordInput
    label="Current password"
    htmlName="current-password"
    autoComplete="current-password"
    value={value}
    onChange={onChange}
    status={fieldStatus(error, 'currentPassword')}
  />
);

function TurnOnAuthenticator({ onClose, onReady }: { onClose: () => void; onReady: (setup: Schemas['AuthenticatorSetup']) => void }) {
  const [password, setPassword] = useState('');
  const save = useSave(() => call(api.POST('/api/auth/authenticator', { body: { password } })), {
    refresh: [],
    onDone: (setup) => {
      onReady(setup);
      onClose();
    },
  });
  return (
    <EditDrawer title="Set up two-step sign-in" save={save} submitLabel="Continue" onClose={onClose}>
      <Text>You need an authenticator app on your phone, such as Google Authenticator or Microsoft Authenticator.</Text>
      <CurrentPassword value={password} onChange={setPassword} error={save.error} />
    </EditDrawer>
  );
}

function ChangeEmail({ onClose }: { onClose: () => void }) {
  const [email, setEmail] = useState('');
  const [currentPassword, setCurrentPassword] = useState('');
  const save = useSave(() => call(api.POST('/api/auth/change-email', { body: { email, currentPassword } })), {
    refresh: ['session'],
    message: 'Email changed',
    onDone: onClose,
  });
  return (
    <EditDrawer title="Change email" save={save} submitLabel="Change email" onClose={onClose}>
      <Text>This signs you out on every other device. We tell the old address.</Text>
      <TextInput label="New email" type="email" htmlName="email" autoComplete="email" value={email} onChange={setEmail} status={fieldStatus(save.error, 'email')} />
      <CurrentPassword value={currentPassword} onChange={setCurrentPassword} error={save.error} />
    </EditDrawer>
  );
}

function ChangePassword({ onClose }: { onClose: () => void }) {
  const [currentPassword, setCurrentPassword] = useState('');
  const [newPassword, setNewPassword] = useState('');
  const save = useSave(() => call(api.POST('/api/auth/change-password', { body: { currentPassword, newPassword } })), {
    refresh: [],
    message: 'Password changed',
    onDone: onClose,
  });
  return (
    <EditDrawer title="Change password" save={save} submitLabel="Change password" onClose={onClose}>
      <CurrentPassword value={currentPassword} onChange={setCurrentPassword} error={save.error} />
      <NewPasswordInput value={newPassword} onChange={setNewPassword} error={save.error} />
    </EditDrawer>
  );
}
