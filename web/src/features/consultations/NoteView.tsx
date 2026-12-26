import { Button } from '@astryxdesign/core/Button';
import { VStack } from '@astryxdesign/core/Layout';
import { Heading, Text } from '@astryxdesign/core/Text';
import { TextArea } from '@astryxdesign/core/TextArea';
import { TextInput } from '@astryxdesign/core/TextInput';
import { useState } from 'react';
import { api, call, type Schemas } from '../../api/client';
import { showWhen } from '../../app/dates';
import { EditDrawer, useSave } from '../../app/EditDrawer';
import { fieldStatus } from '../../app/states';
import { sectionsOf } from './NoteEditor';

type Note = Schemas['NoteItem'];

/** A note as written, with any amendments after it. */
export function NoteView({ note }: { note: Note }) {
  const [isAmending, setIsAmending] = useState(false);
  return (
    <VStack gap={3} as="article" aria-label={`${note.type} note by ${note.author}`}>
      <Text type="supporting">
        {note.type} note by {note.author}. {note.signedAt ? `Signed ${showWhen(note.signedAt)}.` : `Draft, not signed. Last saved ${showWhen(note.updatedAt)}.`}
      </Text>
      {sectionsOf(note.type).map(
        (s) =>
          note[s.key] && (
            <VStack key={s.key} gap={1}>
              <Heading level={3}>{s.label}</Heading>
              <Text style={{ whiteSpace: 'pre-wrap' }}>{note[s.key]}</Text>
            </VStack>
          ),
      )}
      {note.amendments.map((a) => (
        <VStack key={a.at} gap={1} paddingInlineStart={3} style={{ borderInlineStart: '3px solid var(--color-border-control)' }}>
          <Text weight="semibold">Amendment</Text>
          <Text style={{ whiteSpace: 'pre-wrap' }}>{a.text}</Text>
          <Text type="supporting">
            {a.author}, {showWhen(a.at)}. Reason: {a.reason}
          </Text>
        </VStack>
      ))}
      {note.isMine && note.signedAt && <Button label="Add amendment" onClick={() => setIsAmending(true)} style={{ alignSelf: 'start' }} />}
      {isAmending && <Amend note={note} onClose={() => setIsAmending(false)} />}
    </VStack>
  );
}

function Amend({ note, onClose }: { note: Note; onClose: () => void }) {
  const [text, setText] = useState('');
  const [reason, setReason] = useState('');
  const save = useSave(() => call(api.POST('/api/notes/{id}/amendments', { params: { path: { id: note.id } }, body: { text, reason } })), {
    refresh: ['consultation', 'patient'],
    message: 'Amendment added',
    onDone: onClose,
  });
  return (
    <EditDrawer title="Add amendment" save={save} submitLabel="Add amendment" onClose={onClose}>
      <Text>The original note stays as it is. This is added below it with your name and the time.</Text>
      <TextArea label="Correction or addition" value={text} onChange={setText} rows={6} status={fieldStatus(save.error, 'text')} />
      <TextInput label="Why it is needed" value={reason} onChange={setReason} status={fieldStatus(save.error, 'reason')} />
    </EditDrawer>
  );
}
