import { Icon } from '@astryxdesign/core/Icon';
import { Token } from '@astryxdesign/core/Token';
import { ClockIcon } from '@heroicons/react/24/solid';
import type { Schemas } from '../../api/client';

export type FollowUp = Schemas['FollowUpItem'];
export type Referral = Schemas['ReferralItem'];

export const statusWords: Record<Referral['status'], string> = {
  Written: 'Letter not sent yet',
  Sent: 'Waiting for an appointment',
  Booked: 'Appointment made',
  Closed: 'Closed',
  Cancelled: 'Cancelled',
};

export const Overdue = () => <Token size="sm" color="yellow" icon={<Icon icon={ClockIcon} size="xsm" />} label="Overdue" />;
