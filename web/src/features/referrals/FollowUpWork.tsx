import { EmptyState } from '@astryxdesign/core/EmptyState';
import { VStack } from '@astryxdesign/core/Layout';
import { Link } from '@astryxdesign/core/Link';
import { Pagination } from '@astryxdesign/core/Pagination';
import { SegmentedControl, SegmentedControlItem } from '@astryxdesign/core/SegmentedControl';
import { pixel, proportional, Table } from '@astryxdesign/core/Table';
import { Text } from '@astryxdesign/core/Text';
import { keepPreviousData, useQuery } from '@tanstack/react-query';
import { useState } from 'react';
import { useSearchParams } from 'react-router';
import { api, call, type Schemas } from '../../api/client';
import { showDate, showWhen } from '../../app/dates';
import { Page } from '../../app/Page';
import { useCan } from '../../app/session';
import { useSite } from '../../app/site';
import { Loaded } from '../../app/states';
import { Urgent } from '../labs/queries';
import { FollowUpTable } from './FollowUps';
import { statusWords } from './queries';

const views = { Due: 'Due', Later: 'Later', Referrals: 'Referrals' };
type View = keyof typeof views;

export function FollowUpWork() {
  const site = useSite();
  const isClinical = useCan()('ReferralsRead');
  const [params, setParams] = useSearchParams();
  const allowed = (Object.keys(views) as View[]).filter((v) => isClinical || v !== 'Referrals');
  const view = allowed.find((v) => v === params.get('view')) ?? 'Due';
  if (!site)
    return (
      <Page title="Follow-ups">
        <EmptyState title="No site to show" description="You have not been assigned to an open site." headingLevel={2} />
      </Page>
    );
  return (
    <Page title={`Follow-ups, ${site.name}`}>
      <SegmentedControl label="Show" value={view} onChange={(v) => setParams({ view: v }, { replace: true })}>
        {allowed.map((v) => (
          <SegmentedControlItem key={v} value={v} label={views[v]} />
        ))}
      </SegmentedControl>
      {isClinical && <Text>Only patients whose record you may open are listed.</Text>}
      {view === 'Referrals' ? <Referrals key={site.id} siteId={site.id} /> : <List key={site.id + view} siteId={site.id} view={view} />}
    </Page>
  );
}

function List({ siteId, view }: { siteId: string; view: Schemas['FollowUpView'] }) {
  const [page, setPage] = useState(1);
  const list = useQuery({
    queryKey: ['follow-ups', siteId, view, page],
    queryFn: () => call(api.GET('/api/follow-ups', { params: { query: { siteId, view, page } } })),
    placeholderData: keepPreviousData,
  });
  return (
    <Loaded query={list}>
      {({ items, total, pageSize }) => (
        <>
          <FollowUpTable label={view === 'Due' ? 'Due within a week' : 'Later'} items={items} empty={view === 'Due' ? 'Nothing is due within a week' : 'Nothing planned for later'} />
          {total > pageSize && <Pagination page={page} onChange={setPage} totalItems={total} pageSize={pageSize} variant="count" />}
        </>
      )}
    </Loaded>
  );
}

function Referrals({ siteId }: { siteId: string }) {
  const [page, setPage] = useState(1);
  const work = useQuery({
    queryKey: ['referrals', siteId, page],
    queryFn: () => call(api.GET('/api/referrals', { params: { query: { siteId, page } } })),
    placeholderData: keepPreviousData,
  });
  return (
    <Loaded query={work}>
      {({ items, total, pageSize }) => (
        <>
          <Table
            data={items}
            idKey="id"
            density="compact"
            verticalAlign="top"
            aria-label="Open referrals"
            emptyState={<EmptyState title="No open referrals" isCompact />}
            columns={[
              {
                key: 'patient',
                header: 'Patient',
                width: proportional(1, { minWidth: 130 }),
                renderCell: (r) => (
                  <VStack>
                    <Link href={`/patients/${r.patientId}/follow-up`}>{r.patient}</Link>
                    <Text type="supporting">{r.clinicId}</Text>
                  </VStack>
                ),
              },
              {
                key: 'specialty',
                header: 'To',
                width: proportional(1.3, { minWidth: 150 }),
                renderCell: (r) => (
                  <VStack gap={1} hAlign="start">
                    <Text>{r.specialty}</Text>
                    <Text type="supporting">{r.destination}</Text>
                    {r.urgency === 'Urgent' && <Urgent />}
                  </VStack>
                ),
              },
              {
                key: 'status',
                header: 'Status',
                width: proportional(1, { minWidth: 130 }),
                renderCell: (r) => (r.status === 'Booked' ? `Appointment on ${showDate(r.appointmentOn!)}` : statusWords[r.status]),
              },
              { key: 'waitingSince', header: 'Since', width: pixel(106), renderCell: (r) => showWhen(r.waitingSince).split(',')[0] },
            ]}
          />
          {total > pageSize && <Pagination page={page} onChange={setPage} totalItems={total} pageSize={pageSize} variant="count" />}
        </>
      )}
    </Loaded>
  );
}
