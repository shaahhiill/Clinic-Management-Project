import { Button } from '@astryxdesign/core/Button';
import { EmptyState } from '@astryxdesign/core/EmptyState';
import { Icon } from '@astryxdesign/core/Icon';
import { HStack } from '@astryxdesign/core/Layout';
import { pixel, proportional, Table } from '@astryxdesign/core/Table';
import { Text } from '@astryxdesign/core/Text';
import { ExclamationTriangleIcon } from '@heroicons/react/24/solid';
import { showDate, showDay, showTime } from '../../app/dates';
import { statusWords, typeWords, type Appointment } from './queries';

type Props = {
  label: string;
  items: Appointment[];
  empty: string;
  onOpen: (id: string) => void;
  hasYear?: boolean;
  /** Leaves out what the surrounding page already says. */
  hides?: ('patient' | 'date')[];
};

export function AppointmentTable({ label, items, empty, onOpen, hasYear, hides = [] }: Props) {
  return (
    <Table
      data={items}
      idKey="id"
      density="compact"
      aria-label={label}
      emptyState={<EmptyState title={empty} isCompact headingLevel={2} />}
      columns={[
        ...(hides.includes('date')
          ? []
          : [{ key: 'date', header: 'Date', width: pixel(130), renderCell: (a: Appointment) => (hasYear ? showDate(a.date) : showDay(a.date)) }]),
        { key: 'start', header: 'Time', width: pixel(120), renderCell: (a) => `${showTime(a.start)}–${showTime(a.end)}` },
        ...(hides.includes('patient') ? [] : [{ key: 'patient', header: 'Patient', width: proportional(1, { minWidth: 130 }) }]),
        { key: 'clinician', header: 'Clinician', width: proportional(1, { minWidth: 130 }) },
        { key: 'type', header: 'Type', width: pixel(130), renderCell: (a) => typeWords[a.type] },
        {
          key: 'status',
          header: 'Status',
          width: pixel(170),
          renderCell: (a) =>
            a.isClinicianAway ? (
              <HStack gap={1} vAlign="center">
                <Icon icon={ExclamationTriangleIcon} size="xsm" color="warning" />
                <Text>Clinician away</Text>
              </HStack>
            ) : (
              statusWords[a.status]
            ),
        },
        {
          key: 'open',
          header: 'Actions',
          width: pixel(100),
          renderCell: (a) => (
            <Button size="sm" variant="ghost" label={`Open ${a.patient}, ${showDay(a.date)} ${showTime(a.start)}`} onClick={() => onOpen(a.id)}>
              Open
            </Button>
          ),
        },
      ]}
    />
  );
}
