import { Button } from '@astryxdesign/core/Button';
import { DrawerHeader } from '@astryxdesign/core/Drawer';
import { FormLayout } from '@astryxdesign/core/FormLayout';
import { HStack, Layout, LayoutContent, LayoutFooter, VStack } from '@astryxdesign/core/Layout';
import { useToast } from '@astryxdesign/core/Toast';
import { useMutation, useQueryClient, type UseMutationResult } from '@tanstack/react-query';
import { useId, type ReactNode } from 'react';
import { SideDrawer } from './SideDrawer';
import { SaveError } from './states';

/** Saves, refreshes the lists that changed, says so, and moves on. */
export function useSave<T>(
  save: () => Promise<T>,
  { refresh, message, onDone }: { refresh: string[]; message?: string; onDone?: (result: T) => void },
) {
  const client = useQueryClient();
  const toast = useToast();
  return useMutation({
    mutationFn: save,
    onSuccess: async (result) => {
      await Promise.all(refresh.map((key) => client.invalidateQueries({ queryKey: [key] })));
      if (message) toast({ body: message });
      onDone?.(result);
    },
  });
}

type Props<T> = {
  title: string;
  save: UseMutationResult<T, Error, void>;
  submitLabel?: string;
  onClose: () => void;
  children: ReactNode;
};

/** A form beside the page it changes. Clicking outside does not close it, so typing is not lost by accident. */
export function EditDrawer<T>({ title, save, submitLabel = 'Save', onClose, children }: Props<T>) {
  const id = useId();
  const onOpenChange = (isOpen: boolean) => {
    if (!isOpen) onClose();
  };
  return (
    <SideDrawer onOpenChange={onOpenChange} label={title} purpose="form" width={440}>
      <Layout
        header={<DrawerHeader title={title} onOpenChange={onOpenChange} />}
        content={
          <LayoutContent>
            <form
              id={id}
              noValidate
              onSubmit={(e) => {
                e.preventDefault();
                if (!save.isPending) save.mutate();
              }}
            >
              <VStack gap={4}>
                <SaveError error={save.error} retry={() => save.mutate()} />
                <FormLayout>{children}</FormLayout>
              </VStack>
            </form>
          </LayoutContent>
        }
        footer={
          <LayoutFooter>
            <HStack gap={2} hAlign="end">
              <Button label="Cancel" onClick={onClose} />
              <Button type="submit" form={id} variant="primary" label={submitLabel} isLoading={save.isPending} />
            </HStack>
          </LayoutFooter>
        }
      />
    </SideDrawer>
  );
}
