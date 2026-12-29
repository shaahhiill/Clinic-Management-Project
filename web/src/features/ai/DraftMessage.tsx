import { Button } from '@astryxdesign/core/Button';
import { VStack } from '@astryxdesign/core/Layout';
import { Text } from '@astryxdesign/core/Text';
import { TextArea } from '@astryxdesign/core/TextArea';
import { useMutation } from '@tanstack/react-query';
import { useState } from 'react';
import { api, call } from '../../api/client';
import { SaveError } from '../../app/states';

/** Writes a message to the patient from the doctor's own points. The doctor changes and releases it. */
export function DraftMessage({ patientId, orderId, onDraft }: { patientId: string; orderId: string; onDraft: (text: string) => void }) {
  const [points, setPoints] = useState('');
  const draft = useMutation({
    mutationFn: () => call(api.POST('/api/patients/{patientId}/labs/{id}/draft-message', { params: { path: { patientId, id: orderId } }, body: { points } })),
    onSuccess: ({ text }) => onDraft(text),
  });
  return (
    <VStack gap={3}>
      <TextArea
        label="Your points for the patient"
        description="In any words. AI puts them into plain English. It is told not to add advice of its own."
        isOptional
        rows={3}
        maxLength={500}
        value={points}
        onChange={setPoints}
        hasSpellCheck
      />
      <SaveError error={draft.error} />
      <Button label="Draft message with AI" isLoading={draft.isPending} onClick={() => draft.mutate()} style={{ alignSelf: 'start' }} />
      <Text role="status">
        {draft.data && !draft.isPending && (draft.data.isReplaced ? 'The AI added to your points or missed some of them, so its wording was not used. Your own words are below.' : 'The draft is below. It replaced what was there.')}
      </Text>
    </VStack>
  );
}
