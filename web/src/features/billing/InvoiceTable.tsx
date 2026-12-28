import { EmptyState } from '@astryxdesign/core/EmptyState';
import { Link } from '@astryxdesign/core/Link';
import { pixel, proportional, Table } from '@astryxdesign/core/Table';
import { showDate } from '../../app/dates';
import { showMoney, statusWords, type InvoiceItem } from './queries';

type Props = { label: string; items: InvoiceItem[]; empty: string; hidesPatient?: boolean };

export function InvoiceTable({ label, items, empty, hidesPatient }: Props) {
  return (
    <Table
      data={items}
      idKey="id"
      density="compact"
      aria-label={label}
      emptyState={<EmptyState title={empty} isCompact headingLevel={2} />}
      columns={[
        {
          key: 'reference',
          header: 'Invoice',
          width: pixel(112),
          renderCell: (i) => <Link href={`/patients/${i.patientId}/billing/${i.id}`}>{i.reference ?? 'Draft'}</Link>,
        },
        ...(hidesPatient ? [] : [{ key: 'patient', header: 'Patient', width: proportional(1, { minWidth: 120 }) }]),
        // The amount and status come first, so that they stay in view on a tablet.
        { key: 'balance', header: 'To pay', align: 'end', width: pixel(104), renderCell: (i) => (i.status === 'Draft' ? '–' : showMoney(i.balance)) },
        { key: 'status', header: 'Status', width: pixel(150), renderCell: (i) => statusWords[i.status] + (i.isOverdue ? ', overdue' : '') },
        { key: 'dueDate', header: 'Due', width: pixel(120), renderCell: (i) => (i.dueDate ? showDate(i.dueDate) : '–') },
        { key: 'total', header: 'Total', align: 'end', width: pixel(110), renderCell: (i) => showMoney(i.total) },
        { key: 'date', header: 'Date', width: pixel(120), renderCell: (i) => showDate(i.date) },
      ]}
    />
  );
}
