import { useSyncExternalStore } from 'react';
import { stored } from './stored';

export type Mode = 'system' | 'light' | 'dark';
const theme = stored('clinic.theme');
const device = matchMedia('(prefers-color-scheme: dark)');
const onDeviceChange = (changed: () => void) => {
  device.addEventListener('change', changed);
  return () => device.removeEventListener('change', changed);
};

// Without this, some parts fade to their new colours while the rest have already changed.
const still = new CSSStyleSheet();
still.replaceSync('*, *::before, *::after { transition: none !important; }');

export function setMode(mode: Mode) {
  document.adoptedStyleSheets.push(still);
  theme.set(mode);
  requestAnimationFrame(() =>
    requestAnimationFrame(() => {
      document.adoptedStyleSheets = document.adoptedStyleSheets.filter((s) => s !== still);
    }),
  );
}

export function useMode(): Mode {
  const saved = theme.use();
  return saved === 'light' || saved === 'dark' ? saved : 'system';
}

/** What is on screen now, whether chosen here or taken from the device. */
export function useIsDark() {
  const mode = useMode();
  const isDeviceDark = useSyncExternalStore(onDeviceChange, () => device.matches);
  return mode === 'system' ? isDeviceDark : mode === 'dark';
}

/** Going back to the device's own colours also goes back to following the device. */
export const setDark = (isDark: boolean) => setMode(isDark === device.matches ? 'system' : isDark ? 'dark' : 'light');
