import { CheckboxList, CheckboxListItem } from '@astryxdesign/core/CheckboxList';
import { Selector } from '@astryxdesign/core/Selector';
import { Switch } from '@astryxdesign/core/Switch';
import { Text } from '@astryxdesign/core/Text';
import { TextInput } from '@astryxdesign/core/TextInput';
import { useState } from 'react';
import { api, call } from '../../api/client';
import { EditDrawer, useSave } from '../../app/EditDrawer';
import { useCan, useSession } from '../../app/session';
import { useSite } from '../../app/site';
import { fieldStatus, Loaded } from '../../app/states';
import { useStaff } from '../organisation/queries';
import { forPatient } from '../patients/queries';
import { showRange, useLabTests } from './queries';

const ME = 'me';

export function OrderTests({ patientId, consultationId, onClose }: { patientId: string; consultationId?: string; onClose: () => void }) {
  const site = useSite();
  const { displayName } = useSession();
  const isDoctor = useCan()('LabsRelease');
  const tests = useLabTests();
  const doctors = (useStaff().data ?? []).filter((s) => s.role === 'Doctor' && s.isActive && s.siteIds.includes(site?.id ?? '') && !(isDoctor && s.name === displayName));
  // Made once, so that pressing the button twice orders once.
  const [id] = useState(() => crypto.randomUUID());
  const [testIds, setTestIds] = useState<string[]>([]);
  const [isUrgent, setIsUrgent] = useState(false);
  const [reviewer, setReviewer] = useState<string | undefined>(isDoctor ? ME : undefined);
  const [reason, setReason] = useState('');
  const save = useSave(
    () =>
      call(
        api.POST('/api/patients/{patientId}/labs', {
          ...forPatient(patientId),
          body: {
            id,
            siteId: site!.id,
            consultationId: consultationId ?? null,
            reviewerId: reviewer === ME ? null : (reviewer ?? null),
            priority: isUrgent ? 'Urgent' : 'Routine',
            reason,
            testIds,
          },
        }),
      ),
    { refresh: ['patient', 'labs'], message: 'Tests ordered', onDone: onClose },
  );
  if (!site) return null;
  return (
    <EditDrawer title="Order tests" save={save} submitLabel="Order tests" onClose={onClose}>
      <Text>For {site.name}. Nothing is sent to a laboratory. Send the sample in your usual way.</Text>
      <Loaded query={tests} rows={4}>
        {(list) =>
          list.length === 0 ? (
            <Text>No tests have been set up.</Text>
          ) : (
            <CheckboxList
              label="Tests"
              description={list.some((t) => t.isSample) ? 'Sample data, not for clinical use. These tests and ranges are invented.' : undefined}
              value={testIds}
              onChange={setTestIds}
              density="compact"
              status={fieldStatus(save.error, 'testIds')}
            >
              {list.map((t) => (
                <CheckboxListItem key={t.id} value={t.id} label={t.name} description={t.unit ? `Range in ${t.unit}: ${showRange(t)}` : 'Result in words'} />
              ))}
            </CheckboxList>
          )
        }
      </Loaded>
      <Switch label="Urgent" value={isUrgent} onChange={setIsUrgent} />
      <Selector
        label="Doctor who will review the results"
        options={[...(isDoctor ? [{ value: ME, label: 'Me' }] : []), ...doctors.map((d) => ({ value: d.id, label: d.name }))]}
        value={reviewer}
        onChange={setReviewer}
        status={fieldStatus(save.error, 'reviewerId')}
      />
      <TextInput label="Reason for the tests" isOptional value={reason} onChange={setReason} status={fieldStatus(save.error, 'reason')} />
    </EditDrawer>
  );
}
