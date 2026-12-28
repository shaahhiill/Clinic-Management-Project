import '@astryxdesign/core/reset.css';
import '@astryxdesign/core/astryx.css';
import '@astryxdesign/theme-neutral/fonts.css';
import './themes/clinic/clinic.css';
import './app/app.css';
import { InternationalizationProvider } from '@astryxdesign/core/i18n';
import { LinkProvider } from '@astryxdesign/core/Link';
import { Theme } from '@astryxdesign/core/theme';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { StrictMode, type ComponentProps } from 'react';
import { createRoot } from 'react-dom/client';
import { BrowserRouter, Link } from 'react-router';
import { ApiError } from './api/client';
import { App } from './app/App';
import { useMode } from './app/theme';
import { clinicTheme } from './themes/clinic/clinic';

const queries = new QueryClient({
  defaultOptions: {
    queries: {
      staleTime: 10_000,
      // Trying again will not change a refusal or a bad request.
      retry: (count, error) => count < 2 && !(error instanceof ApiError && error.status >= 400 && error.status < 500),
    },
  },
});

/** Astryx passes both `href` and `to`. In-app addresses go through the router. */
function AppLink({ href, to, ...props }: ComponentProps<'a'> & { to?: string }) {
  const target = to ?? href;
  return target?.startsWith('/') && !target.startsWith('/api/') && !props.download ? (
    <Link to={target} {...props} />
  ) : (
    <a href={target} {...props}>
      {props.children}
    </a>
  );
}

function Root() {
  return (
    // The locale also decides how typed dates are read. In British English 3/4/1980 is 3 April.
    <InternationalizationProvider locale="en-GB">
      <Theme theme={clinicTheme} mode={useMode()}>
        <LinkProvider component={AppLink}>
          <QueryClientProvider client={queries}>
            <BrowserRouter>
              <App />
            </BrowserRouter>
          </QueryClientProvider>
        </LinkProvider>
      </Theme>
    </InternationalizationProvider>
  );
}

createRoot(document.getElementById('root')!).render(
  <StrictMode>
    <Root />
  </StrictMode>,
);
