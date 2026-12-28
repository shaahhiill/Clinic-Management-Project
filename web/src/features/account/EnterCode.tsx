import { Button } from '@astryxdesign/core/Button';
import { useMutation } from '@tanstack/react-query';
import { useState } from 'react';
import { api, call } from '../../api/client';
import { PRODUCT } from '../../app/product';
import { signOut, useRefreshSession } from '../../app/session';
import { AuthPage } from './AuthPage';
import { CodeInput } from './CodeInput';
import { Form } from './Form';

export function EnterCode() {
  const [code, setCode] = useState('');
  const refresh = useRefreshSession();
  const enter = useMutation({
    mutationFn: () => call(api.POST('/api/auth/code', { body: { code } })),
    onSuccess: refresh,
  });
  return (
    <AuthPage title="Enter your code" intro={`Open your authenticator app and enter the 6-digit code for ${PRODUCT}.`}>
      <Form save={enter} submitLabel="Continue">
        <CodeInput label="Code" description="No phone? Use one of your recovery codes." value={code} onChange={setCode} />
      </Form>
      <Button label="Use a different account" variant="ghost" onClick={() => void signOut()} />
    </AuthPage>
  );
}
