import { Button } from '@astryxdesign/core/Button';
import { VStack } from '@astryxdesign/core/Layout';
import { useNavigate } from 'react-router';
import { api, call } from '../../api/client';
import { useSave } from '../../app/EditDrawer';
import { useCan, useSession } from '../../app/session';
import { SaveError } from '../../app/states';
import type { Appointment } from '../appointments/queries';

/** Starts the visit, or opens the one already started. Shows nothing when this person can do neither. */
export function StartConsultation({ visit, size }: { visit: Appointment; size?: 'sm' }) {
  const can = useCan();
  const { displayName } = useSession();
  const navigate = useNavigate();
  const start = useSave(() => call(api.POST('/api/appointments/{id}/start', { params: { path: { id: visit.id } } })), {
    refresh: ['appointments', 'appointment', 'patient'],
    onDone: (id) => void navigate(`/consultations/${id}`),
  });
  if (!can('NotesRead') || !visit.canOpen) return null;
  if (visit.consultationId)
    return <Button size={size} label={`Open consultation, ${visit.patient}`} href={`/consultations/${visit.consultationId}`}>{size ? 'Continue' : 'Open consultation'}</Button>;
  if (visit.status !== 'Arrived' || !(can('MedicalNotesWrite') || visit.clinician === displayName)) return null;
  return (
    <VStack gap={2}>
      <Button size={size} variant="primary" label={`Start consultation, ${visit.patient}`} isLoading={start.isPending} onClick={() => start.mutate()}>
        {size ? 'Start' : 'Start consultation'}
      </Button>
      <SaveError error={start.error} />
    </VStack>
  );
}
