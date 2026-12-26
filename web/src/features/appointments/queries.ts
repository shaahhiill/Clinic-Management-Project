import { keepPreviousData, useQuery } from '@tanstack/react-query';
import { api, call, type Schemas } from '../../api/client';
import type { ISODate } from '../../app/dates';

export type Appointment = Schemas['AppointmentItem'];

export const statusWords: Record<Appointment['status'], string> = {
  Scheduled: 'Booked',
  Arrived: 'Waiting',
  InConsultation: 'With clinician',
  Completed: 'Completed',
  Cancelled: 'Cancelled',
  DidNotAttend: 'Did not attend',
};

export const typeWords: Record<Appointment['type'], string> = {
  Consultation: 'Consultation',
  FollowUp: 'Follow-up',
  Procedure: 'Procedure',
  HealthCheck: 'Health check',
};

/** Refreshes itself, so several desks see the same list. Marked as background, so that it cannot keep an
 * unattended screen signed in. */
export const useAppointments = (siteId: string, from: ISODate, to: ISODate) =>
  useQuery({
    queryKey: ['appointments', siteId, from, to],
    queryFn: () =>
      call(api.GET('/api/appointments', { params: { query: { siteId, from, to } }, headers: { 'X-Clinic-Background': '1' } })),
    refetchInterval: 30_000,
    placeholderData: keepPreviousData,
  });
