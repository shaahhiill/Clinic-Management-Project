import { useQuery } from '@tanstack/react-query';
import { api, call, type Schemas } from '../../api/client';

export type InvoiceItem = Schemas['InvoiceItem'];

const pounds = new Intl.NumberFormat('en-GB', { style: 'currency', currency: 'GBP' });
/** £1,234.50 */
export const showMoney = (amount: number) => pounds.format(amount);

export const showVat = (percent?: number | null) => (percent == null ? 'Exempt' : `${percent}%`);

export const statusWords: Record<InvoiceItem['status'], string> = {
  Draft: 'Draft',
  Issued: 'Not paid',
  PartPaid: 'Part paid',
  Paid: 'Paid',
  Credited: 'Credited',
  RefundDue: 'Refund due',
};

export const methodWords: Record<Schemas['PaymentMethod'], string> = { Cash: 'Cash', Card: 'Card', BankTransfer: 'Bank transfer', Cheque: 'Cheque' };

export const useServices = () => useQuery({ queryKey: ['services'], queryFn: () => call(api.GET('/api/services')) });
