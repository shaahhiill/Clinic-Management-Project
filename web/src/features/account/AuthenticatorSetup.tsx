import { Banner } from '@astryxdesign/core/Banner';
import { Button } from '@astryxdesign/core/Button';
import { Center } from '@astryxdesign/core/Center';
import { VStack } from '@astryxdesign/core/Layout';
import { Text } from '@astryxdesign/core/Text';
import { useMutation, useQuery } from '@tanstack/react-query';
import { useState } from 'react';
import { api, call } from '../../api/client';
import { signOut, useRefreshSession } from '../../app/session';
import { Loaded } from '../../app/states';
import { AuthPage } from './AuthPage';
import { CodeInput } from './CodeInput';
import { Form } from './Form';

/** Shown to administrators at first sign-in. They cannot go further without it. */
export const AuthenticatorSetup = () => (
  <AuthPage title="Set up two-step sign-in" intro="Your role needs a code from an authenticator app on your phone at each sign-in.">
    <AuthenticatorSteps />
    <Button label="Sign out" variant="ghost" onClick={() => void signOut()} />
  </AuthPage>
);

export function AuthenticatorSteps() {
  const [code, setCode] = useState('');
  const refresh = useRefreshSession();
  const setup = useQuery({
    queryKey: ['authenticator-setup'],
    queryFn: () => call(api.POST('/api/auth/authenticator')),
    // Each request makes a new key, so never ask again behind the user's back.
    staleTime: Infinity,
    gcTime: 0,
    refetchOnWindowFocus: false,
    refetchOnReconnect: false,
  });
  const confirm = useMutation({
    mutationFn: () => call(api.POST('/api/auth/authenticator/confirm', { body: { code } })),
  });

  if (confirm.data)
    return (
      <VStack gap={4}>
        <Banner
          status="warning"
          title="Save these recovery codes now"
          description="Each one signs you in once if you lose your phone. They will not be shown again."
        />
        <Center>
          <Text type="code" as="div" style={{ whiteSpace: 'pre', columnCount: 2, columnGap: 'var(--spacing-6)' }}>
            {confirm.data.codes.join('\n')}
          </Text>
        </Center>
        <Button label="I have saved these codes" variant="primary" onClick={() => void refresh()} />
      </VStack>
    );

  return (
    <Loaded query={setup}>
      {({ key, qrCode }) => (
        <VStack gap={4}>
          <Text>1. In the app, add an account by scanning this image.</Text>
          <Center>
            <img src={qrCode} alt="QR code. If you cannot scan it, use the key below." width={180} height={180} />
          </Center>
          <Text>
            Or type this key: <Text type="code" wordBreak="break-all">{key.match(/.{1,4}/g)!.join(' ')}</Text>
          </Text>
          <Form save={confirm} submitLabel="Turn on">
            <CodeInput label="2. Enter the 6-digit code from the app" value={code} onChange={setCode} />
          </Form>
        </VStack>
      )}
    </Loaded>
  );
}
