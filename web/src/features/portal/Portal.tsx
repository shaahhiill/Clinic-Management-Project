import { Banner } from '@astryxdesign/core/Banner';
import { Button } from '@astryxdesign/core/Button';
import { EmptyState } from '@astryxdesign/core/EmptyState';
import { HStack, VStack } from '@astryxdesign/core/Layout';
import { Link } from '@astryxdesign/core/Link';
import { MetadataList, MetadataListItem } from '@astryxdesign/core/MetadataList';
import { Heading, Text } from '@astryxdesign/core/Text';
import { useQuery } from '@tanstack/react-query';
import type { ReactNode } from 'react';
import { api, call, type Schemas } from '../../api/client';
import { showDate, showTime, today } from '../../app/dates';
import { Page, Part } from '../../app/Page';
import { Loaded } from '../../app/states';
import { typeWords } from '../appointments/queries';
import { showMoney } from '../billing/queries';
import { ResultValue, showRange } from '../labs/queries';

const useMyAppointments = () => useQuery({ queryKey: ['my', 'appointments'], queryFn: () => call(api.GET('/api/portal/appointments')) });
const useMyResults = () => useQuery({ queryKey: ['my', 'results'], queryFn: () => call(api.GET('/api/portal/results')) });

type Appointment = Schemas['MyAppointment'];
const isAhead = (a: Appointment) => a.date >= today() && a.status === 'Scheduled';

const Entry = ({ title, level = 3, children }: { title: string; level?: 2 | 3; children: ReactNode }) => (
  <VStack gap={1} as="article" aria-label={title} style={{ borderBlockEnd: '1px solid var(--color-border)', paddingBlockEnd: 'var(--spacing-3)' }}>
    <Heading level={level}>{title}</Heading>
    {children}
  </VStack>
);

const SampleData = () => <Banner status="info" title="Sample data, not for clinical use" description="The names and figures here are invented." />;

const Visit = ({ a }: { a: Appointment }) => (
  <Entry title={`${showDate(a.date)} at ${showTime(a.start)}`}>
    <Text>
      {typeWords[a.type]} with {a.clinician}
    </Text>
    <Text>
      {a.site}, {a.address}
    </Text>
    {isAhead(a) && <Text>To change or cancel, call {a.phone}.</Text>}
  </Entry>
);

export function PortalHome() {
  const appointments = useMyAppointments();
  const results = useMyResults();
  return (
    <VStack gap={8} maxWidth={640}>
      <Text>Everything here is for you to read. To change something, contact reception. In an emergency, call 999. For urgent medical advice, call 111.</Text>
      <Part title="Your next appointment">
        <Loaded query={appointments} rows={2}>
          {(all) => {
            const next = all.find(isAhead);
            return next ? <Visit a={next} /> : <Text>Nothing is booked. To make an appointment, contact reception.</Text>;
          }}
        </Loaded>
      </Part>
      <Part title="Your latest test results">
        <Loaded query={results} rows={2}>
          {(all) =>
            all[0] ? (
              <VStack gap={1}>
                <Text>
                  {all[0].results.map((r) => r.test).join(', ')}, from {showDate(all[0].releasedOn)}
                </Text>
                <Link href="/my/results">See your results</Link>
              </VStack>
            ) : (
              <Text>None yet. Results appear here once a doctor has checked them.</Text>
            )
          }
        </Loaded>
      </Part>
    </VStack>
  );
}

const pastWords: Partial<Record<Appointment['status'], string>> = { Cancelled: 'Cancelled', DidNotAttend: 'Missed', Scheduled: 'Not recorded as attended' };

export function MyAppointments() {
  return (
    <Page title="Your appointments">
      <Loaded query={useMyAppointments()}>
        {(all) => {
          const ahead = all.filter(isAhead);
          const past = all.filter((a) => !isAhead(a)).reverse();
          return (
            <VStack gap={8} maxWidth={640}>
              <Part title="Coming up">
                {ahead.length === 0 && <Text>Nothing is booked. To make an appointment, contact reception.</Text>}
                {ahead.map((a) => (
                  <Visit key={a.id} a={a} />
                ))}
              </Part>
              {past.length > 0 && (
                <Part title="Earlier">
                  {past.map((a) => (
                    <Text key={a.id}>
                      {showDate(a.date)} at {showTime(a.start)}, {typeWords[a.type].toLowerCase()} with {a.clinician}, {a.site}
                      {pastWords[a.status] && `. ${pastWords[a.status]}`}.
                    </Text>
                  ))}
                </Part>
              )}
            </VStack>
          );
        }}
      </Loaded>
    </Page>
  );
}

function Prescription({ p }: { p: Schemas['MyPrescription'] }) {
  return (
    <>
      {p.medicines.map((m) => (
        <Entry key={m.medicine} title={m.medicine}>
          <Text>
            {[m.dose, m.frequency, m.route.toLowerCase(), m.durationDays ? `for ${m.durationDays} days` : 'until told to stop'].join(', ')}
          </Text>
          {m.instructions && <Text>{m.instructions}</Text>}
          <Text type="supporting">
            Prescribed by {p.prescriber}, {showDate(p.issuedOn)}.
            {p.repeatsLeft > 0 && ` ${p.repeatsLeft === 1 ? '1 repeat is' : `${p.repeatsLeft} repeats are`} left, until ${showDate(p.reviewDate!)}.`}
          </Text>
        </Entry>
      ))}
    </>
  );
}

export function MyMedicines() {
  const list = useQuery({ queryKey: ['my', 'prescriptions'], queryFn: () => call(api.GET('/api/portal/prescriptions')) });
  return (
    <Page title="Your medicines">
      <Loaded query={list}>
        {(all) => {
          const current = all.filter((p) => p.isCurrent);
          const past = all.filter((p) => !p.isCurrent);
          return (
            <VStack gap={8} maxWidth={640}>
              {all.some((p) => p.isSample) && <SampleData />}
              <Part title="Current">
                <Text>Only medicines prescribed at this clinic. Tell us about any others you take, and speak to a doctor or pharmacist before you stop or change one.</Text>
                {current.length === 0 && <Text>None.</Text>}
                {current.map((p) => (
                  <Prescription key={p.id} p={p} />
                ))}
              </Part>
              {past.length > 0 && (
                <Part title="Earlier">
                  {past.map((p) => (
                    <Prescription key={p.id} p={p} />
                  ))}
                </Part>
              )}
            </VStack>
          );
        }}
      </Loaded>
    </Page>
  );
}

export function MyResults() {
  return (
    <Page title="Your test results">
      <Loaded query={useMyResults()}>
        {(all) =>
          all.length === 0 ? (
            <EmptyState title="No results yet" description="Results appear here once a doctor has checked them." headingLevel={2} />
          ) : (
            <VStack gap={8} maxWidth={640}>
              <Text>A result outside the usual range is not always a problem, and one inside it does not rule everything out. If you are worried, contact us.</Text>
              {all.some((o) => o.isSample) && <SampleData />}
              {all.map((o) => (
                <Part key={o.id} title={`Tests from ${showDate(o.orderedOn)}`}>
                  {o.message && (
                    <VStack gap={1}>
                      <Text weight="semibold">Message from {o.releasedBy}</Text>
                      <Text style={{ whiteSpace: 'pre-wrap' }}>{o.message}</Text>
                    </VStack>
                  )}
                  {o.results.map((r) => (
                    <Entry key={r.test} title={r.test}>
                      <ResultValue result={r} />
                      {r.value != null && (r.low != null || r.high != null) && (
                        <Text type="supporting">
                          Usual range: {showRange(r)} {r.unit}
                        </Text>
                      )}
                    </Entry>
                  ))}
                  <Text type="supporting">
                    Checked by {o.releasedBy}, {showDate(o.releasedOn)}
                  </Text>
                </Part>
              ))}
            </VStack>
          )
        }
      </Loaded>
    </Page>
  );
}

function amountWords(i: Schemas['MyInvoice']) {
  if (i.balance > 0) return `${showMoney(i.balance)} to pay by ${showDate(i.dueDate)}${i.isOverdue ? '. This is overdue' : ''}`;
  if (i.balance < 0) return `We owe you ${showMoney(-i.balance)}`;
  return i.status === 'Credited' ? 'Cancelled, nothing to pay' : 'Paid';
}

export function MyInvoices() {
  const list = useQuery({ queryKey: ['my', 'invoices'], queryFn: () => call(api.GET('/api/portal/invoices')) });
  return (
    <Page title="Your invoices">
      <Loaded query={list}>
        {(all) =>
          all.length === 0 ? (
            <EmptyState title="No invoices" headingLevel={2} />
          ) : (
            <VStack gap={4} maxWidth={640}>
              {all.map((i) => (
                <Entry level={2} key={i.id} title={`${showDate(i.issuedOn)}, ${showMoney(i.total)}`}>
                  <Text weight={i.balance > 0 ? 'semibold' : 'normal'}>{amountWords(i)}.</Text>
                  <Text>{i.services.join(', ')}</Text>
                  <HStack gap={3} vAlign="center" wrap="wrap">
                    <Text type="supporting">
                      {i.reference}, {i.site}, {i.phone}
                    </Text>
                    <Button size="sm" label={`Download ${i.reference}`} href={`/api/portal/invoices/${i.id}/print`}>
                      Download
                    </Button>
                  </HStack>
                </Entry>
              ))}
            </VStack>
          )
        }
      </Loaded>
    </Page>
  );
}

export function MyDetails() {
  const details = useQuery({ queryKey: ['my', 'details'], queryFn: () => call(api.GET('/api/portal/details')) });
  return (
    <Page title="Your details">
      <Loaded query={details}>
        {(d) => (
          <VStack gap={8} maxWidth={640}>
            <Text>If anything is wrong or has changed, contact reception.</Text>
            <MetadataList columns="single">
              <MetadataListItem label="Name">{d.name}</MetadataListItem>
              <MetadataListItem label="Date of birth">{showDate(d.dateOfBirth)}</MetadataListItem>
              <MetadataListItem label="Clinic ID">{d.clinicId}</MetadataListItem>
              <MetadataListItem label="NHS number">{d.nhsNumber?.replace(/(\d{3})(\d{3})(\d{4})/, '$1 $2 $3') ?? 'Not recorded'}</MetadataListItem>
              <MetadataListItem label="Phone">{d.phone ?? 'Not recorded'}</MetadataListItem>
              <MetadataListItem label="Email">{d.email ?? 'Not recorded'}</MetadataListItem>
              <MetadataListItem label="Address">{d.address ?? 'Not recorded'}</MetadataListItem>
            </MetadataList>
            <Part title="Allergies">
              {d.allergyStatus === 'NoneKnown' && <Text>You have told us that you have none.</Text>}
              {d.allergyStatus === 'NotRecorded' && <Text>We have not recorded whether you have any. Please tell us at your next visit.</Text>}
              {d.allergies.map((a) => (
                <Text key={a.substance}>
                  {a.substance}: {a.reaction.toLowerCase()} ({a.severity.toLowerCase()})
                </Text>
              ))}
            </Part>
          </VStack>
        )}
      </Loaded>
    </Page>
  );
}
