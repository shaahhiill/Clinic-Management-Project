import { Button } from '@astryxdesign/core/Button';
import { FormLayout } from '@astryxdesign/core/FormLayout';
import { VStack } from '@astryxdesign/core/Layout';
import type { UseMutationResult } from '@tanstack/react-query';
import type { ReactNode } from 'react';
import { SaveError } from '../../app/states';

type Props<T> = { save: UseMutationResult<T, Error, void>; submitLabel: string; children: ReactNode };

/** A short form with one button. Enter submits it, and errors are announced above the button. */
export function Form<T>({ save, submitLabel, children }: Props<T>) {
  return (
    <form
      noValidate
      onSubmit={(e) => {
        e.preventDefault();
        if (!save.isPending) save.mutate();
      }}
    >
      <VStack gap={4}>
        <FormLayout>{children}</FormLayout>
        <SaveError error={save.error} />
        <Button type="submit" variant="primary" label={submitLabel} isLoading={save.isPending} />
      </VStack>
    </form>
  );
}
