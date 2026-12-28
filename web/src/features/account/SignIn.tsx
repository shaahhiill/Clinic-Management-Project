import { Banner } from '@astryxdesign/core/Banner';
import { Link } from '@astryxdesign/core/Link';
import { TextInput } from '@astryxdesign/core/TextInput';
import { useMutation } from '@tanstack/react-query';
import { useState } from 'react';
import { useSearchParams } from 'react-router';
import { api, call } from '../../api/client';
import { PRODUCT } from '../../app/product';
import { useRefreshSession } from '../../app/session';
import { fieldStatus } from '../../app/states';
import { AuthPage } from './AuthPage';
import { Form } from './Form';

const reasons: Record<string, string> = {
  ended: 'You were signed out because the session ended.',
  'signed-out': 'You are signed out.',
  'password-changed': 'Your password has been changed. Sign in with the new one.',
};

export function SignIn() {
  const [email, setEmail] = useState('');
  const [password, setPassword] = useState('');
  const refresh = useRefreshSession();
  const reason = reasons[useSearchParams()[0].get('reason') ?? ''];
  const signIn = useMutation({
    mutationFn: () => call(api.POST('/api/auth/sign-in', { body: { email, password } })),
    onSuccess: refresh,
  });

  return (
    <AuthPage
      title={`Sign in to ${PRODUCT}`}
      note={`Only people the clinic has invited have an account. ${PRODUCT} records when you sign in and which patient records you open, to protect patients.`}
    >
      {reason && !signIn.error && <Banner status="info" title={reason} />}
      <Form save={signIn} submitLabel="Continue">
        <TextInput
          label="Email"
          placeholder=" "
          type="email"
          htmlName="email"
          autoComplete="username"
          value={email}
          onChange={setEmail}
          status={fieldStatus(signIn.error, 'email')}
          hasAutoFocus
        />
        <TextInput
          label="Password"
          placeholder=" "
          type="password"
          htmlName="password"
          autoComplete="current-password"
          value={password}
          onChange={setPassword}
          status={fieldStatus(signIn.error, 'password')}
        />
      </Form>
      <Link href="/forgot-password">Forgotten your password?</Link>
    </AuthPage>
  );
}
