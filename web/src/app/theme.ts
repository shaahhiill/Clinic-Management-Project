import { useSyncExternalStore } from 'react';

export type Mode = 'system' | 'light' | 'dark';
const KEY = 'clinic.theme';
const listeners = new Set<() => void>();

const read = (): Mode => {
  const saved = localStorage.getItem(KEY);
  return saved === 'light' || saved === 'dark' ? saved : 'system';
};

export function setMode(mode: Mode) {
  localStorage.setItem(KEY, mode);
  listeners.forEach((l) => l());
}

export const useMode = () =>
  useSyncExternalStore((l) => {
    listeners.add(l);
    return () => listeners.delete(l);
  }, read);
