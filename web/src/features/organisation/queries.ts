import { useQuery } from '@tanstack/react-query';
import { api, call } from '../../api/client';

export const useSites = () => useQuery({ queryKey: ['sites'], queryFn: () => call(api.GET('/api/sites')) });
export const useStaff = () => useQuery({ queryKey: ['staff'], queryFn: () => call(api.GET('/api/staff')) });
