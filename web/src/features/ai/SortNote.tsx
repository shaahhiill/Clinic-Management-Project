import { Button } from '@astryxdesign/core/Button';
import { VStack } from '@astryxdesign/core/Layout';
import { Text } from '@astryxdesign/core/Text';
import { TextArea } from '@astryxdesign/core/TextArea';
import { useMutation } from '@tanstack/react-query';
import { useState } from 'react';
import { api, call, type Schemas } from '../../api/client';
import { SaveError } from '../../app/states';

type Sorted = Omit<Schemas['SortedNote'], 'left'>;

/** @param onSorted Adds the text to the sections. Returns false if it does not fit, and then the rough notes stay here. */
export function SortNote({ consultationId, onSorted }: { consultationId: string; onSorted: (note: Sorted) => boolean }) {
  const [rough, setRough] = useState('');
  const [said, setSaid] = useState('');
  const sort = useMutation({
    mutationFn: () => call(api.POST('/api/consultations/{id}/notes/sort', { params: { path: { id: consultationId } }, body: { text: rough } })),
    onSuccess: ({ left, ...note }) => {
      if (!onSorted(note)) return setSaid('There is not enough room in one of the sections. Nothing was moved.');
      setRough(left ?? '');
      setSaid(left ? 'Sorted. Move what is left yourself. Check each section before you sign.' : 'Sorted. Check each section before you sign.');
    },
  });
  return (
    <VStack gap={3}>
      <TextArea
        label="Rough notes"
        description="AI sorts each sentence into the sections below and keeps your words. Not saved until sorted."
        isOptional
        rows={4}
        maxLength={4000}
        value={rough}
        isDisabled={sort.isPending}
        onChange={(v) => {
          setRough(v);
          setSaid('');
        }}
        hasSpellCheck
      />
      <SaveError error={sort.error} />
      <Button label="Sort into sections" isDisabled={!rough.trim()} isLoading={sort.isPending} onClick={() => sort.mutate()} style={{ alignSelf: 'start' }} />
      <Text role="status">{said}</Text>
    </VStack>
  );
}
