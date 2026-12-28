import { EmptyState } from '@astryxdesign/core/EmptyState';
import { HStack, VStack } from '@astryxdesign/core/Layout';
import { Link } from '@astryxdesign/core/Link';
import { SegmentedControl, SegmentedControlItem } from '@astryxdesign/core/SegmentedControl';
import { Text } from '@astryxdesign/core/Text';
import { useQuery } from '@tanstack/react-query';
import { useState } from 'react';
import { api, call } from '../../api/client';
import { showWhen } from '../../app/dates';
import { Loaded } from '../../app/states';
import { forPatient, usePatientId } from '../patients/queries';

export function Timeline() {
  const patientId = usePatientId();
  const [show, setShow] = useState('all');
  const timeline = useQuery({
    queryKey: ['patient', patientId, 'timeline'],
    queryFn: () => call(api.GET('/api/patients/{patientId}/timeline', forPatient(patientId))),
  });
  return (
    <VStack gap={4} maxWidth={820}>
      <SegmentedControl label="Show" value={show} onChange={setShow}>
        <SegmentedControlItem value="all" label="Everything" />
        <SegmentedControlItem value="Consultation" label="Consultations" />
        <SegmentedControlItem value="Vitals" label="Vitals" />
      </SegmentedControl>
      <Loaded query={timeline}>
        {(all) => {
          const items = all.filter((i) => show === 'all' || i.kind === show);
          return items.length === 0 ? (
            <EmptyState title="Nothing here yet" headingLevel={2} />
          ) : (
            <VStack gap={3} as="ol" style={{ listStyle: 'none', margin: 0, padding: 0 }}>
              {items.map((i, n) => (
                <HStack
                  key={`${i.at}${i.title}`}
                  as="li"
                  gap={4}
                  wrap="wrap"
                  vAlign="start"
                  style={n > 0 ? { borderBlockStart: '1px solid var(--color-border)', paddingBlockStart: 'var(--spacing-3)' } : undefined}
                >
                    <Text type="supporting" hasTabularNumbers style={{ flex: '0 0 9.5rem' }}>
                      {showWhen(i.at)}
                    </Text>
                    <VStack gap={1} style={{ flex: '1 1 16rem', minWidth: 0 }}>
                      {i.consultationId ? <Link href={`/consultations/${i.consultationId}`}>{i.title}</Link> : <Text weight="medium">{i.title}</Text>}
                      {i.lines.map((l) => (
                        <Text key={l} style={{ whiteSpace: 'pre-wrap' }}>
                          {l}
                        </Text>
                      ))}
                      <Text type="supporting">{i.by}</Text>
                    </VStack>
                </HStack>
              ))}
            </VStack>
          );
        }}
      </Loaded>
    </VStack>
  );
}
