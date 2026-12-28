import { Button } from '@astryxdesign/core/Button';
import { EmptyState } from '@astryxdesign/core/EmptyState';
import { VStack } from '@astryxdesign/core/Layout';
import { Selector } from '@astryxdesign/core/Selector';
import { pixel, proportional, Table } from '@astryxdesign/core/Table';
import { Text } from '@astryxdesign/core/Text';
import { TextArea } from '@astryxdesign/core/TextArea';
import { useQuery } from '@tanstack/react-query';
import { useState } from 'react';
import { api, call, type Schemas } from '../../api/client';
import { showWhen } from '../../app/dates';
import { EditDrawer, useSave } from '../../app/EditDrawer';
import { Page } from '../../app/Page';
import { fieldStatus, Loaded } from '../../app/states';

type Item = Schemas['EmergencyItem'];

export function EmergencyReview() {
  const [reviewing, setReviewing] = useState<Item>();
  const list = useQuery({ queryKey: ['emergency-access'], queryFn: () => call(api.GET('/api/emergency-access')) });
  return (
    <Page title="Emergency access">
      <Text>Each time a clinician opens a record outside their care team. Reviewed requests are listed for 90 days.</Text>
      <Loaded query={list}>
        {(items) => (
          <Table
            data={items}
            idKey="id"
            density="compact"
            verticalAlign="top"
            className="first-line"
            aria-label="Emergency access requests"
            emptyState={<EmptyState title="Nothing to review" isCompact headingLevel={2} />}
            columns={[
              { key: 'grantedAt', header: 'When', width: pixel(150), renderCell: (e) => showWhen(e.grantedAt) },
              { key: 'requestedBy', header: 'Opened by', width: proportional(1, { minWidth: 110 }) },
              {
                key: 'patient',
                header: 'Patient',
                width: proportional(1, { minWidth: 110 }),
                renderCell: (e) => (
                  <VStack>
                    <Text>{e.patient}</Text>
                    <Text type="supporting">{e.clinicId}</Text>
                  </VStack>
                ),
              },
              { key: 'reason', header: 'Reason given', width: proportional(1, { minWidth: 140 }) },
              {
                key: 'outcome',
                header: 'Review',
                width: proportional(1, { minWidth: 140 }),
                renderCell: (e) =>
                  e.outcome ? (
                    <VStack>
                      <Text>{e.outcome === 'Concern' ? 'Concern raised' : 'Appropriate'}</Text>
                      <Text type="supporting">{[e.reviewedBy, e.reviewNote].filter(Boolean).join(': ')}</Text>
                    </VStack>
                  ) : (
                    <Button size="sm" label={`Review ${e.requestedBy}, ${e.patient}`} onClick={() => setReviewing(e)}>
                      Review
                    </Button>
                  ),
              },
            ]}
          />
        )}
      </Loaded>
      {reviewing && <ReviewForm item={reviewing} onClose={() => setReviewing(undefined)} />}
    </Page>
  );
}

function ReviewForm({ item, onClose }: { item: Item; onClose: () => void }) {
  const [outcome, setOutcome] = useState<NonNullable<Schemas['ReviewOutcome']>>();
  const [note, setNote] = useState('');
  const save = useSave(() => call(api.POST('/api/emergency-access/{id}/review', { params: { path: { id: item.id } }, body: { outcome: outcome!, note } })), {
    refresh: ['emergency-access'],
    message: 'Review saved',
    onDone: onClose,
  });
  return (
    <EditDrawer title="Review emergency access" save={save} submitLabel="Save review" onClose={onClose}>
      <Text>
        {item.requestedBy} opened the record of {item.patient} ({item.clinicId}) on {showWhen(item.grantedAt)}.
      </Text>
      <Text>Reason given: {item.reason}</Text>
      <Selector
        label="Outcome"
        options={[
          { value: 'Appropriate', label: 'Appropriate' },
          { value: 'Concern', label: 'Concern, needs follow-up' },
        ]}
        value={outcome}
        onChange={(v) => setOutcome(v as typeof outcome)}
        status={save.error && !outcome ? { type: 'error', message: 'Choose an outcome.' } : undefined}
      />
      <TextArea label="Note" value={note} onChange={setNote} rows={3} isOptional={outcome !== 'Concern'} status={fieldStatus(save.error, 'note')} />
    </EditDrawer>
  );
}
