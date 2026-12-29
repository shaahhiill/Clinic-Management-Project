import { AlertDialog } from '@astryxdesign/core/AlertDialog';
import { Button } from '@astryxdesign/core/Button';
import { HStack, VStack } from '@astryxdesign/core/Layout';
import { Text } from '@astryxdesign/core/Text';
import { TextArea } from '@astryxdesign/core/TextArea';
import { useQueryClient } from '@tanstack/react-query';
import { useEffect, useRef, useState } from 'react';
import { api, call, type Schemas } from '../../api/client';
import { showWhen } from '../../app/dates';
import { useCan } from '../../app/session';
import { SaveError } from '../../app/states';
import { SortNote } from '../ai/SortNote';

type Note = Schemas['NoteItem'];
type Section = 'history' | 'examination' | 'assessment' | 'plan' | 'advice';
type Sections = Record<Section, string>;

const medical: { key: Section; label: string; rows: number }[] = [
  { key: 'history', label: 'History', rows: 5 },
  { key: 'examination', label: 'Examination', rows: 4 },
  { key: 'assessment', label: 'Assessment', rows: 3 },
  { key: 'plan', label: 'Treatment plan', rows: 3 },
  { key: 'advice', label: 'Advice given to the patient', rows: 2 },
];
const nursing: typeof medical = [{ key: 'history', label: 'Nursing note', rows: 10 }];

export const sectionsOf = (type: Note['type']) => (type === 'Medical' ? medical : nursing);

/** How long typing must pause before the draft is saved. */
const PAUSE_MS = 3000;

/** @param diagnoses The ones on the screen. Signing locks them, so the server checks that nothing else has been added. */
type Props = { consultationId: string; type: Note['type']; note?: Note; diagnoses: string[] };

export function NoteEditor({ consultationId, type, note, diagnoses }: Props) {
  const [text, setText] = useState<Sections>(() => ({
    history: note?.history ?? '',
    examination: note?.examination ?? '',
    assessment: note?.assessment ?? '',
    plan: note?.plan ?? '',
    advice: note?.advice ?? '',
  }));
  const [savedAt, setSavedAt] = useState(note?.updatedAt);
  const [error, setError] = useState<Error | null>(null);
  const [isDirty, setIsDirty] = useState(false);
  const [isSigning, setIsSigning] = useState<'ask' | 'busy'>();
  const queries = useQueryClient();
  const can = useCan();

  // What the server has. Kept outside React's state, because a save can finish after the next key press.
  const server = useRef<{ id?: string; version: number | null; text: string }>({ id: note?.id, version: note?.version ?? null, text: JSON.stringify(text) });
  const latest = useRef(text);
  const running = useRef<Promise<void>>(undefined);

  /** Saves what is on the screen. One save at a time, so that versions never cross. */
  const save = async (): Promise<void> => {
    while (running.current) await running.current;
    const sending = latest.current;
    if (JSON.stringify(sending) === server.current.text) return;
    running.current = (async () => {
      const path = `/api/consultations/{id}/notes/${type === 'Medical' ? 'medical' : 'nursing'}` as const;
      const saved = await call(api.PUT(path, { params: { path: { id: consultationId } }, body: { ...sending, version: server.current.version } }));
      server.current = { id: saved.id, version: saved.version, text: JSON.stringify(sending) };
      setSavedAt(saved.updatedAt);
      setIsDirty(latest.current !== sending);
      setError(null);
    })();
    try {
      await running.current;
    } finally {
      running.current = undefined;
    }
  };
  const saveRef = useRef(save);
  useEffect(() => {
    saveRef.current = save;
  });

  // Stops after a failure, so that a conflict is not repeated every few seconds. The next key press tries again.
  useEffect(() => {
    if (!isDirty) return;
    const timer = setTimeout(() => void saveRef.current().catch(setError), PAUSE_MS);
    return () => clearTimeout(timer);
  }, [isDirty, text]);

  useEffect(() => {
    const onLeave = (e: BeforeUnloadEvent) => {
      if (JSON.stringify(latest.current) !== server.current.text) e.preventDefault();
    };
    addEventListener('beforeunload', onLeave);
    return () => {
      removeEventListener('beforeunload', onLeave);
      void saveRef.current().catch(() => undefined);
    };
  }, []);

  const change = (key: Section, value: string) => {
    latest.current = { ...latest.current, [key]: value };
    setText(latest.current);
    setIsDirty(true);
  };

  /** Added after what is already there, never in its place. */
  const addSorted = (sorted: Partial<Record<Section, string | null>>) => {
    const next = medical.map(({ key }) => [key, [latest.current[key], sorted[key]].filter(Boolean).join('\n')] as const);
    if (next.some(([, value]) => value.length > 8000)) return false;
    for (const [key, value] of next) change(key, value);
    return true;
  };

  const sign = async () => {
    setIsSigning('busy');
    try {
      await save();
      await call(api.POST('/api/notes/{id}/sign', { params: { path: { id: server.current.id! } }, body: { version: server.current.version!, diagnoses } }));
      await Promise.all(['consultation', 'patient', 'appointments'].map((key) => queries.invalidateQueries({ queryKey: [key] })));
    } catch (e) {
      setError(e as Error);
      void queries.invalidateQueries({ queryKey: ['consultation'] });
    }
    setIsSigning(undefined);
  };
  const isEmpty = Object.values(text).every((t) => !t.trim());

  return (
    <VStack gap={4}>
      {type === 'Medical' && can('AiAssist') && <SortNote consultationId={consultationId} onSorted={addSorted} />}
      {sectionsOf(type).map((s) => (
        <TextArea key={s.key} label={s.label} rows={s.rows} value={text[s.key]} onChange={(v) => change(s.key, v)} maxLength={8000} hasSpellCheck />
      ))}
      <SaveError error={error} />
      <HStack gap={3} vAlign="center" wrap="wrap">
        <Button variant="primary" label="Sign note" isDisabled={isEmpty} onClick={() => setIsSigning('ask')} />
        <Text type="supporting">{error ? 'Not saved' : isDirty ? 'Saving soon' : savedAt ? `Draft saved ${showWhen(savedAt)}` : 'Saves by itself as you type'}</Text>
      </HStack>
      <AlertDialog
        isOpen={!!isSigning}
        onOpenChange={(open) => !open && setIsSigning(undefined)}
        title="Sign this note?"
        description="A signed note cannot be changed. You can add an amendment later, and the original stays visible."
        cancelLabel="Keep editing"
        actionLabel="Sign note"
        actionVariant="primary"
        isActionLoading={isSigning === 'busy'}
        onAction={() => void sign()}
      />
    </VStack>
  );
}
