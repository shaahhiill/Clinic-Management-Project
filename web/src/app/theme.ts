import { stored } from './stored';

export type Mode = 'system' | 'light' | 'dark';
const theme = stored('clinic.theme');

export const setMode = (mode: Mode) => theme.set(mode);

export function useMode(): Mode {
  const saved = theme.use();
  return saved === 'light' || saved === 'dark' ? saved : 'system';
}
