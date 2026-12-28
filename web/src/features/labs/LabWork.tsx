import { EmptyState } from '@astryxdesign/core/EmptyState';
import { HStack, VStack } from '@astryxdesign/core/Layout';
import { Link } from '@astryxdesign/core/Link';
import { Pagination } from '@astryxdesign/core/Pagination';
import { SegmentedControl, SegmentedControlItem } from '@astryxdesign/core/SegmentedControl';
import { pixel, proportional, Table } from '@astryxdesign/core/Table';
import { Text } from '@astryxdesign/core/Text';
import { keepPreviousData, useQuery } from '@tanstack/react-query';
import { useState } from 'react';
import { useSearchParams } from 'react-router';
import { api, call, type Schemas } from '../../api/client';
import { showWhen } from '../../app/dates';
import { Page } from '../../app/Page';
import { useCan } from '../../app/session';
import { useSite } from '../../app/site';
import { Loaded } from '../../app/states';
import { Urgent } from './queries';

type View = Schemas['LabView'];
const views: Record<View, { label: string; empty: string }> = {
  ToCollect: { label: 'Collect', empty: 'No samples to collect' },
  AwaitingResults: { label: 'Results', empty: 'No results are outstanding' },
  ToReview: { label: 'Review', empty: 'Nothing to review' },
  ToRelease: { label: 'Release', empty: 'Nothing waiting to be released' },
};

export function LabWork() {
  const site = useSite();
  const isDoctor = useCan()('LabsRelease');
  const [params, setParams] = useSearchParams();
  const view = (Object.keys(views) as View[]).find((v) => v === params.get('view')) ?? (isDoctor ? 'ToReview' : 'ToCollect');
  if (!site)
    return (
      <Page title="Lab tests">
        <EmptyState title="No site to show" description="You have not been assigned to an open site." headingLevel={2} />
      </Page>
    );
  return (
    <Page title={`Lab tests, ${site.name}`}>
      <SegmentedControl label="Show" value={view} onChange={(v) => setParams({ view: v }, { replace: true })}>
        {Object.entries(views).map(([v, { label }]) => (
          <SegmentedControlItem key={v} value={v} label={label} />
        ))}
      </SegmentedControl>
      <LabWorkList key={site.id + view} siteId={site.id} view={view} />
    </Page>
  );
}

function outsideRange({ outside, notChecked, tests }: Schemas['LabWorkItem']) {
  return (
    <VStack>
      {outside > 0 ? <Text weight="semibold">{`${outside} of ${tests.length}`}</Text> : <Text>None</Text>}
      {/* "None" must not be read as "nothing to worry about". */}
      {notChecked > 0 && <Text>{`${notChecked} not checked, read it`}</Text>}
    </VStack>
  );
}

/** With a `limit`, only the first few, for the home page. */
export function LabWorkList({ siteId, view, limit }: { siteId: string; view: View; limit?: number }) {
  const [page, setPage] = useState(1);
  const work = useQuery({
    queryKey: ['labs', siteId, view, page],
    queryFn: () => call(api.GET('/api/labs', { params: { query: { siteId, view, page } } })),
    placeholderData: keepPreviousData,
  });
  const hasResults = view === 'ToReview' || view === 'ToRelease';
  return (
    <Loaded query={work}>
      {({ items, total, pageSize }) => (
        <>
          {!limit && <Text>Only patients whose record you may open are listed. Urgent first, then the oldest.</Text>}
          <Table
            data={items.slice(0, limit)}
            idKey="id"
            density="compact"
            verticalAlign="top"
            aria-label={views[view].label}
            emptyState={<EmptyState title={views[view].empty} isCompact headingLevel={2} />}
            columns={[
              {
                key: 'patient',
                header: 'Patient',
                width: proportional(1, { minWidth: 130 }),
                renderCell: (o) => (
                  <VStack>
                    <Link href={`/patients/${o.patientId}/labs`}>{o.patient}</Link>
                    <Text type="supporting">{o.clinicId}</Text>
                  </VStack>
                ),
              },
              {
                key: 'tests',
                header: 'Tests',
                width: proportional(1.4, { minWidth: 140 }),
                renderCell: (o) => (
                  <VStack gap={1}>
                    <HStack gap={2} wrap="wrap" vAlign="center">
                      {o.priority === 'Urgent' && <Urgent />}
                      <Text>{o.tests.join(', ')}</Text>
                    </HStack>
                    {view === 'AwaitingResults' && o.resultsIn > 0 && <Text type="supporting">{`${o.resultsIn} of ${o.tests.length} in`}</Text>}
                  </VStack>
                ),
              },
              ...(hasResults
                ? [{ key: 'outside', header: 'Outside range', width: pixel(130), renderCell: outsideRange }]
                : []),
              { key: 'orderedAt', header: 'Ordered', width: proportional(0.7, { minWidth: 118 }), renderCell: (o) => showWhen(o.orderedAt) },
              { key: 'reviewer', header: 'Reviewing doctor', width: proportional(0.8, { minWidth: 120 }) },
            ]}
          />
          {limit && total > limit && <Text>And {total - limit} more.</Text>}
          {!limit && total > pageSize && <Pagination page={page} onChange={setPage} totalItems={total} pageSize={pageSize} variant="count" />}
        </>
      )}
    </Loaded>
  );
}
