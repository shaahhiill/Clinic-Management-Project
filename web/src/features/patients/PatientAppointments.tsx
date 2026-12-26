import { Button } from '@astryxdesign/core/Button';
import { useQuery } from '@tanstack/react-query';
import { useState } from 'react';
import { api, call } from '../../api/client';
import { showDate, today } from '../../app/dates';
import { Part } from '../../app/Page';
import { useCan } from '../../app/session';
import { useSite } from '../../app/site';
import { Loaded } from '../../app/states';
import { AppointmentDrawer } from '../appointments/AppointmentDrawer';
import { AppointmentTable } from '../appointments/AppointmentTable';
import { BookAppointment } from '../appointments/BookAppointment';
import { forPatient, useBanner, usePatientId } from './queries';

export function PatientAppointments() {
  const patientId = usePatientId();
  const p = useBanner(patientId).data!;
  const site = useSite();
  const canBook = useCan()('AppointmentsWrite') && !!site && p.isActive;
  const [openId, setOpenId] = useState<string>();
  const [isBooking, setIsBooking] = useState(false);
  const visits = useQuery({
    queryKey: ['patient', patientId, 'appointments'],
    queryFn: () => call(api.GET('/api/patients/{patientId}/appointments', forPatient(patientId))),
  });
  return (
    <>
      <Loaded query={visits}>
        {(items) => {
          const isAhead = (a: (typeof items)[number]) => a.date >= today() && a.status === 'Scheduled';
          return (
            <>
              <Part title="Coming up" actions={canBook && <Button label="Book appointment" onClick={() => setIsBooking(true)} />}>
                <AppointmentTable label="Coming up" items={items.filter(isAhead)} empty="Nothing booked" onOpen={setOpenId} hasYear hides={['patient']} />
              </Part>
              <Part title="Earlier">
                <AppointmentTable label="Earlier" items={items.filter((a) => !isAhead(a)).reverse()} empty="No earlier appointments" onOpen={setOpenId} hasYear hides={['patient']} />
              </Part>
            </>
          );
        }}
      </Loaded>
      {openId && <AppointmentDrawer id={openId} onClose={() => setOpenId(undefined)} />}
      {isBooking && site && (
        <BookAppointment
          siteId={site.id}
          patient={{ id: patientId, label: `${p.lastName}, ${p.firstName}, born ${showDate(p.dateOfBirth)}, ${p.clinicId}` }}
          onClose={() => setIsBooking(false)}
        />
      )}
    </>
  );
}
