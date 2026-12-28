import { Banner } from '@astryxdesign/core/Banner';
import { Button } from '@astryxdesign/core/Button';
import { EmptyState } from '@astryxdesign/core/EmptyState';
import { Link } from '@astryxdesign/core/Link';
import { Pagination } from '@astryxdesign/core/Pagination';
import { pixel, proportional, Table } from '@astryxdesign/core/Table';
import { Text } from '@astryxdesign/core/Text';
import { TextArea } from '@astryxdesign/core/TextArea';
import { TextInput } from '@astryxdesign/core/TextInput';
import { keepPreviousData, useQuery } from '@tanstack/react-query';
import { useDeferredValue, useState } from 'react';
import { useLocation, useNavigate } from 'react-router';
import { api, call, type Schemas } from '../../api/client';
import { showDate } from '../../app/dates';
import { EditDrawer, useSave } from '../../app/EditDrawer';
import { Page } from '../../app/Page';
import { useCan, useSession } from '../../app/session';
import { fieldStatus, Loaded } from '../../app/states';
import { forPatient } from './queries';

type Match = Schemas['PatientMatch'];

/** Kept in memory so that coming back from a record returns to the same results. Never in the address. */
let last = { text: '', page: 1 };

/** The next visit to the page starts with this search. */
export const showPatients = (text: string) => {
  last = { text, page: 1 };
};

/** Starts afresh on each visit, even from the page itself. */
export const PatientSearch = () => <Body key={useLocation().key} />;

function Body() {
  const can = useCan();
  const { role } = useSession();
  const [search, setSearch] = useState(last);
  const [requesting, setRequesting] = useState<Match>();
  const query = useDeferredValue(search);
  const change = (next: typeof last) => {
    last = next;
    setSearch(next);
  };
  const found = useQuery({
    queryKey: ['patients', query],
    queryFn: () => call(api.POST('/api/patients/search', { body: query })),
    placeholderData: keepPreviousData,
  });
  const isClinician = role === 'Doctor' || role === 'Nurse';

  return (
    <Page title="Patients" actions={can('DemographicsWrite') && <Button label="Register patient" variant="primary" href="/patients/new" />}>
      <TextInput
        label="Find a patient"
        description="Name, date of birth, phone, NHS number or clinic ID"
        type="search"
        value={search.text}
        onChange={(text) => change({ text, page: 1 })}
        width="min(100%, 420px)"
        autoComplete="off"
        hasClear
      />
      <Loaded query={found}>
        {({ items, total, pageSize }) => (
          <>
            <Text type="supporting" role="status">
              {query.text.trim() ? `${total} found` : isClinician ? `${total} patients you can open` : `${total} active patients`}
            </Text>
            <Table
              data={items}
              idKey="id"
              density="compact"
              aria-label="Patients"
              emptyState={
                query.text.trim() ? (
                  <EmptyState title="Nobody found" description="Check the spelling, or try the date of birth." isCompact headingLevel={2} />
                ) : (
                  <EmptyState title="No patients to show" description="Patients assigned to you appear here. Search to find anyone else." isCompact headingLevel={2} />
                )
              }
              columns={[
                {
                  key: 'lastName',
                  header: 'Name',
                  width: proportional(1, { minWidth: 140 }),
                  renderCell: (p) => {
                    const name = `${p.lastName}, ${p.firstName}`;
                    return p.canOpen ? <Link href={`/patients/${p.id}`}>{name}</Link> : name;
                  },
                },
                { key: 'dateOfBirth', header: 'Date of birth', width: pixel(150), renderCell: (p) => showDate(p.dateOfBirth) },
                { key: 'clinicId', header: 'Clinic ID', width: pixel(120) },
                { key: 'isActive', header: 'Status', width: pixel(110), renderCell: (p) => (p.isActive ? 'Active' : 'Inactive') },
                ...(can('EmergencyAccessRequest')
                  ? [
                      {
                        key: 'access',
                        header: 'Access',
                        width: pixel(170),
                        renderCell: (p: Match) =>
                          p.canOpen ? (
                            'Can open'
                          ) : (
                            <Button size="sm" label={`Request access to ${p.firstName} ${p.lastName}`} onClick={() => setRequesting(p)}>
                              Request access
                            </Button>
                          ),
                      },
                    ]
                  : []),
              ]}
            />
            {total > pageSize && (
              <Pagination page={search.page} onChange={(page) => change({ ...search, page })} totalItems={total} pageSize={pageSize} variant="count" />
            )}
          </>
        )}
      </Loaded>
      {requesting && <RequestAccess patient={requesting} onClose={() => setRequesting(undefined)} />}
    </Page>
  );
}

function RequestAccess({ patient, onClose }: { patient: Match; onClose: () => void }) {
  const [reason, setReason] = useState('');
  const navigate = useNavigate();
  const { emergencyHours } = useSession();
  const hours = emergencyHours === 1 ? '1 hour' : `${emergencyHours} hours`;
  const save = useSave(() => call(api.POST('/api/patients/{patientId}/emergency-access', { ...forPatient(patient.id), body: { reason } })), {
    refresh: ['patients', 'patient'],
    message: `Access given for ${hours}`,
    onDone: () => void navigate(`/patients/${patient.id}`),
  });
  return (
    <EditDrawer title="Request emergency access" save={save} submitLabel="Open record" onClose={onClose}>
      <Text>
        {patient.firstName} {patient.lastName}, born {showDate(patient.dateOfBirth)}, {patient.clinicId}
      </Text>
      <Banner
        status="warning"
        title="You are not on this patient's care team"
        description={`Your name, the time and your reason are recorded. An administrator reviews every request. Access lasts ${hours}.`}
      />
      <TextArea label="Why do you need this record now?" value={reason} onChange={setReason} rows={4} status={fieldStatus(save.error, 'reason')} />
    </EditDrawer>
  );
}
