import { Banner } from '@astryxdesign/core/Banner';
import { Button } from '@astryxdesign/core/Button';
import { EmptyState } from '@astryxdesign/core/EmptyState';
import { VStack } from '@astryxdesign/core/Layout';
import { Skeleton } from '@astryxdesign/core/Skeleton';
import { TextInput } from '@astryxdesign/core/TextInput';
import { VisuallyHidden } from '@astryxdesign/core/VisuallyHidden';
import { useMutation, type UseQueryResult } from '@tanstack/react-query';
import { useState, type ReactNode } from 'react';
import { api, ApiError, call } from '../api/client';
import { Page } from './Page';

export function Loading({ rows = 6 }: { rows?: number }) {
  return (
    <VStack gap={2} role="status">
      <VisuallyHidden>Loading</VisuallyHidden>
      {Array.from({ length: rows }, (_, i) => (
        <Skeleton key={i} height={36} index={i} />
      ))}
    </VStack>
  );
}

export function LoadError({ error, retry }: { error: Error; retry: () => void }) {
  return (
    <Banner
      status="error"
      title="This could not be loaded"
      description={error.message}
      endContent={<Button label="Try again" onClick={retry} />}
    />
  );
}

export const NoPermission = () => (
  <EmptyState
    title="You do not have access to this"
    description="Your role does not include this area. If you need it for your work, ask an administrator."
    headingLevel={2}
    actions={<Button label="Go to the start page" href="/" />}
  />
);

/** Also shown for records that exist but the user may not open, so that nothing is revealed. */
export const NotFound = () => (
  <Page title="Not found">
    <EmptyState
      title="Nothing to show at this address"
      description="The link may be wrong, or you may not have access to the record."
      headingLevel={2}
      actions={<Button label="Go to the start page" href="/" />}
    />
  </Page>
);

/** Handles loading, failure and refusal, so a screen only describes its data. */
export function Loaded<T>({ query, rows, children }: { query: UseQueryResult<T>; rows?: number; children: (data: T) => ReactNode }) {
  if (query.data !== undefined) return children(query.data);
  if (query.isPending) return <Loading rows={rows} />;
  if (query.error instanceof ApiError && query.error.status === 403) return <NoPermission />;
  return <LoadError error={query.error!} retry={() => void query.refetch()} />;
}

/** What went wrong when saving, shown above the form's button. */
export const SaveError = ({ error, retry }: { error: Error | null; retry?: () => void }) =>
  error instanceof ApiError && error.needsCode && retry ? <ConfirmCode retry={retry} /> : error && <Banner status="error" title={error.message} role="alert" />;

/** Some changes decide who has access, so the server asks for a code again. Afterwards the change is sent once more. */
function ConfirmCode({ retry }: { retry: () => void }) {
  const [code, setCode] = useState('');
  const confirm = useMutation({ mutationFn: () => call(api.POST('/api/auth/confirm', { body: { code } })), onSuccess: retry });
  const send = () => !confirm.isPending && confirm.mutate();
  return (
    <VStack gap={3} role="group" aria-label="Confirm it is you">
      <Banner status="info" role="alert" title="Confirm it is you" description="This changes who has access. Enter a code from your authenticator app to go on." />
      <TextInput
        label="6-digit code"
        htmlName="code"
        autoComplete="one-time-code"
        hasAutoFocus
        value={code}
        onChange={setCode}
        // It sits inside the form that asked for it, which Enter would otherwise send again.
        onKeyDown={(e) => {
          if (e.key !== 'Enter') return;
          e.preventDefault();
          send();
        }}
        status={confirm.error ? { type: 'error', message: confirm.error.message } : undefined}
      />
      <Button label="Confirm" isLoading={confirm.isPending} onClick={send} style={{ alignSelf: 'start' }} />
    </VStack>
  );
}

export const fieldStatus = (error: Error | null, field: string) => {
  const message = error instanceof ApiError ? error.fields[field] : undefined;
  return message ? ({ type: 'error', message } as const) : undefined;
};
