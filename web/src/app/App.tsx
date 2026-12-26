import { Center } from '@astryxdesign/core/Center';
import { Spinner } from '@astryxdesign/core/Spinner';
import { Navigate, Outlet, Route, Routes, useLocation, useSearchParams } from 'react-router';
import { AuthenticatorSetup } from '../features/account/AuthenticatorSetup';
import { EnterCode } from '../features/account/EnterCode';
import { ForgotPassword } from '../features/account/ForgotPassword';
import { MyAccount } from '../features/account/MyAccount';
import { ResetPassword } from '../features/account/ResetPassword';
import { SignIn } from '../features/account/SignIn';
import { Rota } from '../features/organisation/Rota';
import { Sites } from '../features/organisation/Sites';
import { Staff } from '../features/organisation/Staff';
import { Dashboard } from '../features/dashboard/Dashboard';
import { useCan, useSessionQuery, type Permission } from './session';
import { Page } from './Page';
import { Shell } from './Shell';
import { LoadError, NoPermission, NotFound } from './states';

export function App() {
  const session = useSessionQuery();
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
          <Route path="/sign-in" element={<SignIn />} />
          <Route path="/forgot-password" element={<ForgotPassword />} />
          <Route path="*" element={<ToSignIn />} />
        </>
      )}
      {stage === 'NeedsCode' && <Route path="*" element={<EnterCode />} />}
      {stage === 'NeedsAuthenticatorSetup' && <Route path="*" element={<AuthenticatorSetup />} />}
      {stage === 'Active' && (
        <>
          <Route path="/sign-in" element={<AfterSignIn />} />
          <Route element={<Shell />}>
            <Route index element={<Dashboard />} />
            <Route path="/account" element={<MyAccount />} />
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

function Needs({ permission }: { permission: Permission }) {
  return useCan()(permission) ? (
    <Outlet />
  ) : (
    <Page title="No access">
      <NoPermission />
    </Page>
  );
}

function ToSignIn() {
  const { pathname } = useLocation();
  return <Navigate to={pathname === '/' ? '/sign-in' : `/sign-in?next=${encodeURIComponent(pathname)}`} replace />;
}

function AfterSignIn() {
  const next = useSearchParams()[0].get('next') ?? '/';
  // Only addresses inside the application, so a crafted link cannot send someone elsewhere.
  return <Navigate to={/^\/[^/\\]/.test(next) ? next : '/'} replace />;
}
