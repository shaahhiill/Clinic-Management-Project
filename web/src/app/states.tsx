import { Banner } from '@astryxdesign/core/Banner';
import { Button } from '@astryxdesign/core/Button';
import { EmptyState } from '@astryxdesign/core/EmptyState';
import { VStack } from '@astryxdesign/core/Layout';
import { Skeleton } from '@astryxdesign/core/Skeleton';
import { VisuallyHidden } from '@astryxdesign/core/VisuallyHidden';
import type { UseQueryResult } from '@tanstack/react-query';
import type { ReactNode } from 'react';
import { ApiError } from '../api/client';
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
export const SaveError = ({ error }: { error: Error | null }) =>
  error && <Banner status="error" title={error.message} role="alert" />;

export const fieldStatus = (error: Error | null, field: string) => {
  const message = error instanceof ApiError ? error.fields[field] : undefined;
  return message ? ({ type: 'error', message } as const) : undefined;
};
