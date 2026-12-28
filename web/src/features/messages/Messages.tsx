import { Button } from '@astryxdesign/core/Button';
import { EmptyState } from '@astryxdesign/core/EmptyState';
import { VStack } from '@astryxdesign/core/Layout';
import { Link } from '@astryxdesign/core/Link';
import { Pagination } from '@astryxdesign/core/Pagination';
import { RadioList, RadioListItem } from '@astryxdesign/core/RadioList';
import { SegmentedControl, SegmentedControlItem } from '@astryxdesign/core/SegmentedControl';
import { proportional, Table } from '@astryxdesign/core/Table';
import { Text } from '@astryxdesign/core/Text';
import { keepPreviousData, useQuery } from '@tanstack/react-query';
import { useState } from 'react';
import { useSearchParams } from 'react-router';
import { api, call, type Schemas } from '../../api/client';
import { showWhen } from '../../app/dates';
import { EditDrawer, useSave } from '../../app/EditDrawer';
import { Page, Part } from '../../app/Page';
import { useCan } from '../../app/session';
import { useSite } from '../../app/site';
import { Loaded, SaveError } from '../../app/states';
import { forPatient, usePatientId } from '../patients/queries';

type Message = Schemas['MessageItem'];
const refresh = ['patient', 'messages'];

const statusWords: Record<Message['status'], string> = {
  Queued: 'Waiting to be sent',
  Sent: 'Sent',
  Recorded: 'Not sent, no mail server is set up',
  Failed: 'Failed',
};

/** A message may be on its way, so these lists look again while any is waiting. Marked as background, so that it cannot keep an unattended session open. */
const headers = { 'X-Clinic-Background': '1' };
const whileWaiting = (items?: Message[]) => (items?.some((m) => m.status === 'Queued') ? 30_000 : false);

export function Messages() {
  const site = useSite();
  const [params, setParams] = useSearchParams();
  const isFailed = params.get('view') === 'failed';
  if (!site)
    return (
      <Page title="Messages">
        <EmptyState title="No site to show" description="You have not been assigned to an open site." headingLevel={2} />
      </Page>
    );
  return (
    <Page title={`Messages, ${site.name}`}>
      <SegmentedControl label="Show" value={isFailed ? 'failed' : 'all'} onChange={(view) => setParams({ view }, { replace: true })}>
        <SegmentedControlItem value="all" label="All" />
        <SegmentedControlItem value="failed" label="Failed" />
      </SegmentedControl>
      <Text>Emails to patients. Sent means that the mail server accepted it, not that it was read.</Text>
      <List key={`${site.id}${isFailed}`} siteId={site.id} status={isFailed ? 'Failed' : undefined} />
    </Page>
  );
}

function List({ siteId, status }: { siteId: string; status?: Message['status'] }) {
  const [page, setPage] = useState(1);
  const list = useQuery({
    queryKey: ['messages', siteId, status, page],
    queryFn: () => call(api.GET('/api/messages', { params: { query: { siteId, status, page } }, headers })),
    placeholderData: keepPreviousData,
    refetchInterval: (q) => whileWaiting(q.state.data?.items),
  });
  return (
    <Loaded query={list}>
      {({ items, total, pageSize }) => (
        <>
          <MessageTable label="Messages" items={items} empty={status ? 'No message has failed' : 'No messages yet'} />
          {total > pageSize && <Pagination page={page} onChange={setPage} totalItems={total} pageSize={pageSize} variant="count" />}
        </>
      )}
    </Loaded>
  );
}

export function PatientMessages() {
  const patientId = usePatientId();
  const site = useSite();
  const canWrite = useCan()('MessagesWrite');
  const [isWriting, setIsWriting] = useState(false);
  const list = useQuery({
    queryKey: ['patient', patientId, 'messages'],
    queryFn: () => call(api.GET('/api/patients/{patientId}/messages', { ...forPatient(patientId), headers })),
    refetchInterval: (q) => whileWaiting(q.state.data?.items),
  });
  return (
    <Loaded query={list}>
      {({ items, whyNot }) => (
        <Part title="Messages" actions={canWrite && !whyNot && site && <Button label="Send message" onClick={() => setIsWriting(true)} />}>
          {whyNot && <Text>{whyNot}</Text>}
          <MessageTable label="Messages" items={items} empty="No messages yet" hidesPatient />
          {isWriting && site && <Write patientId={patientId} site={site} onClose={() => setIsWriting(false)} />}
        </Part>
      )}
    </Loaded>
  );
}

function MessageTable({ label, items, empty, hidesPatient }: { label: string; items: Message[]; empty: string; hidesPatient?: boolean }) {
  const canWrite = useCan()('MessagesWrite');
  return (
    <Table
      data={items}
      idKey="id"
      density="compact"
      verticalAlign="top"
      aria-label={label}
      emptyState={<EmptyState title={empty} isCompact headingLevel={2} />}
      columns={[
        ...(hidesPatient
          ? []
          : [
              {
                key: 'patient',
                header: 'Patient',
                width: proportional(1.05, { minWidth: 105 }),
                renderCell: (m: Message) => <Link href={`/patients/${m.patientId}/messages`}>{m.patient}</Link>,
              },
            ]),
        {
          key: 'subject',
          header: 'Message',
          width: proportional(1.6, { minWidth: 160 }),
          renderCell: (m) => (
            <VStack>
              <Text>{m.subject}</Text>
              <Text type="supporting" style={{ overflowWrap: 'anywhere' }}>
                {m.recipient}
              </Text>
            </VStack>
          ),
        },
        {
          key: 'status',
          header: 'Status',
          width: proportional(1.35, { minWidth: 135 }),
          renderCell: (m) => (
            <VStack gap={1} hAlign="start">
              <Text>{statusWords[m.status]}</Text>
              {m.problem && <Text type="supporting">{m.problem}</Text>}
              {canWrite && m.status === 'Failed' && <TryAgain message={m} />}
            </VStack>
          ),
        },
        {
          key: 'createdAt',
          header: 'Written',
          width: proportional(1.1, { minWidth: 110 }),
          renderCell: (m) => (
            <VStack>
              <Text>{showWhen(m.createdAt)}</Text>
              <Text type="supporting">{m.by ?? 'Automatic'}</Text>
            </VStack>
          ),
        },
      ]}
    />
  );
}

function TryAgain({ message: m }: { message: Message }) {
  const send = useSave(() => call(api.POST('/api/patients/{patientId}/messages/{id}/try-again', { params: { path: { patientId: m.patientId, id: m.id } } })), {
    refresh,
    message: 'Waiting to be sent again',
  });
  return (
    <>
      <Button size="sm" label={`Try again: ${m.subject}, ${m.patient}`} isLoading={send.isPending} onClick={() => send.mutate()}>
        Try again
      </Button>
      <SaveError error={send.error} />
    </>
  );
}

function Write({ patientId, site, onClose }: { patientId: string; site: { id: string; name: string }; onClose: () => void }) {
  // Made once, so that pressing the button twice sends one.
  const [id] = useState(() => crypto.randomUUID());
  const [kind, setKind] = useState<Message['kind']>('AskToBook');
  const save = useSave(() => call(api.POST('/api/patients/{patientId}/messages', { ...forPatient(patientId), body: { id, siteId: site.id, kind } })), {
    refresh,
    message: 'Waiting to be sent',
    onDone: onClose,
  });
  return (
    <EditDrawer title="Send message" save={save} submitLabel="Send" onClose={onClose}>
      <Text>Email is not private enough for clinical details, so the wording is fixed. It gives the name and phone number of {site.name}.</Text>
      <RadioList label="Message" value={kind} onChange={(v) => setKind(v as Message['kind'])}>
        <RadioListItem value="AskToBook" label="Please book an appointment" />
        <RadioListItem value="AskToCall" label="Please call us" description="Says only that you would like to speak to them" />
      </RadioList>
    </EditDrawer>
  );
}
