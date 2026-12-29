import { Banner } from '@astryxdesign/core/Banner';
import { Button } from '@astryxdesign/core/Button';
import { HStack, VStack } from '@astryxdesign/core/Layout';
import { Link } from '@astryxdesign/core/Link';
import { Heading, Text } from '@astryxdesign/core/Text';
import { useMutation } from '@tanstack/react-query';
import { api, call, type Schemas } from '../../api/client';
import { Part } from '../../app/Page';
import { Loading, SaveError } from '../../app/states';
import { forPatient } from '../patients/queries';

const Lines = ({ title, lines }: { title: string; lines: Schemas['SummaryLine'][] }) => (
  <VStack gap={2}>
    <Heading level={3}>{title}</Heading>
    {lines.length === 0 ? (
      <Text color="secondary">The AI found nothing to list here.</Text>
    ) : (
      <VStack as="ul" gap={2} style={{ margin: 0, paddingInlineStart: 'var(--spacing-5)' }}>
        {lines.map((l) => (
          <li key={l.text}>
            <Text>{l.text}</Text>
            <HStack gap={3} wrap="wrap">
              {l.sources.map((s) => (
                <Link key={s.label + s.path} href={s.path}>
                  {s.label}
                </Link>
              ))}
            </HStack>
          </li>
        ))}
      </VStack>
    )}
  </VStack>
);

/** Asked for by the doctor each time, because the record is sent to the AI service. Nothing is saved. */
export function PatientSummary({ patientId }: { patientId: string }) {
  const summary = useMutation({ mutationFn: () => call(api.POST('/api/patients/{patientId}/ai-summary', forPatient(patientId))) });
  const s = summary.data;
  return (
    <Part
      title="AI summary"
      actions={<Button label={s ? 'Summarise again' : 'Summarise record'} isLoading={summary.isPending} onClick={() => summary.mutate()} />}
    >
      {!s && !summary.isPending && <Text>A short briefing before a visit. Each line links to the entries it came from.</Text>}
      <SaveError error={summary.error} />
      {summary.isPending && <Loading rows={4} />}
      {s && !summary.isPending && (
        <VStack gap={5} role="status">
          <Banner
            status="info"
            title="Written by AI. Check it against the record."
            description={[
              'It can miss things.',
              s.leftOut > 0 && `${s.leftOut === 1 ? '1 line was' : `${s.leftOut} lines were`} left out because the record did not clearly support ${s.leftOut === 1 ? 'it' : 'them'}.`,
              s.isPartial && 'The record is long, so some older or longer entries were not read in full.',
            ]
              .filter(Boolean)
              .join(' ')}
          />
          <Lines title="Main problems" lines={s.problems} />
          <Lines title="Recent" lines={s.recent} />
          <Lines title="Outstanding" lines={s.outstanding} />
          <VStack gap={1}>
            <Heading level={3}>Copied from the record, not by AI</Heading>
            <Text>Allergies: {s.allergies}</Text>
            <Text>Current medicines: {s.medicines.join('; ') || 'None prescribed here'}</Text>
          </VStack>
        </VStack>
      )}
    </Part>
  );
}
