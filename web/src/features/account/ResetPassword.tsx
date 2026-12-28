import { Link } from '@astryxdesign/core/Link';
import { useMutation } from '@tanstack/react-query';
import { useEffect, useState } from 'react';
import { api, call } from '../../api/client';
import { AuthPage } from './AuthPage';
import { Form } from './Form';
import { NewPasswordInput } from './NewPasswordInput';

/** The link carries its details after "#", which browsers never send to a server or write to its logs. */
export function ResetPassword() {
  const [link] = useState(() => new URLSearchParams(location.hash.slice(1)));
  const [newPassword, setNewPassword] = useState('');
  // The link signs someone in as the owner of the account, so it does not stay in the address bar or the browser's history.
  useEffect(() => history.replaceState(history.state, '', location.pathname), []);
  const save = useMutation({
    mutationFn: () =>
      call(api.POST('/api/auth/reset-password', { body: { userId: link.get('user')!, token: link.get('token')!, newPassword } })),
    onSuccess: () => {
      location.replace('/sign-in?reason=password-changed');
    },
  });
  const isComplete = link.has('user') && link.has('token');
  return (
    <AuthPage
      title="Choose a new password"
      intro={isComplete ? undefined : 'This link is incomplete. Open it again from the email, or ask for a new one.'}
    >
      {isComplete && (
        <Form save={save} submitLabel="Save password">
          <NewPasswordInput value={newPassword} onChange={setNewPassword} error={save.error} />
        </Form>
      )}
      <Link href="/forgot-password">Ask for a new link</Link>
    </AuthPage>
  );
}
