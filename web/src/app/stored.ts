import { useSyncExternalStore } from 'react';

/** A preference kept in this browser. Never for patient data. */
export function stored(key: string) {
  const listeners = new Set<() => void>();
  const subscribe = (l: () => void) => {
    listeners.add(l);
    return () => listeners.delete(l);
  };
  return {
    set(value: string) {
      localStorage.setItem(key, value);
      listeners.forEach((l) => l());
    },
    use: () => useSyncExternalStore(subscribe, () => localStorage.getItem(key)),
  };
}
