import { Button } from '@astryxdesign/core/Button';
import { EmptyState } from '@astryxdesign/core/EmptyState';
import { HStack } from '@astryxdesign/core/Layout';
import { Pagination } from '@astryxdesign/core/Pagination';
import { SegmentedControl, SegmentedControlItem } from '@astryxdesign/core/SegmentedControl';
import { pixel, proportional, Table } from '@astryxdesign/core/Table';
import { Text } from '@astryxdesign/core/Text';
import { TextInput } from '@astryxdesign/core/TextInput';
import { keepPreviousData, useQuery } from '@tanstack/react-query';
import { useDeferredValue, useState } from 'react';
import { useSearchParams } from 'react-router';
import { api, call, type Schemas } from '../../api/client';
import { showDate } from '../../app/dates';
import { EditDrawer, useSave } from '../../app/EditDrawer';
import { Page } from '../../app/Page';
import { useCan } from '../../app/session';
import { useSite } from '../../app/site';
import { fieldStatus, Loaded } from '../../app/states';
import { typeWords } from '../appointments/queries';
import { InvoiceTable } from './InvoiceTable';
import { showMoney } from './queries';

const views = { visits: 'Visits to invoice', Owed: 'Owed', Drafts: 'Drafts', All: 'All' };
type View = keyof typeof views;
const empty = { Owed: 'Nothing is owed at this site', Drafts: 'No drafts', All: 'No invoices yet' };

export function Invoices() {
  const site = useSite();
  const canWrite = useCan()('InvoicesWrite');
  const [params, setParams] = useSearchParams();
  const allowed = (Object.keys(views) as View[]).filter((v) => canWrite || v === 'Owed' || v === 'All');
  const view = allowed.find((v) => v === params.get('view')) ?? allowed[0]!;
  const [text, setText] = useState('');
  const number = Number(useDeferredValue(text).replace(/\D/g, '').slice(0, 9));

  if (!site)
    return (
      <Page title="Invoices">
        <EmptyState title="No site to show" description="You have not been assigned to an open site." headingLevel={2} />
      </Page>
    );
  return (
    <Page title={`Invoices, ${site.name}`}>
      <HStack gap={4} vAlign="end" wrap="wrap">
        <SegmentedControl label="Show" value={number ? '' : view} onChange={(v) => { setText(''); setParams({ view: v }, { replace: true }); }}>
          {allowed.map((v) => (
            <SegmentedControlItem key={v} value={v} label={views[v]} />
          ))}
        </SegmentedControl>
        <TextInput label="Find by invoice number" type="search" value={text} onChange={setText} width={220} autoComplete="off" hasClear />
      </HStack>
      {view === 'visits' && !number ? (
        <Visits key={site.id} siteId={site.id} />
      ) : (
        <List key={`${site.id} ${view} ${number}`} siteId={site.id} view={number || view === 'visits' ? 'All' : view} number={number || undefined} />
      )}
    </Page>
  );
}

function List({ siteId, view, number }: { siteId: string; view: Schemas['InvoiceView']; number?: number }) {
  const [page, setPage] = useState(1);
  const list = useQuery({
    queryKey: ['invoices', siteId, view, number, page],
    queryFn: () => call(api.GET('/api/invoices', { params: { query: { siteId, view, number, page } } })),
    placeholderData: keepPreviousData,
  });
  return (
    <Loaded query={list}>
      {({ items, total, pageSize, owed, overdue }) => (
        <>
          {view === 'Owed' && (
            <Text role="status">
              Patients owe {showMoney(owed)}, of which {showMoney(overdue)} is overdue.
            </Text>
          )}
          <InvoiceTable label="Invoices" items={items} empty={number ? 'No invoice with this number at this site' : empty[view]} />
          {total > pageSize && <Pagination page={page} onChange={setPage} totalItems={total} pageSize={pageSize} variant="count" />}
        </>
      )}
    </Loaded>
  );
}

type Visit = Schemas['VisitToInvoice'];

function Visits({ siteId }: { siteId: string }) {
  const [page, setPage] = useState(1);
  const [skipping, setSkipping] = useState<Visit>();
  const visits = useQuery({
    queryKey: ['invoices', 'visits', siteId, page],
    queryFn: () => call(api.GET('/api/invoices/visits', { params: { query: { siteId, page } } })),
    placeholderData: keepPreviousData,
  });
  return (
    <>
      <Loaded query={visits}>
        {({ items, total, pageSize }) => (
          <>
            <Text role="status">
              {total === 1 ? '1 finished visit has' : `${total} finished visits have`} no invoice.
            </Text>
            <Table
              data={items}
              idKey="appointmentId"
              density="compact"
              aria-label="Visits to invoice"
              emptyState={<EmptyState title="Every finished visit has been dealt with" isCompact headingLevel={2} />}
              columns={[
                { key: 'date', header: 'Date', width: pixel(120), renderCell: (v) => showDate(v.date) },
                { key: 'patient', header: 'Patient', width: proportional(1, { minWidth: 130 }) },
                { key: 'clinician', header: 'Clinician', width: proportional(1, { minWidth: 130 }) },
                { key: 'type', header: 'Type', width: pixel(130), renderCell: (v) => typeWords[v.type] },
                {
                  key: 'actions',
                  header: 'Actions',
                  width: pixel(250),
                  renderCell: (v) => (
                    <HStack gap={1}>
                      <Button size="sm" label={`Create invoice for ${v.patient}, ${showDate(v.date)}`} href={`/patients/${v.patientId}/billing/new?visit=${v.appointmentId}`}>
                        Create invoice
                      </Button>
                      <Button size="sm" variant="ghost" label={`Do not charge ${v.patient}, ${showDate(v.date)}`} onClick={() => setSkipping(v)}>
                        Do not charge
                      </Button>
                    </HStack>
                  ),
                },
              ]}
            />
            {total > pageSize && <Pagination page={page} onChange={setPage} totalItems={total} pageSize={pageSize} variant="count" />}
          </>
        )}
      </Loaded>
      {skipping && <DoNotCharge visit={skipping} onClose={() => setSkipping(undefined)} />}
    </>
  );
}

function DoNotCharge({ visit, onClose }: { visit: Visit; onClose: () => void }) {
  const [reason, setReason] = useState('');
  const save = useSave(
    () => call(api.POST('/api/invoices/visits/{appointmentId}/no-charge', { params: { path: { appointmentId: visit.appointmentId } }, body: { reason } })),
    { refresh: ['invoices'], message: 'Visit marked as not charged', onDone: onClose },
  );
  return (
    <EditDrawer title="Do not charge for this visit" save={save} submitLabel="Do not charge" onClose={onClose}>
      <Text>
        {visit.patient}, {showDate(visit.date)} with {visit.clinician}. The visit leaves this list for good.
      </Text>
      <TextInput label="Reason" value={reason} onChange={setReason} status={fieldStatus(save.error, 'reason')} hasAutoFocus />
    </EditDrawer>
  );
}
