import { Button } from '@astryxdesign/core/Button';
import { DateInput } from '@astryxdesign/core/DateInput';
import { EmptyState } from '@astryxdesign/core/EmptyState';
import { Icon } from '@astryxdesign/core/Icon';
import { HStack, VStack } from '@astryxdesign/core/Layout';
import { NumberInput } from '@astryxdesign/core/NumberInput';
import { SegmentedControl, SegmentedControlItem } from '@astryxdesign/core/SegmentedControl';
import { Selector } from '@astryxdesign/core/Selector';
import { pixel, proportional, Table } from '@astryxdesign/core/Table';
import { Text } from '@astryxdesign/core/Text';
import { TextInput } from '@astryxdesign/core/TextInput';
import { Token } from '@astryxdesign/core/Token';
import { ExclamationTriangleIcon } from '@heroicons/react/24/solid';
import { useQuery } from '@tanstack/react-query';
import { useState } from 'react';
import { useNavigate, useSearchParams } from 'react-router';
import { api, call, type Schemas } from '../../api/client';
import { showDate, today, type ISODate } from '../../app/dates';
import { EditDrawer, useSave } from '../../app/EditDrawer';
import { Page } from '../../app/Page';
import { useCan } from '../../app/session';
import { useSite } from '../../app/site';
import { fieldStatus, Loaded } from '../../app/states';

type Item = Schemas['StockListItem'];
type Batch = Schemas['StockBatchItem'];
type Doing = { what: 'receive' | 'reorder'; item: Item } | { what: 'move'; item: Item; batch: Batch } | { what: 'add' };
const refresh = ['stock', 'patient'];

export const Alert = ({ label }: { label: string }) => <Token size="sm" color="yellow" icon={<Icon icon={ExclamationTriangleIcon} size="xsm" />} label={label} />;

const needsAttention = (i: Item) => i.isLow || i.batches.some((b) => b.isExpired || b.isExpiringSoon);

export function Stock() {
  const site = useSite();
  const canWrite = useCan()('StockWrite');
  const [params, setParams] = useSearchParams();
  const showsAll = params.get('view') === 'all';
  const [doing, setDoing] = useState<Doing>();
  const close = () => setDoing(undefined);
  const stock = useQuery({
    queryKey: ['stock', site?.id],
    queryFn: () => call(api.GET('/api/stock', { params: { query: { siteId: site!.id } } })),
    enabled: !!site,
  });
  if (!site)
    return (
      <Page title="Stock">
        <EmptyState title="No site to show" description="You have not been assigned to an open site." headingLevel={2} />
      </Page>
    );
  return (
    <Page title={`Stock, ${site.name}`} actions={canWrite && <Button label="Add medicine" onClick={() => setDoing({ what: 'add' })} />}>
      <SegmentedControl label="Show" value={showsAll ? 'all' : 'attention'} onChange={(view) => setParams({ view }, { replace: true })}>
        <SegmentedControlItem value="attention" label="Needs attention" />
        <SegmentedControlItem value="all" label="All" />
      </SegmentedControl>
      <Loaded query={stock}>
        {(all) => (
          <>
            {all.some((i) => i.isSample) && <Text>Sample data, not for clinical use. The medicines named here do not exist.</Text>}
            <Table
              data={showsAll ? all : all.filter(needsAttention)}
              idKey="id"
              density="compact"
              verticalAlign="top"
              className="first-line"
              aria-label="Stock"
              emptyState={<EmptyState title={all.length === 0 ? 'No medicines are kept here yet' : 'Nothing is low or expiring'} isCompact headingLevel={2} />}
              columns={[
                { key: 'medicine', header: 'Medicine', width: proportional(1, { minWidth: 110 }) },
                {
                  key: 'usable',
                  header: 'Can be used',
                  width: pixel(118),
                  renderCell: (i) => (
                    <VStack gap={1} hAlign="start">
                      <Text hasTabularNumbers weight="semibold">
                        {i.usable.toLocaleString('en-GB')} {i.unit}
                      </Text>
                      {i.isLow && <Alert label={i.usable === 0 ? 'None left' : 'Low'} />}
                      <Text type="supporting">Order at {i.reorderAt.toLocaleString('en-GB')}</Text>
                    </VStack>
                  ),
                },
                {
                  key: 'batches',
                  header: 'Batches, soonest to expire first',
                  width: proportional(1.5, { minWidth: 165 }),
                  renderCell: (item) => (
                    <VStack gap={2} hAlign="start">
                      {item.batches.map((batch) => (
                        <VStack key={batch.id} gap={1} hAlign="start">
                          <HStack gap={2} vAlign="center" wrap="wrap">
                            <Text hasTabularNumbers>
                              {batch.number}: {batch.quantity.toLocaleString('en-GB')}
                            </Text>
                            {batch.isExpired && <Alert label="Expired" />}
                            {batch.isExpiringSoon && <Alert label="Expires soon" />}
                          </HStack>
                          <HStack gap={2} vAlign="center" wrap="wrap">
                            <Text type="supporting">Use by {showDate(batch.expiresOn)}</Text>
                            {canWrite && (
                              <Button size="sm" label={`Update batch ${batch.number} of ${item.medicine}`} onClick={() => setDoing({ what: 'move', item, batch })}>
                                Update
                              </Button>
                            )}
                          </HStack>
                        </VStack>
                      ))}
                      {item.batches.length === 0 && <Text color="secondary">None</Text>}
                    </VStack>
                  ),
                },
                {
                  key: 'actions',
                  header: 'Actions',
                  width: pixel(104),
                  renderCell: (item) => (
                    <VStack gap={1} hAlign="start">
                      {canWrite && (
                        <Button size="sm" label={`Record delivery of ${item.medicine}`} onClick={() => setDoing({ what: 'receive', item })}>
                          Delivery
                        </Button>
                      )}
                      <Button size="sm" variant="ghost" label={`History of ${item.medicine}`} href={`/stock/${item.id}`}>
                        History
                      </Button>
                      {canWrite && (
                        <Button size="sm" variant="ghost" label={`Order at: change for ${item.medicine}`} onClick={() => setDoing({ what: 'reorder', item })}>
                          Order at
                        </Button>
                      )}
                    </VStack>
                  ),
                },
              ]}
            />
          </>
        )}
      </Loaded>
      {doing?.what === 'add' && <Add siteId={site.id} onClose={close} />}
      {doing?.what === 'receive' && <Receive item={doing.item} onClose={close} />}
      {doing?.what === 'reorder' && <Reorder item={doing.item} onClose={close} />}
      {doing?.what === 'move' && <Move item={doing.item} batch={doing.batch} onClose={close} />}
    </Page>
  );
}

/** Each form makes its key once, so a repeated click is recorded once. */
const useKey = () => useState(() => crypto.randomUUID())[0];

const missing = (error: Error | null, isMissing: boolean, message: string) => (error && isMissing ? ({ type: 'error', message } as const) : undefined);

function Add({ siteId, onClose }: { siteId: string; onClose: () => void }) {
  const navigate = useNavigate();
  const medicines = useQuery({ queryKey: ['medications'], queryFn: () => call(api.GET('/api/medications')), staleTime: 60_000 });
  const [medicationId, setMedicationId] = useState<string>();
  const [unit, setUnit] = useState('');
  const [reorderAt, setReorderAt] = useState<number | null>(null);
  const save = useSave(() => call(api.POST('/api/stock', { body: { siteId, medicationId: medicationId!, unit, reorderAt: reorderAt! } })), {
    refresh,
    message: 'Medicine added. Record a delivery next.',
    onDone: () => {
      onClose();
      void navigate('/stock?view=all', { replace: true });
    },
  });
  return (
    <EditDrawer title="Add medicine" save={save} submitLabel="Add medicine" onClose={onClose}>
      <Selector
        label="Medicine"
        options={(medicines.data ?? []).map((m) => ({ value: m.id, label: m.name }))}
        value={medicationId}
        onChange={setMedicationId}
        hasSearch
        status={fieldStatus(save.error, 'medicationId') ?? missing(save.error, !medicationId, 'Choose a medicine.')}
      />
      <TextInput label="Counted in" description="What one means, such as tablets or inhalers. It cannot be changed later." value={unit} onChange={setUnit} status={fieldStatus(save.error, 'unit') ?? missing(save.error, !unit.trim(), 'Enter what is counted.')} autoComplete="off" />
      <NumberInput label="Order more at" description="It is shown as low at this number" isIntegerOnly min={0} value={reorderAt} onChange={setReorderAt} status={fieldStatus(save.error, 'reorderAt') ?? missing(save.error, reorderAt === null, 'Enter a number.')} />
    </EditDrawer>
  );
}

function Reorder({ item, onClose }: { item: Item; onClose: () => void }) {
  const [reorderAt, setReorderAt] = useState(item.reorderAt);
  const save = useSave(() => call(api.PUT('/api/stock/{id}', { params: { path: { id: item.id } }, body: { reorderAt, version: item.version } })), { refresh, message: 'Saved', onDone: onClose });
  return (
    <EditDrawer title="When to order more" save={save} onClose={onClose}>
      <Text>{item.medicine}</Text>
      <NumberInput label="Order more at" description="It is shown as low at this number" units={item.unit} isIntegerOnly min={0} value={reorderAt} onChange={setReorderAt} status={fieldStatus(save.error, 'reorderAt')} />
    </EditDrawer>
  );
}

function Receive({ item, onClose }: { item: Item; onClose: () => void }) {
  const id = useKey();
  const [batchNumber, setBatchNumber] = useState('');
  const [expiresOn, setExpiresOn] = useState<ISODate>();
  const [quantity, setQuantity] = useState<number | null>(null);
  const [reason, setReason] = useState('');
  const save = useSave(
    () => call(api.POST('/api/stock/{id}/receipts', { params: { path: { id: item.id } }, body: { id, batchNumber, expiresOn: expiresOn!, quantity: quantity!, reason } })),
    { refresh, message: 'Delivery recorded', onDone: onClose },
  );
  return (
    <EditDrawer title="Record delivery" save={save} submitLabel="Record delivery" onClose={onClose}>
      <Text>{item.medicine}. Copy the batch number and expiry date from the pack.</Text>
      <TextInput label="Batch number" value={batchNumber} onChange={setBatchNumber} status={fieldStatus(save.error, 'batchNumber') ?? missing(save.error, !batchNumber.trim(), 'Enter the batch number.')} autoComplete="off" />
      <DateInput label="Expiry date" description="The last day it may be used" weekStartsOn="mon" min={today()} value={expiresOn} onChange={setExpiresOn} status={fieldStatus(save.error, 'expiresOn') ?? missing(save.error, !expiresOn, 'Enter the expiry date.')} />
      <NumberInput label="How many" units={item.unit} isIntegerOnly min={1} value={quantity} onChange={setQuantity} status={fieldStatus(save.error, 'quantity') ?? missing(save.error, quantity === null, 'Enter how many.')} />
      <TextInput label="Where it came from" description="Such as the supplier and delivery note" value={reason} onChange={setReason} status={fieldStatus(save.error, 'reason') ?? missing(save.error, !reason.trim(), 'Enter where it came from.')} autoComplete="off" />
    </EditDrawer>
  );
}

type Kind = 'Issued' | 'Disposed' | 'Counted';
const kinds: Record<Kind, { option: string; quantity: string; reason: string }> = {
  Issued: { option: 'Used in the clinic', quantity: 'How many were used', reason: 'What it was used for' },
  Disposed: { option: 'Disposed of', quantity: 'How many were disposed of', reason: 'Why' },
  Counted: { option: 'Counted, and the number is different', quantity: 'How many are really there', reason: 'What you think happened' },
};

function Move({ item, batch, onClose }: { item: Item; batch: Batch; onClose: () => void }) {
  const id = useKey();
  const [type, setType] = useState<Kind>(batch.isExpired ? 'Disposed' : 'Issued');
  const [quantity, setQuantity] = useState<number | null>(null);
  const [reason, setReason] = useState('');
  const save = useSave(
    () => call(api.POST('/api/stock/batches/{id}/movements', { params: { path: { id: batch.id } }, body: { id, type, quantity: quantity!, reason, version: batch.version } })),
    { refresh, message: 'Stock updated', onDone: onClose },
  );
  return (
    <EditDrawer title={`Update batch ${batch.number}`} save={save} onClose={onClose}>
      <Text>
        {item.medicine}. {batch.quantity.toLocaleString('en-GB')} {item.unit}, use by {showDate(batch.expiresOn)}.
      </Text>
      <Selector
        label="What happened"
        description="To give it to a patient, open their Medicines page."
        options={(Object.keys(kinds) as Kind[]).filter((k) => k !== 'Issued' || !batch.isExpired).map((value) => ({ value, label: kinds[value].option }))}
        value={type}
        onChange={(v) => setType(v as Kind)}
      />
      <NumberInput
        label={kinds[type].quantity}
        units={item.unit}
        isIntegerOnly
        min={type === 'Counted' ? 0 : 1}
        value={quantity}
        onChange={setQuantity}
        status={fieldStatus(save.error, 'quantity') ?? missing(save.error, quantity === null, 'Enter how many.')}
      />
      <TextInput label={kinds[type].reason} value={reason} onChange={setReason} status={fieldStatus(save.error, 'reason') ?? missing(save.error, !reason.trim(), 'Enter a reason.')} autoComplete="off" />
    </EditDrawer>
  );
}
