import { Button } from '@astryxdesign/core/Button';
import { DateInput } from '@astryxdesign/core/DateInput';
import { HStack, VStack } from '@astryxdesign/core/Layout';
import { MetadataList, MetadataListItem } from '@astryxdesign/core/MetadataList';
import { NumberInput } from '@astryxdesign/core/NumberInput';
import { Selector } from '@astryxdesign/core/Selector';
import { pixel, proportional, Table } from '@astryxdesign/core/Table';
import { Text } from '@astryxdesign/core/Text';
import { TextInput } from '@astryxdesign/core/TextInput';
import { useQuery } from '@tanstack/react-query';
import { useState } from 'react';
import { useNavigate, useParams } from 'react-router';
import { api, ApiError, call, type Schemas } from '../../api/client';
import { showDate, today, type ISODate } from '../../app/dates';
import { EditDrawer, useSave } from '../../app/EditDrawer';
import { Part } from '../../app/Page';
import { useCan } from '../../app/session';
import { fieldStatus, Loaded, SaveError } from '../../app/states';
import { methodWords, showMoney, showVat, statusWords } from './queries';

type Details = Schemas['InvoiceDetails'];
const refresh = ['invoice', 'invoices', 'patient'];
const at = (id: string) => ({ params: { path: { id } } });

export const useInvoice = (id: string) => useQuery({ queryKey: ['invoice', id], queryFn: () => call(api.GET('/api/invoices/{id}', at(id))) });

export function Invoice() {
  const query = useInvoice(useParams().invoiceId!);
  if (query.error instanceof ApiError && query.error.status === 404) return <Text>This invoice does not exist, or belongs to a site you do not work at.</Text>;
  return (
    <VStack maxWidth={820}>
      <Loaded query={query}>{(d) => <Body key={d.invoice.id} details={d} />}</Loaded>
    </VStack>
  );
}

function Body({ details: d }: { details: Details }) {
  const { id, patientId, status, balance, reference, isOverdue, total } = d.invoice;
  const can = useCan();
  const [doing, setDoing] = useState<'pay' | 'refund' | 'credit' | 'delete'>();
  const close = () => setDoing(undefined);
  const issue = useSave(() => call(api.POST('/api/invoices/{id}/issue', { ...at(id), body: { total, version: d.version } })), { refresh, message: 'Invoice issued' });
  const isDraft = status === 'Draft';
  const canWrite = can('InvoicesWrite');

  return (
    <VStack gap={8}>
      <Part
        title={reference ? `Invoice ${reference}` : 'Draft invoice'}
        actions={
          <HStack gap={2} wrap="wrap">
            {isDraft && canWrite && (
              <>
                <Button variant="primary" label={`Issue for ${showMoney(total)}`} isLoading={issue.isPending} onClick={() => issue.mutate()} />
                <Button label="Edit" href={`/patients/${patientId}/billing/${id}/edit`} />
                <Button variant="ghost" label="Delete draft" onClick={() => setDoing('delete')} />
              </>
            )}
            {!isDraft && balance > 0 && can('PaymentsWrite') && <Button variant="primary" label="Record payment" onClick={() => setDoing('pay')} />}
            {!isDraft && <Button label="Download to print" href={`/api/invoices/${id}/print`} />}
            {canWrite && d.paid > 0 && <Button variant={balance < 0 ? 'primary' : 'secondary'} label="Refund" onClick={() => setDoing('refund')} />}
            {canWrite && !isDraft && d.credited < total && <Button label="Credit note" onClick={() => setDoing('credit')} />}
          </HStack>
        }
      >
        <SaveError error={issue.error} />
        <MetadataList>
          <MetadataListItem label="Status">{statusWords[status] + (isOverdue ? ', overdue' : '')}</MetadataListItem>
          <MetadataListItem label="Site">{d.site}</MetadataListItem>
          {d.visitDate && <MetadataListItem label="For visit on">{showDate(d.visitDate)}</MetadataListItem>}
          <MetadataListItem label={isDraft ? 'Started' : 'Issued'}>{showDate(d.invoice.date)}</MetadataListItem>
          {d.invoice.dueDate && <MetadataListItem label="Due">{showDate(d.invoice.dueDate)}</MetadataListItem>}
        </MetadataList>
        <Table
          data={d.lines.map((l, key) => ({ ...l, key }))}
          idKey="key"
          density="compact"
          aria-label="Services on this invoice"
          columns={[
            { key: 'description', header: 'Service', width: proportional(1, { minWidth: 130 }) },
            { key: 'quantity', header: 'Quantity', align: 'end', width: pixel(84) },
            { key: 'unitPrice', header: 'Price', align: 'end', width: pixel(96), renderCell: (l) => showMoney(l.unitPrice) },
            { key: 'vatPercent', header: 'VAT', align: 'end', width: pixel(80), renderCell: (l) => showVat(l.vatPercent) },
            { key: 'net', header: 'Amount', align: 'end', width: pixel(100), renderCell: (l) => showMoney(l.net) },
          ]}
        />
        <VStack gap={1} width="min(100%, 280px)" style={{ alignSelf: 'end' }}>
          <Sum label="VAT" amount={d.vat} />
          <Sum label="Total" amount={total} isStrong />
          {d.credited > 0 && <Sum label="Credited" amount={-d.credited} />}
          {d.paid > 0 && <Sum label="Paid" amount={-d.paid} />}
          {!isDraft && <Sum label={balance < 0 ? 'To refund' : 'To pay'} amount={Math.abs(balance)} isStrong />}
        </VStack>
      </Part>

      {d.payments.length + d.creditNotes.length > 0 && (
        <Part title="Payments and credits">
          {d.creditNotes.map((c) => (
            <Text key={c.reference}>
              {showDate(c.date)}: credit note {c.reference}, {showMoney(c.amount)}, by {c.issuedBy}. {c.reason}
            </Text>
          ))}
          {d.payments.map((p) => (
            <Text key={p.id}>
              {showDate(p.date)}: {p.isRefund ? 'refund' : 'payment'}, {showMoney(p.amount)}, {methodWords[p.method].toLowerCase()}, recorded by {p.recordedBy}. {p.reason ?? p.reference}
            </Text>
          ))}
        </Part>
      )}
      {doing === 'pay' && <Pay details={d} onClose={close} />}
      {doing === 'refund' && <Refund details={d} onClose={close} />}
      {doing === 'credit' && <Credit details={d} onClose={close} />}
      {doing === 'delete' && <Delete details={d} onClose={close} />}
    </VStack>
  );
}

const Sum = ({ label, amount, isStrong }: { label: string; amount: number; isStrong?: boolean }) => (
  <HStack hAlign="between" gap={4}>
    <Text weight={isStrong ? 'semibold' : 'normal'}>{label}</Text>
    <Text weight={isStrong ? 'semibold' : 'normal'} style={{ fontVariantNumeric: 'tabular-nums' }}>{showMoney(amount)}</Text>
  </HStack>
);

type Form = { details: Details; onClose: () => void };

const Amount = ({ value, onChange, max, error }: { value: number; onChange: (v: number) => void; max: number; error: Error | null }) => (
  <NumberInput label="Amount" description={`Up to ${showMoney(max)}`} units="GBP" step={null} isWheelEnabled={false} value={value} onChange={onChange} status={fieldStatus(error, 'amount')} />
);

function Method({ value, onChange }: { value: Schemas['PaymentMethod']; onChange: (v: Schemas['PaymentMethod']) => void }) {
  return (
    <Selector label="Method" options={Object.entries(methodWords).map(([v, label]) => ({ value: v, label }))} value={value} onChange={(v) => onChange(v as Schemas['PaymentMethod'])} />
  );
}

/** Each form makes its key once, so a repeated click cannot take or return the money twice. */
const useKey = () => useState(() => crypto.randomUUID())[0];

function Pay({ details: d, onClose }: Form) {
  const { id, balance } = d.invoice;
  const key = useKey();
  const [amount, setAmount] = useState(balance);
  const [method, setMethod] = useState<Schemas['PaymentMethod']>('Card');
  const [reference, setReference] = useState('');
  const [date, setDate] = useState<ISODate>(today());
  const save = useSave(() => call(api.POST('/api/invoices/{id}/payments', { ...at(id), body: { id: key, amount, method, reference, date } })), {
    refresh,
    message: `${showMoney(amount)} recorded`,
    onDone: onClose,
  });
  return (
    <EditDrawer title="Record payment" save={save} submitLabel="Record payment" onClose={onClose}>
      <Text>This records money already received. It does not take a card payment.</Text>
      <Amount value={amount} onChange={setAmount} max={balance} error={save.error} />
      <Method value={method} onChange={setMethod} />
      <DateInput label="Received on" weekStartsOn="mon" min={d.invoice.date as ISODate} max={today()} value={date} onChange={(v) => v && setDate(v)} status={fieldStatus(save.error, 'date')} />
      <TextInput label="Reference" description="Such as a receipt number. Never a card number." isOptional autoComplete="off" value={reference} onChange={setReference} status={fieldStatus(save.error, 'reference')} />
    </EditDrawer>
  );
}

function Refund({ details: d, onClose }: Form) {
  const { id, balance } = d.invoice;
  const key = useKey();
  const [amount, setAmount] = useState(balance < 0 ? -balance : d.paid);
  const [method, setMethod] = useState<Schemas['PaymentMethod']>('Card');
  const [reason, setReason] = useState('');
  const save = useSave(() => call(api.POST('/api/invoices/{id}/refunds', { ...at(id), body: { id: key, amount, method, reason } })), {
    refresh,
    message: `${showMoney(amount)} refund recorded`,
    onDone: onClose,
  });
  return (
    <EditDrawer title="Refund" save={save} submitLabel="Record refund" onClose={onClose}>
      <Text>Records money given back, or reverses a payment recorded by mistake. The original payment stays in the history.</Text>
      <Amount value={amount} onChange={setAmount} max={d.paid} error={save.error} />
      <Method value={method} onChange={setMethod} />
      <TextInput label="Reason" value={reason} onChange={setReason} status={fieldStatus(save.error, 'reason')} />
    </EditDrawer>
  );
}

function Credit({ details: d, onClose }: Form) {
  const { id, total } = d.invoice;
  const left = Number((total - d.credited).toFixed(2));
  const key = useKey();
  const [amount, setAmount] = useState(left);
  const [reason, setReason] = useState('');
  const save = useSave(() => call(api.POST('/api/invoices/{id}/credit-notes', { ...at(id), body: { id: key, amount, reason } })), {
    refresh,
    message: 'Credit note issued',
    onDone: onClose,
  });
  return (
    <EditDrawer title="Credit note" save={save} submitLabel="Issue credit note" onClose={onClose}>
      <Text>Reduces what was charged. It cannot be undone. The reason is printed on the invoice.</Text>
      <Amount value={amount} onChange={setAmount} max={left} error={save.error} />
      <TextInput label="Reason" value={reason} onChange={setReason} status={fieldStatus(save.error, 'reason')} />
    </EditDrawer>
  );
}

function Delete({ details: d, onClose }: Form) {
  const navigate = useNavigate();
  const { id, patientId } = d.invoice;
  const save = useSave(() => call(api.DELETE('/api/invoices/{id}', { params: { path: { id }, query: { version: d.version } } })), {
    refresh: ['invoices', 'patient'],
    message: 'Draft deleted',
    onDone: () => void navigate(`/patients/${patientId}/billing`, { replace: true }),
  });
  return (
    <EditDrawer title="Delete draft" save={save} submitLabel="Delete draft" onClose={onClose}>
      <Text>This draft has not been issued, so nothing is owed. If it was for a visit, the visit returns to the list to invoice.</Text>
    </EditDrawer>
  );
}
