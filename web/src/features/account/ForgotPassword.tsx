import { Banner } from '@astryxdesign/core/Banner';
import { Link } from '@astryxdesign/core/Link';
import { TextInput } from '@astryxdesign/core/TextInput';
import { useMutation } from '@tanstack/react-query';
import { useState } from 'react';
import { api, call } from '../../api/client';
import { fieldStatus } from '../../app/states';
import { AuthPage } from './AuthPage';
import { Form } from './Form';

export function ForgotPassword() {
  const [email, setEmail] = useState('');
  const send = useMutation({ mutationFn: () => call(api.POST('/api/auth/forgot-password', { body: { email } })) });
  return (
    <AuthPage title="Reset your password" intro={send.isSuccess ? undefined : 'We will email you a link to choose a new one.'}>
      {send.isSuccess ? (
        <Banner
          status="info"
          role="status"
          title="Check your email"
          description="If there is an account for that address, a link is on its way. It works for one hour."
        />
      ) : (
        <Form save={send} submitLabel="Send link">
          <TextInput
            label="Email"
            placeholder=" "
            type="email"
            htmlName="email"
            autoComplete="username"
            value={email}
            onChange={setEmail}
            status={fieldStatus(send.error, 'email')}
            hasAutoFocus
          />
        </Form>
      )}
      <Link href="/sign-in">Back to sign in</Link>
    </AuthPage>
  );
}
