import { EmptyState } from '@astryxdesign/core/EmptyState';
import { VStack } from '@astryxdesign/core/Layout';
import { Link } from '@astryxdesign/core/Link';
import { pixel, proportional, Table } from '@astryxdesign/core/Table';
import { Text } from '@astryxdesign/core/Text';
import { useQuery } from '@tanstack/react-query';
import { useParams } from 'react-router';
import { api, ApiError, call, type Schemas } from '../../api/client';
import { showWhen } from '../../app/dates';
import { Page } from '../../app/Page';
import { useSite } from '../../app/site';
import { Loaded, NotFound } from '../../app/states';

const typeWords: Record<Schemas['MovementType'], string> = { Received: 'Delivered', Issued: 'Used', Disposed: 'Disposed of', Counted: 'Counted' };

export function StockHistory() {
  const id = useParams().itemId!;
  const site = useSite();
  const item = useQuery({
    queryKey: ['stock', site?.id],
    queryFn: () => call(api.GET('/api/stock', { params: { query: { siteId: site!.id } } })),
    enabled: !!site,
  }).data?.find((i) => i.id === id);
  const history = useQuery({ queryKey: ['stock', 'history', id], queryFn: () => call(api.GET('/api/stock/{id}/movements', { params: { path: { id } } })) });
  if (history.error instanceof ApiError && history.error.status === 404) return <NotFound />;
  return (
    <Page title={item ? `History of ${item.medicine}` : 'Stock history'}>
      <Link href="/stock?view=all">Back to stock</Link>
      <Loaded query={history}>
        {(movements) => (
          <Table
            data={movements}
            idKey="id"
            density="compact"
            verticalAlign="top"
            aria-label="Stock history"
            emptyState={<EmptyState title="Nothing recorded yet" isCompact headingLevel={2} />}
            columns={[
              { key: 'at', header: 'When', width: proportional(0.4, { minWidth: 112 }), renderCell: (m) => showWhen(m.at) },
              {
                key: 'type',
                header: 'What happened',
                width: proportional(1.4, { minWidth: 140 }),
                renderCell: (m) => (
                  <VStack>
                    <Text>{m.isForPatient ? 'Given to a patient' : typeWords[m.type]}</Text>
                    {m.patient ? <Link href={`/patients/${m.patientId}/medicines`}>{m.patient}</Link> : !m.isForPatient && <Text type="supporting">{m.reason}</Text>}
                    <Text type="supporting">{m.by}</Text>
                  </VStack>
                ),
              },
              { key: 'batch', header: 'Batch', width: proportional(0.8, { minWidth: 96 }) },
              { key: 'change', header: 'Change', align: 'end', width: pixel(74), renderCell: (m) => (m.change > 0 ? `+${m.change}` : String(m.change).replace('-', '−')) },
              { key: 'balance', header: 'Left', align: 'end', width: pixel(62) },
            ]}
          />
        )}
      </Loaded>
    </Page>
  );
}
