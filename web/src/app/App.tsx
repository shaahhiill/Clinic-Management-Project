import { Center } from '@astryxdesign/core/Center';
import { Spinner } from '@astryxdesign/core/Spinner';
import { Banner } from '@astryxdesign/core/Banner';
import { Button } from '@astryxdesign/core/Button';
import { lazy, Suspense, useEffect, useState } from 'react';
import { Navigate, Outlet, Route, Routes, useLocation, useSearchParams } from 'react-router';
import { AuthPage } from '../features/account/AuthPage';
import { AuthenticatorSetup } from '../features/account/AuthenticatorSetup';
import { EnterCode } from '../features/account/EnterCode';
import { ForgotPassword } from '../features/account/ForgotPassword';
import { MyAccount } from '../features/account/MyAccount';
import { ResetPassword } from '../features/account/ResetPassword';
import { SignIn } from '../features/account/SignIn';
import { TryDemo } from '../features/account/TryDemo';
import { AuditLog } from '../features/administration/AuditLog';
import { Settings } from '../features/administration/Settings';
import { Appointments } from '../features/appointments/Appointments';
import { Queue } from '../features/appointments/Queue';
import { EditInvoice, NewInvoice } from '../features/billing/EditInvoice';
import { Invoice } from '../features/billing/Invoice';
import { Invoices } from '../features/billing/Invoices';
import { PatientBilling } from '../features/billing/PatientBilling';
import { Services } from '../features/billing/Services';
import { Consultation } from '../features/consultations/Consultation';
import { Timeline } from '../features/consultations/Timeline';
import { Labs } from '../features/labs/Labs';
import { LabWork } from '../features/labs/LabWork';
import { Medicines } from '../features/medicines/Medicines';
import { Prescribe } from '../features/medicines/Prescribe';
import { Messages, PatientMessages } from '../features/messages/Messages';
import { Rota } from '../features/organisation/Rota';
import { Sites } from '../features/organisation/Sites';
import { Staff } from '../features/organisation/Staff';
import { Dashboard } from '../features/dashboard/Dashboard';
import { Documents } from '../features/patients/Documents';
import { EmergencyReview } from '../features/patients/EmergencyReview';
import { History } from '../features/patients/History';
import { PatientAppointments } from '../features/patients/PatientAppointments';
import { PatientRecord } from '../features/patients/PatientRecord';
import { PatientSearch } from '../features/patients/PatientSearch';
import { RegisterPatient } from '../features/patients/RegisterPatient';
import { Summary } from '../features/patients/Summary';
import { MyAppointments, MyDetails, MyInvoices, MyMedicines, MyResults } from '../features/portal/Portal';
import { FollowUpWork } from '../features/referrals/FollowUpWork';
import { PatientFollowUp } from '../features/referrals/Referrals';
import { Reports } from '../features/reports/Reports';
import { StockHistory } from '../features/stock/History';
import { Stock } from '../features/stock/Stock';
import { NOT_ENDED, reportPermissions, signOut, useCan, useSessionQuery, type Permission } from './session';
import { Page } from './Page';
import { Shell } from './Shell';
import { LoadError, NoPermission, NotFound } from './states';

// Loaded only for people who are not signed in, so its pictures and drawing never slow the application.
const Landing = lazy(() => import('../landing/Landing'));

export function App() {
  const session = useSessionQuery();
  const [isStillOpen, setIsStillOpen] = useState(false);
  useEffect(() => {
    const onNotEnded = () => setIsStillOpen(true);
    addEventListener(NOT_ENDED, onNotEnded);
    return () => removeEventListener(NOT_ENDED, onNotEnded);
  }, []);
  // In place of every other screen, so that nothing about a patient stays in view.
  if (isStillOpen) return <StillSignedIn />;
  if (session.isPending)
    return (
      <Center minHeight="100dvh">
        <Spinner aria-label="Loading" />
      </Center>
    );
  if (!session.data)
    return (
      <Center minHeight="100dvh" padding={5}>
        <LoadError error={session.error} retry={() => void session.refetch()} />
      </Center>
    );

  const { stage } = session.data;
  return (
    <Routes>
      <Route path="/reset-password" element={<ResetPassword />} />
      {!stage && (
        <>
          <Route
            index
            element={
              <Suspense fallback={null}>
                <Landing />
              </Suspense>
            }
          />
          <Route path="/sign-in" element={<SignIn />} />
          <Route path="/forgot-password" element={<ForgotPassword />} />
          {session.data.offersDemo && <Route path="/demo" element={<TryDemo />} />}
          <Route path="*" element={<ToSignIn />} />
        </>
      )}
      {stage === 'NeedsCode' && <Route path="*" element={<EnterCode />} />}
      {stage === 'NeedsAuthenticatorSetup' && <Route path="*" element={<AuthenticatorSetup />} />}
      {stage === 'Active' && (
        <>
          <Route path="/sign-in" element={<AfterSignIn />} />
          <Route path="/demo" element={<Navigate to="/" replace />} />
          <Route element={<Shell />}>
            <Route index element={<Dashboard />} />
            <Route path="/account" element={<MyAccount />} />
            <Route element={<Needs permission="DemographicsRead" />}>
              <Route path="/patients" element={<PatientSearch />} />
              <Route path="/patients/:patientId" element={<PatientRecord />}>
                <Route index element={<Summary />} />
                <Route element={<Needs permission="ClinicalHistoryRead" />}>
                  <Route path="history" element={<History />} />
                </Route>
                <Route element={<Needs permission="NotesRead" />}>
                  <Route path="timeline" element={<Timeline />} />
                </Route>
                <Route element={<Needs permission="PrescriptionsRead" />}>
                  <Route path="medicines" element={<Medicines />} />
                </Route>
                <Route element={<Needs permission="PrescriptionsWrite" />}>
                  <Route path="medicines/new" element={<Prescribe />} />
                </Route>
                <Route element={<Needs permission="LabsRead" />}>
                  <Route path="labs" element={<Labs />} />
                </Route>
                <Route element={<Needs permission="FollowUpDatesRead" />}>
                  <Route path="follow-up" element={<PatientFollowUp />} />
                </Route>
                <Route element={<Needs permission="MessagesRead" />}>
                  <Route path="messages" element={<PatientMessages />} />
                </Route>
                <Route path="documents" element={<Documents />} />
                <Route element={<Needs permission="AppointmentsRead" />}>
                  <Route path="appointments" element={<PatientAppointments />} />
                </Route>
                <Route element={<Needs permission="InvoicesRead" />}>
                  <Route path="billing" element={<PatientBilling />} />
                  <Route path="billing/:invoiceId" element={<Invoice />} />
                </Route>
                <Route element={<Needs permission="InvoicesWrite" />}>
                  <Route path="billing/new" element={<NewInvoice />} />
                  <Route path="billing/:invoiceId/edit" element={<EditInvoice />} />
                </Route>
              </Route>
            </Route>
            <Route element={<Needs permission="NotesRead" />}>
              <Route path="/consultations/:consultationId" element={<Consultation />} />
            </Route>
            <Route element={<Needs permission="AppointmentsRead" />}>
              <Route path="/appointments" element={<Appointments />} />
              <Route path="/queue" element={<Queue />} />
            </Route>
            <Route element={<Needs permission="LabsRead" />}>
              <Route path="/labs" element={<LabWork />} />
            </Route>
            <Route element={<Needs permission="FollowUpDatesRead" />}>
              <Route path="/follow-ups" element={<FollowUpWork />} />
            </Route>
            <Route element={<Needs permission="MessagesRead" />}>
              <Route path="/messages" element={<Messages />} />
            </Route>
            <Route element={<Needs permission="StockRead" />}>
              <Route path="/stock" element={<Stock />} />
              <Route path="/stock/:itemId" element={<StockHistory />} />
            </Route>
            <Route element={<Needs permission={reportPermissions} />}>
              <Route path="/reports/:slug?" element={<Reports />} />
            </Route>
            <Route element={<Needs permission="PortalView" />}>
              <Route path="/my/appointments" element={<MyAppointments />} />
              <Route path="/my/medicines" element={<MyMedicines />} />
              <Route path="/my/results" element={<MyResults />} />
              <Route path="/my/invoices" element={<MyInvoices />} />
              <Route path="/my/details" element={<MyDetails />} />
            </Route>
            <Route element={<Needs permission="DemographicsWrite" />}>
              <Route path="/patients/new" element={<RegisterPatient />} />
            </Route>
            <Route element={<Needs permission="InvoicesRead" />}>
              <Route path="/invoices" element={<Invoices />} />
            </Route>
            <Route element={<Needs permission="ServicesWrite" />}>
              <Route path="/services" element={<Services />} />
            </Route>
            <Route element={<Needs permission="AuditRead" />}>
              <Route path="/audit" element={<AuditLog />} />
            </Route>
            <Route element={<Needs permission="SettingsManage" />}>
              <Route path="/settings" element={<Settings />} />
            </Route>
            <Route element={<Needs permission="EmergencyAccessReview" />}>
              <Route path="/emergency-access" element={<EmergencyReview />} />
            </Route>
            <Route element={<Needs permission="OrganisationRead" />}>
              <Route path="/rota" element={<Rota />} />
              <Route path="/staff" element={<Staff />} />
              <Route path="/sites" element={<Sites />} />
            </Route>
            <Route path="*" element={<NotFound />} />
          </Route>
        </>
      )}
    </Routes>
  );
}

function StillSignedIn() {
  const [isTrying, setIsTrying] = useState(false);
  return (
    <AuthPage title="You are still signed in">
      <Banner
        status="error"
        role="alert"
        title="Signing out did not work"
        description="The server could not be reached. Do not leave this computer until you have signed out."
      />
      <Button
        label="Try again"
        variant="primary"
        isLoading={isTrying}
        onClick={() => {
          setIsTrying(true);
          void signOut().finally(() => setIsTrying(false));
        }}
      />
    </AuthPage>
  );
}

function Needs({ permission }: { permission: Permission | Permission[] }) {
  return [permission].flat().some(useCan()) ? (
    <Outlet />
  ) : (
    <Page title="No access">
      <NoPermission />
    </Page>
  );
}

function ToSignIn() {
  const { pathname, search } = useLocation();
  return <Navigate to={`/sign-in?next=${encodeURIComponent(pathname + search)}`} replace />;
}

function AfterSignIn() {
  const next = useSearchParams()[0].get('next') ?? '/';
  // Only addresses inside the application, so a crafted link cannot send someone elsewhere.
  return <Navigate to={/^\/[^/\\]/.test(next) ? next : '/'} replace />;
}
