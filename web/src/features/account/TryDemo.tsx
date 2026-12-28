import { Card } from '@astryxdesign/core/Card';
import { Divider } from '@astryxdesign/core/Divider';
import { Button } from '@astryxdesign/core/Button';
import { HStack, VStack } from '@astryxdesign/core/Layout';
import { Link } from '@astryxdesign/core/Link';
import { Text } from '@astryxdesign/core/Text';
import { useMutation } from '@tanstack/react-query';
import { Fragment } from 'react';
import { api, call, type Schemas } from '../../api/client';
import { PRODUCT } from '../../app/product';
import { useRefreshSession } from '../../app/session';
import { SaveError } from '../../app/states';
import { AuthPage } from './AuthPage';

const roles: { role: NonNullable<Schemas['Role']>; label: string; sees: string }[] = [
  { role: 'Doctor', label: 'Doctor', sees: 'Patient records, notes, prescriptions and results' },
  { role: 'Nurse', label: 'Nurse', sees: 'Today’s patients, lab work and stock' },
  { role: 'Receptionist', label: 'Reception', sees: 'The calendar, the waiting queue and registration' },
  { role: 'Billing', label: 'Billing', sees: 'Invoices, payments and prices' },
  { role: 'Patient', label: 'Patient', sees: 'Their own appointments, medicines and results' },
];

/** Shown only where the server offers a demo. */
export function TryDemo() {
  const refresh = useRefreshSession();
  const start = useMutation({
    mutationFn: (role: (typeof roles)[number]['role']) => call(api.POST('/api/auth/demo', { body: { role } })),
    onSuccess: refresh,
  });
  return (
    <AuthPage title={`Try ${PRODUCT}`} intro="Choose who to be. You can look at everything that person sees." note="Every person and result here is invented. Nothing you do is saved.">
      <SaveError error={start.error} />
      <Card padding={0}>
        {roles.map(({ role, label, sees }, i) => (
          <Fragment key={role}>
            {i > 0 && <Divider />}
            <HStack gap={3} padding={4} hAlign="between" vAlign="center">
              <VStack>
                <Text weight="medium">{label}</Text>
                <Text type="supporting">{sees}</Text>
              </VStack>
              <Button label={`Open as ${label}`} style={{ flexShrink: 0 }} isLoading={start.isPending && start.variables === role} isDisabled={start.isPending} onClick={() => start.mutate(role)}>
                Open
              </Button>
            </HStack>
          </Fragment>
        ))}
      </Card>
      <Link href="/sign-in">Back to sign in</Link>
    </AuthPage>
  );
}
