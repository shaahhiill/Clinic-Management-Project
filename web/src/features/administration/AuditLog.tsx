import { DateInput } from '@astryxdesign/core/DateInput';
import { EmptyState } from '@astryxdesign/core/EmptyState';
import { HStack, VStack } from '@astryxdesign/core/Layout';
import { Pagination } from '@astryxdesign/core/Pagination';
import { Selector } from '@astryxdesign/core/Selector';
import { proportional, Table } from '@astryxdesign/core/Table';
import { Text } from '@astryxdesign/core/Text';
import { TextInput } from '@astryxdesign/core/TextInput';
import { keepPreviousData, useQuery } from '@tanstack/react-query';
import { useDeferredValue, useState } from 'react';
import { api, ApiError, call, type Schemas } from '../../api/client';
import { addDays, showWhen, today, type ISODate } from '../../app/dates';
import { Page } from '../../app/Page';
import { fieldStatus, Loaded } from '../../app/states';
import { useStaff } from '../organisation/queries';

const actions: Record<string, string> = {
  viewed: 'Opened',
  created: 'Added',
  updated: 'Changed',
  deleted: 'Removed',
  printed: 'Printed',
  exported: 'Downloaded',
  shared: 'Sent to a colleague',
  searched: 'Searched for a patient',
  'record-refused': 'Refused a record',
  'access-refused': 'Refused an area',
  'signed-in': 'Signed in',
  'signed-out': 'Signed out',
  'demo-started': 'Started the demo',
  'sign-in-failed': 'Failed to sign in',
  'locked-out': 'Locked out',
  'authenticator-failed': 'Wrong authenticator code',
  'authenticator-enabled': 'Turned on authenticator',
  'authenticator-reset': 'Reset authenticator',
  invited: 'Invited',
  'password-reset-requested': 'Asked for a password link',
  'password-changed': 'Changed password',
  'password-refused': 'Wrong current password',
  'email-changed': 'Changed own email',
  'identity-confirmed': 'Confirmed with a code',
  'note-signed': 'Signed a note',
  'interaction-accepted': 'Accepted an interaction warning',
  'medicine-issued': 'Gave medicine from stock',
  'ai-used': 'Used the AI',
  'duplicate-dismissed': 'Registered despite a likely duplicate',
};

/** "CareAssignment" and "BookingDaysBefore" are names from the code. */
const inWords = (name: string) => name.replace(/([a-z])([A-Z])/g, (_, a: string, b: string) => `${a} ${b.toLowerCase()}`);

type Search = Omit<Schemas['AuditSearch'], 'userId' | 'action'> & { userId: string | null; action: string | null };

export function AuditLog() {
  const staff = useStaff();
  const [search, setSearch] = useState<Search>(() => ({ from: addDays(today(), -7), to: today(), userId: null, action: null, clinicId: '', page: 1 }));
  const query = useDeferredValue(search);
  const change = (next: Partial<Search>) => setSearch({ ...search, page: 1, ...next });
  const log = useQuery({
    queryKey: ['audit', query],
    queryFn: () => call(api.POST('/api/audit/search', { body: query })),
    // A clinic ID is searched for once it is complete, so that typing one does not fill the log with searches.
    enabled: !query.clinicId || /^(c-)?\d{4,}$/i.test(query.clinicId.trim()),
    placeholderData: keepPreviousData,
  });
  const hasFieldError = log.error instanceof ApiError && Object.keys(log.error.fields).length > 0;
  return (
    <Page title="Audit log">
      <Text>Who opened or changed what. It can only be added to, and reading it is recorded too. Changes show which details changed, never what they said.</Text>
      <HStack gap={3} vAlign="start" wrap="wrap">
        <DateInput label="From" weekStartsOn="mon" value={search.from as ISODate} onChange={(from) => from && change({ from })} width={182} />
        <DateInput label="To" weekStartsOn="mon" value={search.to as ISODate} onChange={(to) => to && change({ to })} width={182} status={fieldStatus(log.error, 'to')} />
        <TextInput label="Patient's clinic ID" placeholder="C-001001" value={search.clinicId ?? ''} onChange={(clinicId) => change({ clinicId })} width={180} autoComplete="off" hasClear status={fieldStatus(log.error, 'clinicId')} />
        <Selector label="Person" options={(staff.data ?? []).map((s) => ({ value: s.id, label: s.name }))} value={search.userId} onChange={(userId) => change({ userId })} hasClear hasSearch placeholder="Everyone" width={200} />
        <Selector label="Action" options={Object.entries(actions).map(([value, label]) => ({ value, label }))} value={search.action} onChange={(action) => change({ action })} hasClear hasSearch placeholder="Everything" width={220} />
      </HStack>
      {!hasFieldError && (
        <Loaded query={log}>
          {({ items, total, pageSize }) => (
            <>
              <Text type="supporting" role="status">
                {total === 1 ? '1 entry' : `${total.toLocaleString('en-GB')} entries`}, newest first
              </Text>
              <Table
                data={items}
                idKey="id"
                density="compact"
                verticalAlign="top"
                aria-label="Audit log"
                emptyState={<EmptyState title="Nothing recorded" description="Try other dates or fewer filters." isCompact headingLevel={2} />}
                columns={[
                  { key: 'at', header: 'When', width: proportional(0.7, { minWidth: 116 }), renderCell: (e) => showWhen(e.at) },
                  {
                    key: 'person',
                    header: 'Who',
                    width: proportional(1, { minWidth: 112 }),
                    renderCell: (e) => (
                      <VStack>
                        <Text>{e.person ?? (e.action === 'sign-in-failed' ? 'Unknown' : 'The system')}</Text>
                        {e.role && <Text type="supporting">{e.role}</Text>}
                      </VStack>
                    ),
                  },
                  {
                    key: 'action',
                    header: 'What',
                    width: proportional(1.5, { minWidth: 160 }),
                    renderCell: (e) => (
                      <VStack>
                        <Text>
                          {actions[e.action] ?? e.action}
                          {e.subject && `: ${inWords(e.subject).toLowerCase()}`}
                        </Text>
                        {e.staff && <Text type="supporting">Staff: {e.staff}</Text>}
                        {e.fields.length > 0 && <Text type="supporting">{e.fields.map(inWords).join(', ')}</Text>}
                      </VStack>
                    ),
                  },
                  {
                    key: 'patient',
                    header: 'Patient',
                    width: proportional(1, { minWidth: 112 }),
                    renderCell: (e) =>
                      e.patient ? (
                        <VStack>
                          <Text>{e.patient}</Text>
                          <Text type="supporting">{e.clinicId}</Text>
                        </VStack>
                      ) : (
                        '–'
                      ),
                  },
                ]}
              />
              {total > pageSize && <Pagination page={search.page} onChange={(page) => setSearch({ ...search, page })} totalItems={total} pageSize={pageSize} variant="count" />}
            </>
          )}
        </Loaded>
      )}
    </Page>
  );
}
