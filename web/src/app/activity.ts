/** Tabs share one session, so they share one record of when the server last heard from it.
 * Zero means signed out. */
const KEY = 'clinic.active';

export const markActive = () => {
  localStorage.setItem(KEY, String(Date.now()));
};

export const lastActive = () => Number(localStorage.getItem(KEY) ?? 0);

let isLeaving = false;

/** Leaves through a full page load, so no patient data stays in memory. */
export function leave(reason: 'ended' | 'signed-out') {
  // Signing out always loads the page again, because recovery codes may be on it.
  if (reason === 'ended' && location.pathname === '/sign-in') return;
  // A request that was still running is refused once the session is over. The first reason is the true one.
  if (isLeaving) return;
  isLeaving = true;
  localStorage.setItem(KEY, '0');
  const next = reason === 'ended' ? `&next=${encodeURIComponent(location.pathname + location.search)}` : '';
  location.replace(`/sign-in?reason=${reason}${next}`);
}

/** Signs this tab out when another tab signs out. */
addEventListener('storage', (e) => {
  if (e.key === KEY && e.newValue === '0') leave('signed-out');
});
