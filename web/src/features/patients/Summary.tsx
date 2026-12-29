import { Banner } from '@astryxdesign/core/Banner';
import { Button } from '@astryxdesign/core/Button';
import { DateInput } from '@astryxdesign/core/DateInput';
import { EmptyState } from '@astryxdesign/core/EmptyState';
import { HStack, VStack } from '@astryxdesign/core/Layout';
import { MetadataList, MetadataListItem } from '@astryxdesign/core/MetadataList';
import { Selector } from '@astryxdesign/core/Selector';
import { Switch } from '@astryxdesign/core/Switch';
import { pixel, proportional, Table } from '@astryxdesign/core/Table';
import { useQuery } from '@tanstack/react-query';
import { useState } from 'react';
import { api, call, type Schemas } from '../../api/client';
import { addDays, showDate, today, type ISODate } from '../../app/dates';
import { EditDrawer, useSave } from '../../app/EditDrawer';
import { Part } from '../../app/Page';
import { useCan } from '../../app/session';
import { fieldStatus, Loaded } from '../../app/states';
import { PatientSummary } from '../ai/PatientSummary';
import { useStaff } from '../organisation/queries';
import { PatientFields, type PatientInput } from './PatientFields';
import { PatientAccount } from '../portal/PatientAccount';
import { forPatient, usePatientId } from './queries';

export function Summary() {
  const can = useCan();
  const patientId = usePatientId();
  return (
    <VStack gap={8} maxWidth={820}>
      {/* The key empties it when another patient is opened. */}
      {can('AiAssist') && <PatientSummary key={patientId} patientId={patientId} />}
      <Details />
      {can('CareTeamRead') && <CareTeam />}
      {can('PortalInvite') && <PatientAccount patientId={patientId} />}
    </VStack>
  );
}

function Details() {
  const patientId = usePatientId();
  const canEdit = useCan()('DemographicsWrite');
  const [isEditing, setIsEditing] = useState(false);
  const [hasClosedAccount, setHasClosedAccount] = useState(false);
  const details = useQuery({
    queryKey: ['patient', patientId, 'details'],
    queryFn: () => call(api.GET('/api/patients/{patientId}/details', forPatient(patientId))),
  });
  return (
    <Part title="Details" actions={canEdit && details.data && <Button label="Edit details" onClick={() => setIsEditing(true)} />}>
      {hasClosedAccount && (
        <Banner
          status="warning"
          role="alert"
          title="The patient portal account was closed"
          description="It belonged to the old email address. To use the new one, the patient needs a new invitation in person."
        />
      )}
      <Loaded query={details} rows={5}>
        {(d) => (
          <MetadataList columns="single">
            <MetadataListItem label="Phone">{d.phone ?? 'Not recorded'}</MetadataListItem>
            <MetadataListItem label="Email">{d.email ? `${d.email} (${d.allowsEmail ? 'may be used for messages' : 'not to be used for messages'})` : 'Not recorded'}</MetadataListItem>
            <MetadataListItem label="Address">{d.address ?? 'Not recorded'}</MetadataListItem>
            <MetadataListItem label="Next of kin">{[d.nextOfKinName, d.nextOfKinPhone].filter(Boolean).join(', ') || 'Not recorded'}</MetadataListItem>
          </MetadataList>
        )}
      </Loaded>
      {isEditing && details.data && <EditDetails details={details.data} onClose={() => setIsEditing(false)} onSaved={setHasClosedAccount} />}
    </Part>
  );
}

type EditProps = { details: Schemas['PatientDetails']; onClose: () => void; onSaved: (hasClosedAccount: boolean) => void };

function EditDetails({ details, onClose, onSaved }: EditProps) {
  const patientId = usePatientId();
  const [patient, setPatient] = useState<PatientInput>(details);
  const save = useSave(
    () => call(api.PUT('/api/patients/{patientId}/details', { ...forPatient(patientId), body: patient as Schemas['PatientRequest'] })),
    { refresh: ['patient', 'patients'], message: 'Details saved', onDone: (r) => { onSaved(r.hasClosedAccount); onClose(); } },
  );
  return (
    <EditDrawer title="Edit details" save={save} onClose={onClose}>
      <PatientFields value={patient} onChange={setPatient} error={save.error} />
      <Switch
        label="Active patient"
        description="An inactive patient keeps their record but cannot be booked."
        value={patient.isActive}
        onChange={(isActive) => setPatient({ ...patient, isActive })}
      />
    </EditDrawer>
  );
}

function CareTeam() {
  const patientId = usePatientId();
  const canEdit = useCan()('CareTeamWrite');
  const [isAdding, setIsAdding] = useState(false);
  const team = useQuery({
    queryKey: ['patient', patientId, 'care-team'],
    queryFn: () => call(api.GET('/api/patients/{patientId}/care-team', forPatient(patientId))),
  });
  return (
    <Part title="Care team" actions={canEdit && <Button label="Change care team" onClick={() => setIsAdding(true)} />}>
      <Loaded query={team} rows={2}>
        {(members) => (
          <Table
            data={members}
            idKey="id"
            density="compact"
            aria-label="Care team"
            emptyState={<EmptyState title="No assigned doctor" description="No doctor can open this record routinely until one is assigned." isCompact />}
            columns={[
              { key: 'doctor', header: 'Doctor', width: proportional(1, { minWidth: 110 }) },
              { key: 'role', header: 'Role', width: proportional(1, { minWidth: 90 }), renderCell: (m) => (m.role === 'Assigned' ? 'Assigned doctor' : 'Cover') },
              { key: 'from', header: 'From', width: proportional(1, { minWidth: 98 }), renderCell: (m) => showDate(m.from) },
              { key: 'to', header: 'Until', width: proportional(1, { minWidth: 98 }), renderCell: (m) => (m.to ? showDate(m.to) : 'Continuing') },
              ...(canEdit
                ? [{ key: 'end', header: 'Actions', width: pixel(110), renderCell: (m: Schemas['CareTeamMember']) => <EndCare member={m} /> }]
                : []),
            ]}
          />
        )}
      </Loaded>
      {isAdding && <CareTeamForm onClose={() => setIsAdding(false)} />}
    </Part>
  );
}

function EndCare({ member }: { member: Schemas['CareTeamMember'] }) {
  const patientId = usePatientId();
  const end = useSave(() => call(api.POST('/api/patients/{patientId}/care-team/{id}/end', { params: { path: { patientId, id: member.id } } })), {
    refresh: ['patient', 'patients'],
    message: `${member.doctor} no longer has access through the care team`,
  });
  return (
    <Button size="sm" variant="ghost" label={`End ${member.doctor}, ${member.role.toLowerCase()}`} isLoading={end.isPending} onClick={() => end.mutate()}>
      End
    </Button>
  );
}

function CareTeamForm({ onClose }: { onClose: () => void }) {
  const patientId = usePatientId();
  const doctors = (useStaff().data ?? []).filter((s) => s.role === 'Doctor' && s.isActive);
  const [doctorId, setDoctorId] = useState<string>();
  const [role, setRole] = useState<Schemas['CareRole']>('Assigned');
  const [from, setFrom] = useState<ISODate | undefined>(today());
  const [to, setTo] = useState<ISODate | undefined>(addDays(today(), 14));
  const save = useSave(
    () =>
      call(
        api.POST('/api/patients/{patientId}/care-team', {
          ...forPatient(patientId),
          body: { doctorId: doctorId!, role, from: role === 'Assigned' ? today() : from!, to: role === 'Assigned' ? null : (to ?? null) },
        }),
      ),
    { refresh: ['patient', 'patients'], message: 'Care team changed', onDone: onClose },
  );
  return (
    <EditDrawer title="Change care team" save={save} onClose={onClose}>
      <Selector
        label="Role"
        options={[
          { value: 'Assigned', label: 'Assigned doctor', description: 'Replaces the current one, who loses access now' },
          { value: 'Cover', label: 'Cover', description: 'Extra access between two dates' },
        ]}
        value={role}
        onChange={(v) => setRole(v as typeof role)}
      />
      <Selector
        label="Doctor"
        options={doctors.map((d) => ({ value: d.id, label: d.name }))}
        value={doctorId}
        onChange={setDoctorId}
        status={fieldStatus(save.error, 'doctorId') ?? (save.error && !doctorId ? { type: 'error', message: 'Choose a doctor.' } : undefined)}
      />
      {role === 'Cover' && (
        <HStack gap={3}>
          <DateInput label="First day" value={from} onChange={setFrom} weekStartsOn="mon" />
          <DateInput label="Last day" value={to} onChange={setTo} weekStartsOn="mon" status={fieldStatus(save.error, 'to')} />
        </HStack>
      )}
    </EditDrawer>
  );
}
