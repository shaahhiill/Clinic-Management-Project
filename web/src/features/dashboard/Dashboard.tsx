import { Banner } from '@astryxdesign/core/Banner';
import { Button } from '@astryxdesign/core/Button';
import { HStack, VStack } from '@astryxdesign/core/Layout';
import { Link } from '@astryxdesign/core/Link';
import { Text } from '@astryxdesign/core/Text';
import { useQuery, type UseQueryResult } from '@tanstack/react-query';
import { useState, type ReactNode } from 'react';
import { api, call } from '../../api/client';
import { showDate, showTime, showWhen, today } from '../../app/dates';
import { Page, Part } from '../../app/Page';
import { useSession } from '../../app/session';
import { useSite } from '../../app/site';
import { Loaded } from '../../app/states';
import { BookAppointment } from '../appointments/BookAppointment';
import { Today } from '../appointments/Queue';
import type { Slot } from '../appointments/SlotFields';
import { InvoiceTable } from '../billing/InvoiceTable';
import { showMoney } from '../billing/queries';
import { LabWorkList } from '../labs/LabWork';
import { PortalHome } from '../portal/Portal';
import { FollowUpTable } from '../referrals/FollowUps';
import { Alert } from '../stock/Stock';

/** How many of a longer list the home page shows. */
const FEW = 5;
const NEXT = 6;

export function Dashboard() {
  const { role, hasAuthenticator, isDemo } = useSession();
  const site = useSite();
  return (
    <Page title={site && role !== 'Admin' ? `Home, ${site.name}` : 'Home'}>
      {!hasAuthenticator && !isDemo && (
        <Banner
          status="info"
          title="Protect your account with an authenticator app"
          description="A code from your phone stops someone who knows your password from signing in."
          endContent={<Button label="Set up" href="/account" />}
        />
      )}
      <VStack gap={8} key={site?.id}>
        {role === 'Patient' && <PortalHome />}
        {role === 'Admin' && <AdminHome />}
        {role !== 'Patient' && role !== 'Admin' && !site && <Text>You have not been assigned to an open site. Ask an administrator.</Text>}
        {site && role === 'Doctor' && <DoctorHome siteId={site.id} />}
        {site && role === 'Nurse' && <NurseHome siteId={site.id} />}
        {site && role === 'Receptionist' && <ReceptionHome siteId={site.id} />}
        {site && role === 'Billing' && <BillingHome siteId={site.id} />}
      </VStack>
    </Page>
  );
}

const DoctorHome = ({ siteId }: { siteId: string }) => (
  <>
    <UnsignedNotes />
    <Today siteId={siteId} isMine limit={NEXT} />
    <Part title="Results to review" actions={<Link href="/labs?view=ToReview">All lab tests</Link>}>
      <LabWorkList siteId={siteId} view="ToReview" limit={FEW} />
    </Part>
    <MyFollowUps />
  </>
);

const NurseHome = ({ siteId }: { siteId: string }) => (
  <>
    <UnsignedNotes />
    <Today siteId={siteId} shows={['waiting', 'expected']} limit={NEXT} />
    <Part title="Samples to collect" actions={<Link href="/labs?view=ToCollect">All lab tests</Link>}>
      <LabWorkList siteId={siteId} view="ToCollect" limit={FEW} />
    </Part>
    <StockAlerts siteId={siteId} />
    <MyFollowUps />
  </>
);

const ReceptionHome = ({ siteId }: { siteId: string }) => (
  <>
    <Today siteId={siteId} shows={['waiting', 'expected']} limit={NEXT} />
    <FreeToday siteId={siteId} />
  </>
);

const BillingHome = ({ siteId }: { siteId: string }) => (
  <>
    <Overdue siteId={siteId} />
    <ToInvoice siteId={siteId} />
  </>
);

/** A list where each line is a link to the place where the work is done. */
function Lines<T>({ title, query, empty, more, children }: { title: string; query: UseQueryResult<T[]>; empty?: string; more?: ReactNode; children: (item: T) => { key: string; line: ReactNode; detail: ReactNode } }) {
  // Without words for an empty list, the whole part stays away until there is something to do.
  if (!empty && query.data?.length === 0) return null;
  return (
    <Part title={title} actions={more}>
      <Loaded query={query} rows={2}>
        {(items) =>
          items.length === 0 ? (
            <Text>{empty}</Text>
          ) : (
            <VStack as="ul" gap={3} style={{ listStyle: 'none', margin: 0, padding: 0 }}>
              {items.map((item) => {
                const { key, line, detail } = children(item);
                return (
                  <VStack as="li" key={key}>
                    {line}
                    <Text type="supporting">{detail}</Text>
                  </VStack>
                );
              })}
            </VStack>
          )
        }
      </Loaded>
    </Part>
  );
}

function AdminHome() {
  const attention = useQuery({ queryKey: ['attention'], queryFn: () => call(api.GET('/api/attention')) });
  return (
    <Lines title="Needs your attention" query={attention} empty="Nothing needs your attention now.">
      {(i) => ({ key: i.kind + i.title, line: <Link href={i.link}>{i.title}</Link>, detail: i.detail })}
    </Lines>
  );
}

function UnsignedNotes() {
  const notes = useQuery({ queryKey: ['consultation', 'unsigned'], queryFn: () => call(api.GET('/api/notes/unsigned')) });
  return (
    <Lines title="Your unsigned notes" query={notes}>
      {(n) => ({ key: n.consultationId, line: <Link href={`/consultations/${n.consultationId}`}>{n.patient}</Link>, detail: `${n.clinicId}. Visit on ${showWhen(n.startedAt)}` })}
    </Lines>
  );
}

function MyFollowUps() {
  const mine = useQuery({ queryKey: ['follow-ups', 'mine'], queryFn: () => call(api.GET('/api/follow-ups/mine')) });
  return (
    <Part title="Your follow-ups due" actions={<Link href="/follow-ups">All follow-ups</Link>}>
      <Loaded query={mine} rows={2}>
        {(items) => <FollowUpTable label="Your follow-ups due" items={items} empty="Nothing is due soon" />}
      </Loaded>
    </Part>
  );
}

function StockAlerts({ siteId }: { siteId: string }) {
  const stock = useQuery({
    queryKey: ['stock', siteId],
    queryFn: () => call(api.GET('/api/stock', { params: { query: { siteId } } })),
    select: (all) => all.map((i) => ({ ...i, expired: i.batches.some((b) => b.isExpired), soon: i.batches.some((b) => b.isExpiringSoon) })).filter((i) => i.isLow || i.expired || i.soon),
  });
  return (
    <Lines title="Stock to deal with" query={stock} empty="Nothing is low or expiring." more={<Link href="/stock">Stock</Link>}>
      {(i) => ({
        key: i.id,
        line: (
          <HStack gap={2} vAlign="center" wrap="wrap">
            <Text>{i.medicine}</Text>
            {i.isLow && <Alert label={i.usable === 0 ? 'None left' : 'Low'} />}
            {i.expired && <Alert label="Expired" />}
            {i.soon && <Alert label="Expires soon" />}
          </HStack>
        ),
        detail: `${i.usable.toLocaleString('en-GB')} ${i.unit} can be used`,
      })}
    </Lines>
  );
}

const MINUTES = 15;

function FreeToday({ siteId }: { siteId: string }) {
  const [booking, setBooking] = useState<Partial<Slot>>();
  const date = today();
  const free = useQuery({
    queryKey: ['appointments', 'free', siteId, date, MINUTES],
    queryFn: () => call(api.GET('/api/appointments/free', { params: { query: { siteId, date, minutes: MINUTES } } })),
    select: (all) => all.filter((c) => c.times.length > 0),
  });
  return (
    <>
      <Lines title="Next free times today" query={free} empty="Nobody has a free time left today." more={<Link href="/appointments">Calendar</Link>}>
        {(c) => ({
          key: c.clinicianId,
          line: <Text weight="medium">{c.clinician}</Text>,
          detail: (
            <HStack gap={2} wrap="wrap" style={{ paddingBlockStart: 'var(--spacing-1)' }}>
              {c.times.slice(0, 4).map((start) => (
                <Button key={start} size="sm" label={`Book ${c.clinician} at ${showTime(start)}`} onClick={() => setBooking({ clinicianId: c.clinicianId, date, start, minutes: MINUTES })}>
                  {showTime(start)}
                </Button>
              ))}
            </HStack>
          ),
        })}
      </Lines>
      {booking && <BookAppointment siteId={siteId} slot={booking} onClose={() => setBooking(undefined)} />}
    </>
  );
}

function Overdue({ siteId }: { siteId: string }) {
  const owed = useQuery({
    queryKey: ['invoices', siteId, 'Owed', undefined, 1],
    queryFn: () => call(api.GET('/api/invoices', { params: { query: { siteId, view: 'Owed', page: 1 } } })),
  });
  return (
    <Part title="Overdue invoices" actions={<Link href="/invoices?view=Owed">Everything owed</Link>}>
      <Loaded query={owed} rows={3}>
        {/* The server lists the oldest debt first, so the overdue ones are always on the first page. */}
        {({ items, overdue }) => (
          <>
            {overdue > 0 && <Text>{showMoney(overdue)} is overdue at this site. The oldest first:</Text>}
            <InvoiceTable label="Overdue invoices" items={items.filter((i) => i.isOverdue).slice(0, FEW)} empty="Nothing is overdue" />
          </>
        )}
      </Loaded>
    </Part>
  );
}

function ToInvoice({ siteId }: { siteId: string }) {
  const visits = useQuery({
    queryKey: ['invoices', 'visits', siteId, 1],
    queryFn: () => call(api.GET('/api/invoices/visits', { params: { query: { siteId, page: 1 } } })),
  });
  const total = visits.data?.total ?? 0;
  const few = { ...visits, data: visits.data?.items.slice(0, FEW) } as UseQueryResult<NonNullable<typeof visits.data>['items']>;
  return (
    <Lines title={total > 0 ? `Finished visits to invoice (${total})` : 'Finished visits to invoice'} query={few} empty="Every finished visit has been dealt with." more={<Link href="/invoices?view=visits">All of them</Link>}>
      {(v) => ({ key: v.appointmentId, line: <Link href={`/patients/${v.patientId}/billing/new?visit=${v.appointmentId}`}>{v.patient}</Link>, detail: `${v.clinicId}. ${showDate(v.date)} with ${v.clinician}` })}
    </Lines>
  );
}
