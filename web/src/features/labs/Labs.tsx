import { Banner } from '@astryxdesign/core/Banner';
import { Button } from '@astryxdesign/core/Button';
import { HStack, VStack } from '@astryxdesign/core/Layout';
import { Link } from '@astryxdesign/core/Link';
import { pixel, proportional, Table } from '@astryxdesign/core/Table';
import { Heading, Text } from '@astryxdesign/core/Text';
import { useQuery } from '@tanstack/react-query';
import { useState } from 'react';
import { api, call } from '../../api/client';
import { showWhen } from '../../app/dates';
import { useSave } from '../../app/EditDrawer';
import { Part } from '../../app/Page';
import { useCan } from '../../app/session';
import { Loaded, SaveError } from '../../app/states';
import { forPatient, usePatientId } from '../patients/queries';
import { OrderTests } from './OrderTests';
import { ResultValue, showRange, showValue, statusWords, Urgent, type Item, type Order } from './queries';
import { CancelOrder, CorrectResult, EnterResults, Release, Review } from './steps';

export const Labs = () => (
  <VStack maxWidth={920}>
    <LabList patientId={usePatientId()} />
  </VStack>
);

/** In a consultation, `consultationId` links new orders to the visit and only the latest orders are listed. */
export function LabList({ patientId, consultationId }: { patientId: string; consultationId?: string }) {
  const canOrder = useCan()('LabsWrite');
  const [isOrdering, setIsOrdering] = useState(false);
  const orders = useQuery({
    queryKey: ['patient', patientId, 'labs'],
    queryFn: () => call(api.GET('/api/patients/{patientId}/labs', forPatient(patientId))),
  });
  return (
    <Part
      title="Lab tests"
      actions={canOrder && <Button label="Order tests" variant={consultationId ? 'secondary' : 'primary'} onClick={() => setIsOrdering(true)} />}
    >
      <Loaded query={orders} rows={3}>
        {(all) => (
          <VStack gap={consultationId ? 3 : 8}>
            {all.length === 0 && <Text color="secondary">None ordered here.</Text>}
            {!consultationId && all.some((o) => o.isSample) && (
              <Banner status="info" title="Sample data, not for clinical use" description="These tests and their ranges are invented." />
            )}
            {consultationId ? (
              <>
                {all.slice(0, 3).map((o) => (
                  <Brief key={o.id} order={o} />
                ))}
                {all.length > 0 && <Link href={`/patients/${patientId}/labs`}>All lab tests</Link>}
              </>
            ) : (
              all.map((o) => <Entry key={o.id} patientId={patientId} order={o} />)
            )}
          </VStack>
        )}
      </Loaded>
      {isOrdering && <OrderTests patientId={patientId} consultationId={consultationId} onClose={() => setIsOrdering(false)} />}
    </Part>
  );
}

const Brief = ({ order: o }: { order: Order }) => (
  <VStack gap={1}>
    {o.items.map((i) => (
      <HStack key={i.id} gap={2} wrap="wrap" vAlign="center">
        <Text>{i.test}</Text>
        {i.results[0] && <ResultValue result={i.results[0]} />}
      </HStack>
    ))}
    <Text type="supporting">
      {statusWords[o.status]}, ordered {showWhen(o.orderedAt)}
    </Text>
  </VStack>
);

type Doing = 'results' | 'review' | 'release' | 'cancel' | Item;

function Entry({ patientId, order: o }: { patientId: string; order: Order }) {
  const can = useCan();
  const canWrite = can('LabsWrite');
  const [doing, setDoing] = useState<Doing>();
  const close = () => setDoing(undefined);
  const collect = useSave(
    () => call(api.POST('/api/patients/{patientId}/labs/{id}/collect', { params: { path: { patientId, id: o.id } }, body: { version: o.version } })),
    { refresh: ['patient', 'labs'], message: 'Sample recorded as collected' },
  );
  const isOpen = o.status === 'Ordered' || o.status === 'Collected';
  const hasResults = o.items.some((i) => i.results.length > 0);
  const form = { patientId, order: o, onClose: close };

  return (
    <VStack gap={3} as="article" aria-label={`Tests ordered ${showWhen(o.orderedAt)}`}>
      <HStack gap={3} hAlign="between" vAlign="center" wrap="wrap">
        <HStack gap={3} vAlign="center" wrap="wrap">
          <Heading level={3}>{statusWords[o.status]}</Heading>
          {o.priority === 'Urgent' && <Urgent />}
        </HStack>
        <HStack gap={2} wrap="wrap">
          {canWrite && o.status === 'Ordered' && <Button size="sm" label="Sample collected" isLoading={collect.isPending} onClick={() => collect.mutate()} />}
          {canWrite && o.status === 'Collected' && <Button size="sm" label="Enter results" onClick={() => setDoing('results')} />}
          {can('LabsRelease') && o.status === 'Resulted' && <Button size="sm" variant="primary" label="Review" onClick={() => setDoing('review')} />}
          {can('LabsRelease') && o.status === 'Reviewed' && <Button size="sm" variant="primary" label="Release to patient" onClick={() => setDoing('release')} />}
          {canWrite && isOpen && !hasResults && <Button size="sm" variant="ghost" label="Cancel order" onClick={() => setDoing('cancel')} />}
        </HStack>
      </HStack>
      <SaveError error={collect.error} />
      <Text>
        Ordered {showWhen(o.orderedAt)} by {o.steps[0]!.by} at {o.site}.{(isOpen || o.status === 'Resulted') && ` ${o.reviewer} will review.`}
        {o.reason && ` Reason: ${o.reason}`}
      </Text>
      <Table
        data={o.items}
        idKey="id"
        density="compact"
        verticalAlign="top"
        className="first-line"
        aria-label="Tests and results"
        columns={[
          { key: 'test', header: 'Test', width: proportional(1, { minWidth: 100 }) },
          {
            key: 'result',
            header: 'Result',
            width: proportional(1.2, { minWidth: 124 }),
            renderCell: ({ results: [now, ...earlier] }) =>
              now ? (
                <VStack gap={1}>
                  <ResultValue result={now} />
                  {now.correctionReason && <Text type="supporting">Corrected: {now.correctionReason}</Text>}
                  {earlier.map((r) => (
                    <Text key={r.enteredAt} type="supporting">
                      Was <Text type="supporting" hasStrikethrough>{showValue(r)}</Text>, {r.enteredBy}, {showWhen(r.enteredAt)}
                    </Text>
                  ))}
                </VStack>
              ) : (
                <Text color="secondary">Not in yet</Text>
              ),
          },
          { key: 'range', header: 'Range', width: pixel(90), renderCell: ({ results: [r] }) => (r?.value == null ? '–' : showRange(r)) },
          {
            key: 'previous',
            header: 'Previous',
            width: pixel(94),
            renderCell: ({ previous: p, unit }) =>
              p ? (
                <VStack>
                  <Text hasTabularNumbers>{`${p.value} ${unit}`}</Text>
                  <Text type="supporting">{showWhen(p.orderedAt).split(',')[0]}</Text>
                </VStack>
              ) : (
                '–'
              ),
          },
          ...(canWrite && hasResults
            ? [
                {
                  key: 'actions',
                  header: 'Actions',
                  width: pixel(102),
                  renderCell: (i: Item) =>
                    i.results.length > 0 && (
                      <Button size="sm" variant="ghost" label={`Correct ${i.test}`} onClick={() => setDoing(i)}>
                        Correct
                      </Button>
                    ),
                },
              ]
            : []),
        ]}
      />
      <VStack as="ol" gap={1} aria-label="Steps" style={{ listStyle: 'none', margin: 0, padding: 0 }}>
        {o.steps.slice(1).map((s) => (
          <li key={s.at + s.status}>
            <Text type="supporting">
              {stepWords[s.status]} {showWhen(s.at)}, {s.by}.
            </Text>
            {s.note && <Text style={{ whiteSpace: 'pre-wrap' }}> {s.status === 'Released' ? `Message to patient: ${s.note}` : s.note}</Text>}
          </li>
        ))}
      </VStack>
      {doing === 'results' && <EnterResults {...form} />}
      {doing === 'review' && <Review {...form} />}
      {doing === 'release' && <Release {...form} />}
      {doing === 'cancel' && <CancelOrder {...form} />}
      {typeof doing === 'object' && <CorrectResult {...form} item={doing} />}
    </VStack>
  );
}

const stepWords: Record<Order['status'], string> = {
  Ordered: 'Ordered',
  Collected: 'Sample collected',
  Resulted: 'Results complete',
  Reviewed: 'Reviewed',
  Released: 'Released',
  Cancelled: 'Cancelled',
};
