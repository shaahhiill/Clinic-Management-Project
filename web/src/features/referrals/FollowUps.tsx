import { Button } from '@astryxdesign/core/Button';
import { DateInput } from '@astryxdesign/core/DateInput';
import { EmptyState } from '@astryxdesign/core/EmptyState';
import { HStack, VStack } from '@astryxdesign/core/Layout';
import { Link } from '@astryxdesign/core/Link';
import { Selector } from '@astryxdesign/core/Selector';
import { pixel, proportional, Table } from '@astryxdesign/core/Table';
import { Text } from '@astryxdesign/core/Text';
import { TextArea } from '@astryxdesign/core/TextArea';
import { TextInput } from '@astryxdesign/core/TextInput';
import { useQuery } from '@tanstack/react-query';
import { useState } from 'react';
import { api, call } from '../../api/client';
import { addDays, showDate, today, type ISODate } from '../../app/dates';
import { EditDrawer, useSave } from '../../app/EditDrawer';
import { Part } from '../../app/Page';
import { useCan, useSession } from '../../app/session';
import { useSite } from '../../app/site';
import { fieldStatus, Loaded } from '../../app/states';
import { useStaff } from '../organisation/queries';
import { forPatient } from '../patients/queries';
import { Overdue, type FollowUp } from './queries';

const refresh = ['patient', 'follow-ups'];
type Doing = { item: FollowUp; what: 'done' | 'change' | 'cancel' };

/** What the patient still has coming, and what was done. */
export function PatientFollowUps({ patientId, isCompact }: { patientId: string; isCompact?: boolean }) {
  const canWrite = useCan()('ReferralsWrite');
  const [isAdding, setIsAdding] = useState(false);
  const list = useQuery({
    queryKey: ['patient', patientId, 'follow-ups'],
    queryFn: () => call(api.GET('/api/patients/{patientId}/follow-ups', forPatient(patientId))),
  });
  return (
    <Part title="Follow-ups" actions={canWrite && <Button label="Plan follow-up" onClick={() => setIsAdding(true)} />}>
      <Loaded query={list} rows={2}>
        {(all) => {
          const open = all.filter((f) => f.status === 'Open');
          const closed = all.filter((f) => f.status !== 'Open').reverse();
          if (isCompact)
            return open.length === 0 ? (
              <Text color="secondary">None planned.</Text>
            ) : (
              <VStack gap={2}>
                {open.map((f) => (
                  <VStack key={f.id}>
                    <Text>{f.reason}</Text>
                    <Text type="supporting">
                      {showDate(f.dueOn)}, {f.responsible}
                    </Text>
                  </VStack>
                ))}
              </VStack>
            );
          return (
            <VStack gap={4}>
              <FollowUpTable label="Follow-ups to do" items={open} empty="None planned" hidesPatient />
              {closed.map((f) => (
                <VStack key={f.id}>
                  <Text>
                    {f.status === 'Done' ? 'Done' : 'Cancelled'}
                    {f.reason && `: ${f.reason}`}
                  </Text>
                  <Text type="supporting">
                    {f.outcome && `${f.outcome} `}Was due {showDate(f.dueOn)}.
                  </Text>
                </VStack>
              ))}
            </VStack>
          );
        }}
      </Loaded>
      {isAdding && <Plan patientId={patientId} onClose={() => setIsAdding(false)} />}
    </Part>
  );
}

export function FollowUpTable({ label, items, empty, hidesPatient }: { label: string; items: FollowUp[]; empty: string; hidesPatient?: boolean }) {
  const can = useCan();
  const isClinical = can('ReferralsRead');
  const [doing, setDoing] = useState<Doing>();
  const close = () => setDoing(undefined);
  return (
    <>
      <Table
        data={items}
        idKey="id"
        density="compact"
        verticalAlign="top"
        aria-label={label}
        emptyState={<EmptyState title={empty} isCompact headingLevel={2} />}
        columns={[
          {
            key: 'dueOn',
            header: 'Due',
            width: pixel(112),
            renderCell: (f) => (
              <VStack gap={1} hAlign="start">
                <Text hasTabularNumbers>{showDate(f.dueOn)}</Text>
                {f.isOverdue && <Overdue />}
              </VStack>
            ),
          },
          ...(hidesPatient
            ? []
            : [
                {
                  key: 'patient',
                  header: 'Patient',
                  width: proportional(1, { minWidth: 105 }),
                  renderCell: (f: FollowUp) => (
                    <VStack>
                      {/* Reception comes here to book the visit. */}
                      <Link href={`/patients/${f.patientId}/${isClinical ? 'follow-up' : 'appointments'}`}>{f.patient}</Link>
                      <Text type="supporting">{f.clinicId}</Text>
                    </VStack>
                  ),
                },
              ]),
          isClinical
            ? {
                key: 'reason',
                header: 'What needs to happen',
                width: proportional(1.2, { minWidth: 126 }),
                renderCell: (f) => (
                  <VStack>
                    <Text>{f.reason}</Text>
                    <Text type="supporting">{f.responsible}</Text>
                  </VStack>
                ),
              }
            : { key: 'responsible', header: 'Who', width: proportional(1, { minWidth: 90 }) },
          ...(can('ReferralsWrite')
            ? [
                {
                  key: 'actions',
                  header: 'Actions',
                  width: pixel(176),
                  renderCell: (item: FollowUp) => (
                    <HStack gap={1}>
                      <Button size="sm" label={`Mark as done: ${item.reason}`} onClick={() => setDoing({ item, what: 'done' })}>
                        Done
                      </Button>
                      <Button size="sm" variant="ghost" label={`Change: ${item.reason}`} onClick={() => setDoing({ item, what: 'change' })}>
                        Change
                      </Button>
                    </HStack>
                  ),
                },
              ]
            : []),
        ]}
      />
      {doing?.what === 'change' && <Change item={doing.item} onClose={close} onCancel={() => setDoing({ item: doing.item, what: 'cancel' })} />}
      {(doing?.what === 'done' || doing?.what === 'cancel') && <Close item={doing.item} what={doing.what} onClose={close} />}
    </>
  );
}

const ME = 'me';

function useClinicians(siteId?: string) {
  return (useStaff().data ?? [])
    .filter((s) => (s.role === 'Doctor' || s.role === 'Nurse') && s.isActive && s.siteIds.includes(siteId ?? ''))
    .map((s) => ({ value: s.id, label: s.name }));
}

function Plan({ patientId, onClose }: { patientId: string; onClose: () => void }) {
  const site = useSite();
  const { displayName } = useSession();
  const people = useClinicians(site?.id).filter((p) => p.label !== displayName);
  // Made once, so that pressing the button twice adds one.
  const [id] = useState(() => crypto.randomUUID());
  const [reason, setReason] = useState('');
  const [dueOn, setDueOn] = useState<ISODate | undefined>(() => addDays(today(), 14));
  const [who, setWho] = useState(ME);
  const save = useSave(
    () =>
      call(
        api.POST('/api/patients/{patientId}/follow-ups', {
          ...forPatient(patientId),
          body: { id, siteId: site!.id, dueOn: dueOn!, responsibleId: who === ME ? null : who, reason },
        }),
      ),
    { refresh, message: 'Follow-up planned', onDone: onClose },
  );
  if (!site) return null;
  return (
    <EditDrawer title="Plan follow-up" save={save} submitLabel="Save follow-up" onClose={onClose}>
      <Text>For {site.name}. It appears on the home page of the person responsible shortly before it is due, and lets them open this record.</Text>
      <TextInput label="What needs to happen" value={reason} onChange={setReason} status={fieldStatus(save.error, 'reason')} />
      <DateInput label="Due" weekStartsOn="mon" min={today()} value={dueOn} onChange={setDueOn} status={fieldStatus(save.error, 'dueOn') ?? (save.error && !dueOn ? { type: 'error', message: 'Choose a date.' } : undefined)} />
      <Selector label="Who is responsible" options={[{ value: ME, label: 'Me' }, ...people]} value={who} onChange={setWho} status={fieldStatus(save.error, 'responsibleId')} />
    </EditDrawer>
  );
}

function Change({ item, onClose, onCancel }: { item: FollowUp; onClose: () => void; onCancel: () => void }) {
  const site = useSession().sites.find((s) => s.name === item.site);
  const people = useClinicians(site?.id);
  const [dueOn, setDueOn] = useState<ISODate | undefined>(item.dueOn as ISODate);
  const [who, setWho] = useState(item.responsibleId);
  const save = useSave(
    () =>
      call(
        api.PUT('/api/patients/{patientId}/follow-ups/{id}', {
          params: { path: { patientId: item.patientId, id: item.id } },
          body: { dueOn: dueOn!, responsibleId: who, version: item.version },
        }),
      ),
    { refresh, message: 'Follow-up changed', onDone: onClose },
  );
  return (
    <EditDrawer title="Change follow-up" save={save} onClose={onClose}>
      <Text>{item.reason}</Text>
      <DateInput label="Due" weekStartsOn="mon" value={dueOn} onChange={setDueOn} status={fieldStatus(save.error, 'dueOn')} />
      <Selector label="Who is responsible" options={people.length ? people : [{ value: item.responsibleId, label: item.responsible }]} value={who} onChange={setWho} status={fieldStatus(save.error, 'responsibleId')} />
      <Button label="Cancel this follow-up" variant="ghost" onClick={onCancel} style={{ alignSelf: 'start' }} />
    </EditDrawer>
  );
}

function Close({ item, what, onClose }: { item: FollowUp; what: 'done' | 'cancel'; onClose: () => void }) {
  const [outcome, setOutcome] = useState('');
  const isDone = what === 'done';
  const save = useSave(
    () => {
      const options = { params: { path: { patientId: item.patientId, id: item.id } }, body: { outcome, version: item.version } };
      return call(isDone ? api.POST('/api/patients/{patientId}/follow-ups/{id}/done', options) : api.POST('/api/patients/{patientId}/follow-ups/{id}/cancel', options));
    },
    { refresh, message: isDone ? 'Follow-up done' : 'Follow-up cancelled', onDone: onClose },
  );
  return (
    <EditDrawer title={isDone ? 'Follow-up done' : 'Cancel follow-up'} save={save} submitLabel={isDone ? 'Mark as done' : 'Cancel follow-up'} onClose={onClose}>
      <Text>
        {item.patient}: {item.reason}
      </Text>
      <TextArea label={isDone ? 'What was done' : 'Why it is not needed'} value={outcome} onChange={setOutcome} status={fieldStatus(save.error, 'outcome')} />
    </EditDrawer>
  );
}
