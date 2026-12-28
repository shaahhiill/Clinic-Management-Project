import { useSyncExternalStore } from 'react';
import { stored } from './stored';

export type Mode = 'system' | 'light' | 'dark';
const theme = stored('clinic.theme');
const device = matchMedia('(prefers-color-scheme: dark)');
const onDeviceChange = (changed: () => void) => {
  device.addEventListener('change', changed);
  return () => device.removeEventListener('change', changed);
};

export const setMode = (mode: Mode) => theme.set(mode);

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
