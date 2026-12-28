import { Banner } from '@astryxdesign/core/Banner';
import { Button } from '@astryxdesign/core/Button';
import { EmptyState } from '@astryxdesign/core/EmptyState';
import { MultiSelector } from '@astryxdesign/core/MultiSelector';
import { Selector } from '@astryxdesign/core/Selector';
import { Switch } from '@astryxdesign/core/Switch';
import { pixel, proportional, Table } from '@astryxdesign/core/Table';
import { TextInput } from '@astryxdesign/core/TextInput';
import { useQuery } from '@tanstack/react-query';
import { useState } from 'react';
import { api, call, type Schemas } from '../../api/client';
import { EditDrawer, useSave } from '../../app/EditDrawer';
import { Page } from '../../app/Page';
import { useCan } from '../../app/session';
import { fieldStatus, Loaded, SaveError } from '../../app/states';
import { useSites, useStaff } from './queries';

type Role = NonNullable<Schemas['Role']>;
type Account = Schemas['StaffAccount'];
const roles: Role[] = ['Admin', 'Doctor', 'Nurse', 'Receptionist', 'Billing'];

export function Staff() {
  const staff = useStaff();
  const sites = useSites();
  const canEdit = useCan()('UsersManage');
  const [find, setFind] = useState('');
  const [editing, setEditing] = useState<'new' | { id: string }>();
  const close = () => setEditing(undefined);
  const siteName = (id: string) => sites.data?.find((s) => s.id === id)?.name;

  return (
    <Page title="Staff" actions={canEdit && <Button label="Add staff" variant="primary" onClick={() => setEditing('new')} />}>
      <TextInput label="Find by name, role or specialty" type="search" value={find} onChange={setFind} width={320} hasClear />
      <Loaded query={staff}>
        {(list) => {
          const words = find.toLowerCase().trim();
          const rows = list.filter((s) => [s.name, s.role, s.jobTitle, s.specialty].some((x) => x?.toLowerCase().includes(words)));
          return (
            <Table
              data={rows}
              idKey="id"
              density="compact"
              aria-label="Staff"
              emptyState={<EmptyState title="Nobody matches" description="Try part of a name." isCompact headingLevel={2} />}
              columns={[
                { key: 'name', header: 'Name', width: proportional(1, { minWidth: 120 }) },
                { key: 'role', header: 'Role', width: pixel(130) },
                { key: 'jobTitle', header: 'Job title', width: proportional(1, { minWidth: 105 }), renderCell: (s) => s.jobTitle ?? '–' },
                { key: 'specialty', header: 'Specialty', width: proportional(1, { minWidth: 110 }), renderCell: (s) => s.specialty ?? '–' },
                {
                  key: 'siteIds',
                  header: 'Sites',
                  width: proportional(1, { minWidth: 120 }),
                  // People at sites this user does not work at are listed without naming those sites.
                  renderCell: (s) => (s.role === 'Admin' ? 'All' : s.siteIds.map(siteName).filter(Boolean).join(', ') || 'Another site'),
                },
                { key: 'isActive', header: 'Account', width: pixel(110), renderCell: (s) => (s.isActive ? 'Active' : 'Closed') },
                ...(canEdit
                  ? [
                      {
                        key: 'edit',
                        header: 'Actions',
                        width: pixel(100),
                        renderCell: (s: Schemas['StaffListItem']) => (
                          <Button label={`Edit ${s.name}`} size="sm" variant="ghost" onClick={() => setEditing({ id: s.id })}>
                            Edit
                          </Button>
                        ),
                      },
                    ]
                  : []),
              ]}
            />
          );
        }}
      </Loaded>
      {editing === 'new' && <StaffForm onClose={close} />}
      {typeof editing === 'object' && <EditStaff id={editing.id} onClose={close} />}
    </Page>
  );
}

function EditStaff({ id, onClose }: { id: string; onClose: () => void }) {
  const account = useQuery({
    queryKey: ['staff', id],
    queryFn: () => call(api.GET('/api/staff/{id}', { params: { path: { id } } })),
    gcTime: 0,
  });
  return account.data ? <StaffForm account={account.data} onClose={onClose} /> : null;
}

function StaffForm({ account, onClose }: { account?: Account; onClose: () => void }) {
  const sites = useSites();
  const [name, setName] = useState(account?.name ?? '');
  const [email, setEmail] = useState(account?.email ?? '');
  const [role, setRole] = useState<Role | undefined>(account?.role ?? undefined);
  const [jobTitle, setJobTitle] = useState(account?.jobTitle ?? '');
  const [specialty, setSpecialty] = useState(account?.specialty ?? '');
  const [registrationNumber, setRegistrationNumber] = useState(account?.registrationNumber ?? '');
  const [siteIds, setSiteIds] = useState(account?.siteIds ?? []);
  const [isActive, setIsActive] = useState(account?.isActive ?? true);
  const isClinical = role === 'Doctor' || role === 'Nurse';

  const save = useSave<unknown>(
    () => {
      const body = { name, email, role: role!, jobTitle, specialty, registrationNumber, siteIds, isActive, version: account?.version ?? null };
      return account
        ? call(api.PUT('/api/staff/{id}', { params: { path: { id: account.id } }, body }))
        : call(api.POST('/api/staff', { body }));
    },
    { refresh: ['staff'], message: account ? `${name} saved` : `${name} added. A link to choose a password is on its way.`, onDone: onClose },
  );
  const path = { params: { path: { id: account?.id ?? '' } } };
  const invite = useSave(() => call(api.POST('/api/staff/{id}/invite', path)), { refresh: [], message: `Link sent to ${email}` });
  const resetAuthenticator = useSave(() => call(api.POST('/api/staff/{id}/reset-authenticator', path)), {
    refresh: ['staff'],
    message: `${name} can now set up a new phone`,
    onDone: onClose,
  });

  return (
    <EditDrawer title={account ? `Edit ${account.name}` : 'Add staff'} save={save} onClose={onClose}>
      <TextInput label="Name" description="As patients and colleagues will see it." value={name} onChange={setName} status={fieldStatus(save.error, 'name')} />
      <TextInput
        label="Email"
        type="email"
        value={email}
        onChange={setEmail}
        isReadOnly={account && !account.canChangeEmail}
        description={account && !account.canChangeEmail ? 'Only the owner can change this, in My account.' : undefined}
        status={fieldStatus(save.error, 'email')}
      />
      <Selector
        label="Role"
        description="Decides what this person can see and do."
        options={roles}
        value={role}
        onChange={(v) => setRole(v as Role)}
        status={fieldStatus(save.error, 'role') ?? (save.error && !role ? { type: 'error', message: 'Choose a role.' } : undefined)}
      />
      <MultiSelector
        label="Sites"
        options={(sites.data ?? []).map((s) => ({ value: s.id, label: s.name }))}
        value={siteIds}
        onChange={(v) => setSiteIds(v)}
        triggerDisplay="labels"
        status={fieldStatus(save.error, 'siteIds')}
      />
      <TextInput label="Job title" value={jobTitle} onChange={setJobTitle} isOptional />
      {isClinical && <TextInput label="Specialty" value={specialty} onChange={setSpecialty} isOptional />}
      {isClinical && (
        <TextInput
          label="Registration number"
          description="Recorded only. It is not checked against the professional register."
          value={registrationNumber}
          onChange={setRegistrationNumber}
          isOptional
        />
      )}
      {account && (
        <Switch label="Account active" description="Closing an account signs the person out at once and ends their password. Their records stay. Opening it again sends them a new link." value={isActive} onChange={setIsActive} />
      )}
      {account && !account.hasSignedIn && (
        <Banner
          status="info"
          title="No password chosen yet"
          endContent={<Button label="Send the link again" isLoading={invite.isPending} onClick={() => invite.mutate()} />}
        />
      )}
      <SaveError error={invite.error ?? resetAuthenticator.error} retry={() => (invite.error ? invite : resetAuthenticator).mutate()} />
      {account?.hasAuthenticator && (
        <Banner
          status="info"
          title="Two-step sign-in is on"
          description="Reset it only after checking who is asking."
          endContent={<Button label="Reset for a new phone" isLoading={resetAuthenticator.isPending} onClick={() => resetAuthenticator.mutate()} />}
        />
      )}
    </EditDrawer>
  );
}
