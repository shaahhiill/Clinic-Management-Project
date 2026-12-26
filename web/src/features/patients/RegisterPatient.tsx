import { Banner } from '@astryxdesign/core/Banner';
import { Button } from '@astryxdesign/core/Button';
import { FormLayout } from '@astryxdesign/core/FormLayout';
import { HStack, VStack } from '@astryxdesign/core/Layout';
import { Link } from '@astryxdesign/core/Link';
import { Selector } from '@astryxdesign/core/Selector';
import { Table } from '@astryxdesign/core/Table';
import { useState } from 'react';
import { useNavigate } from 'react-router';
import { api, call, type Schemas } from '../../api/client';
import { showDate } from '../../app/dates';
import { useSave } from '../../app/EditDrawer';
import { Page } from '../../app/Page';
import { fieldStatus, SaveError } from '../../app/states';
import { useStaff } from '../organisation/queries';
import { blankPatient, PatientFields } from './PatientFields';

export function RegisterPatient() {
  const [patient, setPatient] = useState(blankPatient);
  const [assignedDoctorId, setDoctor] = useState<string | null>(null);
  const [duplicates, setDuplicates] = useState<Schemas['PatientMatch'][]>([]);
  const navigate = useNavigate();
  const doctors = (useStaff().data ?? []).filter((s) => s.role === 'Doctor' && s.isActive);

  // Any change after the warning means the check must run again.
  const change = (next: typeof patient) => {
    setPatient(next);
    setDuplicates([]);
  };
  const save = useSave(
    () =>
      call(
        api.POST('/api/patients', {
          body: { patient: patient as Schemas['PatientRequest'], assignedDoctorId, isNotDuplicate: duplicates.length > 0 },
        }),
      ),
    {
      refresh: ['patients'],
      onDone: (result) => {
        if (!result.id) return setDuplicates(result.duplicates);
        void navigate(result.id && `/patients/${result.id}`, { replace: true });
      },
    },
  );

  return (
    <Page title="Register patient">
      <form
        noValidate
        onSubmit={(e) => {
          e.preventDefault();
          if (!save.isPending) save.mutate();
        }}
      >
        <VStack gap={5} maxWidth={560}>
          <FormLayout>
            <PatientFields value={patient} onChange={change} error={save.error} prefix="patient." />
            <Selector
              label="Assigned doctor"
              description="Only this doctor, their cover, and doctors the patient is booked with can open the record."
              options={doctors.map((d) => ({ value: d.id, label: d.specialty ? `${d.name}, ${d.specialty}` : d.name }))}
              value={assignedDoctorId}
              onChange={setDoctor}
              hasClear
              isOptional
              status={fieldStatus(save.error, 'assignedDoctorId')}
            />
          </FormLayout>
          {duplicates.length > 0 && (
            <VStack gap={3} role="alert">
              <Banner
                status="warning"
                title="This may already be a patient"
                description="Nothing has been saved. Compare the details before registering a second record."
              />
              <Table
                data={duplicates}
                idKey="id"
                density="compact"
                aria-label="Possible duplicates"
                columns={[
                  {
                    key: 'lastName',
                    header: 'Name',
                    renderCell: (p) => (p.canOpen ? <Link href={`/patients/${p.id}`}>{`${p.lastName}, ${p.firstName}`}</Link> : `${p.lastName}, ${p.firstName}`),
                  },
                  { key: 'dateOfBirth', header: 'Date of birth', renderCell: (p) => showDate(p.dateOfBirth) },
                  { key: 'clinicId', header: 'Clinic ID' },
                ]}
              />
            </VStack>
          )}
          <SaveError error={save.error} />
          <HStack gap={2}>
            <Button
              type="submit"
              variant="primary"
              label={duplicates.length > 0 ? 'Register as a different person' : 'Register patient'}
              isLoading={save.isPending}
            />
            <Button label="Cancel" href="/patients" />
          </HStack>
        </VStack>
      </form>
    </Page>
  );
}
