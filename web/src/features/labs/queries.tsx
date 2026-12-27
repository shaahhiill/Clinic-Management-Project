import { Icon } from '@astryxdesign/core/Icon';
import { HStack } from '@astryxdesign/core/Layout';
import { Text } from '@astryxdesign/core/Text';
import { Token } from '@astryxdesign/core/Token';
import { ArrowDownIcon, ArrowUpIcon, ExclamationTriangleIcon } from '@heroicons/react/24/solid';
import { useQuery } from '@tanstack/react-query';
import { api, call, type Schemas } from '../../api/client';

export type Order = Schemas['LabOrderResponse'];
export type Item = Schemas['LabItem'];
export type Result = Schemas['LabResultItem'];

export const useLabTests = () => useQuery({ queryKey: ['lab-tests'], queryFn: () => call(api.GET('/api/lab-tests')), staleTime: 60_000 });

export const statusWords: Record<Order['status'], string> = {
  Ordered: 'Waiting for a sample',
  Collected: 'Waiting for results',
  Resulted: 'Ready to review',
  Reviewed: 'Reviewed, not released',
  Released: 'Released to patient',
  Cancelled: 'Cancelled',
};

export const Urgent = () => <Token size="sm" color="red" icon={<Icon icon={ExclamationTriangleIcon} size="xsm" />} label="Urgent" />;

export const showRange = ({ low, high }: Pick<Result, 'low' | 'high'>) =>
  low != null && high != null ? `${low} to ${high}` : low != null ? `${low} or more` : high != null ? `${high} or less` : 'None';

type Shown = Pick<Result, 'value' | 'text' | 'unit' | 'flag'>;

export const showValue = (r: Shown) => (r.value == null ? r.text! : `${r.value} ${r.unit}`);

/** The result, and in words whether it is outside its range. */
export function ResultValue({ result: r }: { result: Shown }) {
  return (
    <HStack gap={2} vAlign="center" wrap="wrap">
      <Text hasTabularNumbers weight="semibold">
        {showValue(r)}
      </Text>
      {(r.flag === 'Low' || r.flag === 'High') && (
        <Token size="sm" color="yellow" icon={<Icon icon={r.flag === 'Low' ? ArrowDownIcon : ArrowUpIcon} size="xsm" />} label={r.flag} />
      )}
    </HStack>
  );
}
