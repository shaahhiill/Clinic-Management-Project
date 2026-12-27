import { useQuery, useQueryClient } from '@tanstack/react-query';
import { useCallback } from 'react';
import { api, call, type Schemas } from '../api/client';
import { leave } from './activity';

export type Session = Schemas['SessionResponse'];
export type Permission = Schemas['Permission'];

/** Any one of these gives access to the reports page. The server lists the reports behind each. */
export const reportPermissions: Permission[] = ['ReportsOperational', 'ReportsAppointments', 'ReportsClinical', 'ReportsFinancial'];

export const useSessionQuery = () =>
  useQuery({ queryKey: ['session'], queryFn: () => call(api.GET('/api/auth/session')), staleTime: Infinity });

/** For screens inside the shell, where someone is always signed in. */
export const useSession = () => useSessionQuery().data!;

/** Hides what a role cannot use. The server decides what it may actually do. */
export function useCan() {
  const { permissions } = useSession();
  return useCallback((p: Permission) => permissions.includes(p), [permissions]);
}

export function useRefreshSession() {
  const client = useQueryClient();
  return () => client.invalidateQueries({ queryKey: ['session'] });
}

/** Ends the session on the server first, so it does not outlive this browser's clock. */
export async function signOut(reason: 'ended' | 'signed-out' = 'signed-out') {
  await api.POST('/api/auth/sign-out').catch(() => undefined);
  leave(reason);
}
