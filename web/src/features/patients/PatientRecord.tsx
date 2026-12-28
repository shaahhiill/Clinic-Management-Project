import { VStack } from '@astryxdesign/core/Layout';
import { Tab, TabList } from '@astryxdesign/core/TabList';
import { Outlet, useLocation } from 'react-router';
import { PRODUCT } from '../../app/product';
import { ApiError } from '../../api/client';
import { useCan, type Permission } from '../../app/session';
import { Loading, LoadError, NotFound } from '../../app/states';
import { PatientBanner } from './PatientBanner';
import { useBanner, usePatientId } from './queries';

const tabs: { path: string; label: string; needs: Permission[] }[] = [
  { path: '', label: 'Summary', needs: ['DemographicsRead'] },
  { path: 'timeline', label: 'Timeline', needs: ['NotesRead'] },
  { path: 'history', label: 'History', needs: ['ClinicalHistoryRead'] },
  { path: 'medicines', label: 'Medicines', needs: ['PrescriptionsRead'] },
  { path: 'labs', label: 'Labs', needs: ['LabsRead'] },
  { path: 'follow-up', label: 'Follow-up', needs: ['FollowUpDatesRead'] },
  { path: 'appointments', label: 'Appointments', needs: ['AppointmentsRead'] },
  { path: 'billing', label: 'Billing', needs: ['InvoicesRead'] },
  { path: 'messages', label: 'Messages', needs: ['MessagesRead'] },
  { path: 'documents', label: 'Documents', needs: ['ClinicalHistoryRead', 'AdminDocumentsRead'] },
];

export function PatientRecord() {
  const patientId = usePatientId();
  const banner = useBanner(patientId);
  const can = useCan();
  const part = useLocation().pathname.split('/')[3] ?? '';

  if (banner.error instanceof ApiError && banner.error.status === 404) return <NotFound />;
  return (
    <VStack>
      {/* Browsers keep page titles in their history, so the title never names the patient. */}
      <title>{`Patient record · ${PRODUCT}`}</title>
      {banner.data ? (
        <PatientBanner patient={banner.data} />
      ) : (
        <VStack padding={5}>
          {banner.isPending ? <Loading rows={2} /> : <LoadError error={banner.error!} retry={() => void banner.refetch()} />}
        </VStack>
      )}
      {banner.data && (
        <VStack gap={5} paddingInline={5} paddingBlockEnd={6} paddingBlockStart={2}>
          <TabList value={part} onChange={() => undefined} hasDivider edge="outsetStart" aria-label="Parts of the record">
            {tabs
              .filter((t) => t.needs.some(can))
              .map((t) => (
                <Tab key={t.path} value={t.path} label={t.label} href={`/patients/${patientId}${t.path && `/${t.path}`}`} />
              ))}
          </TabList>
          <Outlet />
        </VStack>
      )}
    </VStack>
  );
}
