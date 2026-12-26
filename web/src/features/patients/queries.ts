import { useQuery } from '@tanstack/react-query';
import { useParams } from 'react-router';
import { api, call } from '../../api/client';

export const usePatientId = () => useParams().patientId!;
export const forPatient = (patientId: string) => ({ params: { path: { patientId } } });

export const useBanner = (patientId: string) =>
  useQuery({ queryKey: ['patient', patientId], queryFn: () => call(api.GET('/api/patients/{patientId}', forPatient(patientId))) });
