import { Button } from '@astryxdesign/core/Button';
import { EmptyState } from '@astryxdesign/core/EmptyState';
import { HStack } from '@astryxdesign/core/Layout';
import { Link } from '@astryxdesign/core/Link';
import { Switch } from '@astryxdesign/core/Switch';
import { pixel, proportional, Table } from '@astryxdesign/core/Table';
import { Text } from '@astryxdesign/core/Text';
import { useState } from 'react';
import { api, call } from '../../api/client';
import { showTime, today } from '../../app/dates';
import { useSave } from '../../app/EditDrawer';
import { Page, Part } from '../../app/Page';
import { useCan, useSession } from '../../app/session';
import { useSite } from '../../app/site';
import { Loaded } from '../../app/states';
import { StartConsultation } from '../consultations/StartConsultation';
import { AppointmentDrawer } from './AppointmentDrawer';
import { useAppointments, type Appointment } from './queries';

export function Queue() {
  const site = useSite();
  return site ? (
    <SiteQueue key={site.id} siteId={site.id} name={site.name} />
  ) : (
    <Page title="Waiting queue">
      <EmptyState title="No site to show" description="You have not been assigned to an open site." headingLevel={2} />
    </Page>
  );
}

function SiteQueue({ siteId, name }: { siteId: string; name: string }) {
  const isDoctor = useSession().role === 'Doctor';
  const [isMine, setIsMine] = useState(isDoctor);
  return (
    <Page title={`Waiting queue, ${name}`}>
      {isDoctor && <Switch label="Only my patients" value={isMine} onChange={setIsMine} />}
      <Today siteId={siteId} isMine={isMine} />
    </Page>
  );
}

type Stage = 'waiting' | 'seeing' | 'expected';

/** Today's patients at a site by how far they have got, with what can be done next. With a `limit`, only the next few expected, for the home page. */
export function Today({ siteId, isMine, shows = ['waiting', 'seeing', 'expected'], limit }: { siteId: string; isMine?: boolean; shows?: Stage[]; limit?: number }) {
  const { displayName } = useSession();
  const can = useCan();
  const [openId, setOpenId] = useState<string>();
  const day = today();
  const visits = useAppointments(siteId, day, day);
  return (
    <>
      <Loaded query={visits}>
        {(all) => {
          const items = all.filter((a) => !isMine || a.clinician === displayName);
          const waiting = items.filter((a) => a.status === 'Arrived').sort((a, b) => a.arrivedAt!.localeCompare(b.arrivedAt!));
          const seeing = items.filter((a) => a.status === 'InConsultation');
          const expected = items.filter((a) => a.status === 'Scheduled');
          const minutes = (a: Appointment) => Math.max(0, Math.floor((visits.dataUpdatedAt - Date.parse(a.arrivedAt!)) / 60_000));
          const open = {
            key: 'open',
            header: 'Actions',
            width: pixel(165),
            renderCell: (a: Appointment) => (
              <HStack gap={1} vAlign="center" wrap="wrap">
                <StartConsultation visit={a} size="sm" />
                {a.status === 'Scheduled' && can('AppointmentsWrite') && a.canOpen && <CheckIn visit={a} />}
                <Button size="sm" variant="ghost" label={`Open ${a.patient}`} onClick={() => setOpenId(a.id)}>
                  Open
                </Button>
              </HStack>
            ),
          };
          const who = [
            { key: 'patient', header: 'Patient', width: proportional(1, { minWidth: 96 }) },
            { key: 'clinician', header: 'Clinician', width: proportional(1, { minWidth: 96 }) },
            { key: 'start', header: 'Booked', width: pixel(76), renderCell: (a: Appointment) => showTime(a.start) },
          ];
          return (
            <>
              {shows.includes('waiting') && (
                <Part title={`Waiting (${waiting.length})`}>
                  <Table
                    data={waiting}
                    idKey="id"
                    density="compact"
                    aria-label="Waiting"
                    emptyState={<EmptyState title="Nobody is waiting" isCompact />}
                    columns={[
                      ...who,
                      { key: 'arrivedAt', header: 'Waiting', width: pixel(84), renderCell: (a) => `${minutes(a)} min` },
                      open,
                    ]}
                  />
                </Part>
              )}
              {shows.includes('seeing') && seeing.length > 0 && (
                <Part title={`With a clinician (${seeing.length})`}>
                  <Table data={seeing} idKey="id" density="compact" aria-label="With a clinician" columns={[...who, open]} />
                </Part>
              )}
              {shows.includes('expected') && (
                <Part title={`Expected today (${expected.length})`} actions={limit && <Link href="/queue">Waiting queue</Link>}>
                  <Table
                    data={expected.slice(0, limit)}
                    idKey="id"
                    density="compact"
                    aria-label="Expected today"
                    emptyState={<EmptyState title="Nobody else is expected today" isCompact />}
                    columns={[
                      ...who,
                      open,
                    ]}
                  />
                  {limit && expected.length > limit && <Text>And {expected.length - limit} more.</Text>}
                </Part>
              )}
            </>
          );
        }}
      </Loaded>
      {openId && <AppointmentDrawer id={openId} onClose={() => setOpenId(undefined)} />}
    </>
  );
}

function CheckIn({ visit }: { visit: Appointment }) {
  const arrive = useSave(() => call(api.POST('/api/appointments/{id}/arrive', { params: { path: { id: visit.id } } })), {
    refresh: ['appointments', 'appointment', 'patient'],
    message: `${visit.patient} checked in`,
  });
  return (
    <Button size="sm" label={`Check in ${visit.patient}`} isLoading={arrive.isPending} onClick={() => arrive.mutate()}>
      {arrive.error ? 'Try again' : 'Check in'}
    </Button>
  );
}
