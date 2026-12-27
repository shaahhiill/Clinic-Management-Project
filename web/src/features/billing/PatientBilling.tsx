import { Button } from '@astryxdesign/core/Button';
import { Text } from '@astryxdesign/core/Text';
import { useQuery } from '@tanstack/react-query';
import { api, call } from '../../api/client';
import { Part } from '../../app/Page';
import { useCan } from '../../app/session';
import { Loaded } from '../../app/states';
import { forPatient, usePatientId } from '../patients/queries';
import { InvoiceTable } from './InvoiceTable';
import { showMoney } from './queries';

export function PatientBilling() {
  const patientId = usePatientId();
  const canWrite = useCan()('InvoicesWrite');
  const invoices = useQuery({
    queryKey: ['patient', patientId, 'invoices'],
    queryFn: () => call(api.GET('/api/patients/{patientId}/invoices', forPatient(patientId))),
  });
  return (
    <Loaded query={invoices}>
      {({ items, owed }) => (
        <Part title="Invoices" actions={canWrite && <Button label="Create invoice" variant="primary" href={`/patients/${patientId}/billing/new`} />}>
          <Text>This patient owes {showMoney(owed)}. Only invoices from sites you work at are shown.</Text>
          <InvoiceTable label="Invoices" items={items} empty="No invoices yet" hidesPatient />
        </Part>
      )}
    </Loaded>
  );
}
