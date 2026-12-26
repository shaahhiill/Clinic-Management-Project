import { AlertDialog } from '@astryxdesign/core/AlertDialog';
import { useEffect, useState } from 'react';
import { api } from '../api/client';
import { lastActive } from './activity';
import { signOut, useSession } from './session';

const WARN_SECONDS = 120;
/** Typing sends nothing to the server, so tell it at most this often that someone is still here. */
const TELL_SERVER_MS = 60_000;

const keepAlive = () => void api.POST('/api/auth/keep-alive').catch(() => undefined);

export function IdleWarning() {
  const { idleSeconds } = useSession();
  const [left, setLeft] = useState(idleSeconds);
  const isWarning = left <= WARN_SECONDS;

  useEffect(() => {
    const tick = () => {
      const seconds = Math.ceil(idleSeconds - (Date.now() - lastActive()) / 1000);
      if (seconds <= 0) {
        clearInterval(timer);
        void signOut('ended');
      } else setLeft(seconds);
    };
    const timer = setInterval(tick, 1000);
    return () => clearInterval(timer);
  }, [idleSeconds]);

  useEffect(() => {
    if (isWarning) return;
    let told = 0;
    const onInput = () => {
      if (Date.now() - Math.max(told, lastActive()) < TELL_SERVER_MS) return;
      told = Date.now();
      keepAlive();
    };
    addEventListener('keydown', onInput);
    addEventListener('pointerdown', onInput);
    return () => {
      removeEventListener('keydown', onInput);
      removeEventListener('pointerdown', onInput);
    };
  }, [isWarning]);

  const minutes = Math.ceil(left / 60);
  return (
    <AlertDialog
      isOpen={isWarning}
      onOpenChange={(open) => !open && keepAlive()}
      title="Are you still there?"
      // Whole minutes, so a screen reader is not interrupted every second.
      description={`You will be signed out in ${minutes === 1 ? 'less than a minute' : `about ${minutes} minutes`} to protect patient information. Unsaved changes will be lost.`}
      // Escape does the same as cancel, so cancel is the choice that loses nothing.
      cancelLabel="Stay signed in"
      actionLabel="Sign out now"
      actionVariant="secondary"
      onAction={() => void signOut()}
    />
  );
}
