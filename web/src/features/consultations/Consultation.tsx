import { Button } from '@astryxdesign/core/Button';
import { HStack, VStack } from '@astryxdesign/core/Layout';
import { Link } from '@astryxdesign/core/Link';
import { Heading, Text } from '@astryxdesign/core/Text';
import { useQuery } from '@tanstack/react-query';
import { useParams } from 'react-router';
import { PRODUCT } from '../../app/product';
import { api, ApiError, call, type Schemas } from '../../api/client';
import { showWhen } from '../../app/dates';
import { useSave } from '../../app/EditDrawer';
import { Part } from '../../app/Page';
import { useCan } from '../../app/session';
import { Loaded, NotFound, SaveError } from '../../app/states';
import { LabList } from '../labs/Labs';
import { PrescriptionList } from '../medicines/Medicines';
import { PatientBanner } from '../patients/PatientBanner';
import { useBanner } from '../patients/queries';
import { PatientFollowUps } from '../referrals/FollowUps';
import { Diagnoses } from './Diagnoses';
import { NoteEditor } from './NoteEditor';
import { NoteView } from './NoteView';
import { VitalsPart } from './Vitals';

export function Consultation() {
  const id = useParams().consultationId!;
  const visit = useQuery({
    queryKey: ['consultation', id],
    queryFn: () => call(api.GET('/api/consultations/{id}', { params: { path: { id } } })),
    // The editor holds unsaved text, so nothing is fetched behind its back.
    refetchOnWindowFocus: false,
  });
  if (visit.error instanceof ApiError && visit.error.status === 404) return <NotFound />;
  return (
    <VStack>
      <title>{`Consultation · ${PRODUCT}`}</title>
      <Loaded query={visit} rows={10}>
        {(v) => <Workspace visit={v} />}
      </Loaded>
    </VStack>
  );
}

function Workspace({ visit }: { visit: Schemas['ConsultationResponse'] }) {
  const banner = useBanner(visit.patientId);
  const can = useCan();
  const mine = visit.notes.find((n) => n.isMine);
  const type = can('MedicalNotesWrite') ? 'Medical' : 'Nursing';
  const isWriting = !visit.completedAt && !mine?.signedAt;
  const complete = useSave(() => call(api.POST('/api/consultations/{id}/complete', { params: { path: { id: visit.id } } })), {
    refresh: ['consultation', 'patient', 'appointments', 'appointment'],
    message: 'Consultation finished',
  });
  const isReady = visit.notes.length > 0 && visit.notes.every((n) => n.signedAt);

  return (
    <>
      <Loaded query={banner} rows={2}>
        {(p) => <PatientBanner patient={p} />}
      </Loaded>
      <VStack gap={5} padding={5}>
        <HStack gap={3} hAlign="between" vAlign="start" wrap="wrap">
          <VStack gap={1}>
            <Heading level={2}>Consultation</Heading>
            <Text>
              {visit.clinician}, started {showWhen(visit.startedAt)}
              {visit.completedAt && `, finished ${showWhen(visit.completedAt)}`}
            </Text>
            {visit.reason && <Text>Booked for: {visit.reason}</Text>}
            <Link href={`/patients/${visit.patientId}/timeline`}>Open the full record</Link>
          </VStack>
          {visit.isMine && !visit.completedAt && (
            <Button
              variant={isReady ? 'primary' : 'secondary'}
              label="Finish consultation"
              isDisabled={!isReady}
              tooltip={isReady ? undefined : 'Sign the note first'}
              isLoading={complete.isPending}
              onClick={() => complete.mutate()}
            />
          )}
        </HStack>
        <SaveError error={complete.error} />
        <HStack gap={8} wrap="wrap" vAlign="start">
          <VStack gap={6} style={{ flex: '2 1 28rem', minWidth: 0 }}>
            {isWriting && (
              <Part title="Your note">
                <NoteEditor consultationId={visit.id} type={type} note={mine} diagnoses={visit.diagnoses.map((d) => d.id)} />
              </Part>
            )}
            {visit.notes
              .filter((n) => !isWriting || !n.isMine)
              .map((n) => (
                <Part key={n.id} title={`${n.type} note`}>
                  <NoteView note={n} />
                </Part>
              ))}
          </VStack>
          <VStack gap={6} style={{ flex: '1 1 18rem', minWidth: 0 }}>
            <VitalsPart patientId={visit.patientId} appointmentId={visit.appointmentId} isCompact />
            <Diagnoses visit={visit} />
            <PrescriptionList patientId={visit.patientId} consultationId={visit.id} />
            <LabList patientId={visit.patientId} consultationId={visit.id} />
            <PatientFollowUps patientId={visit.patientId} isCompact />
          </VStack>
        </HStack>
      </VStack>
    </>
  );
}
