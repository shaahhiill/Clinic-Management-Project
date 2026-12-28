import { Drawer, type DrawerProps } from '@astryxdesign/core/Drawer';
import { useLayoutEffect, useRef, useState } from 'react';

let openDrawers = 0;

/** A drawer that slides out when it is closed. Forms here are removed from the page as soon as they are done,
 * so the closing motion runs on what is left behind. When one drawer replaces another, neither moves. */
export function SideDrawer(props: Omit<DrawerProps, 'isOpen' | 'ref' | 'className'>) {
  const ref = useRef<HTMLDialogElement>(null);
  const [isReplacing] = useState(() => openDrawers > 0);
  useLayoutEffect(() => {
    const drawer = ref.current!;
    const home = drawer.parentElement!;
    openDrawers++;
    return () => {
      // By then the page has settled: the drawer is gone, and any that replaces it is open.
      queueMicrotask(() => {
        openDrawers--;
        if (!drawer.isConnected && home.isConnected && openDrawers === 0) slideOut(drawer, home);
      });
    };
  }, []);
  return <Drawer {...props} ref={ref} isOpen className={isReplacing ? 'drawer-replacing' : undefined} />;
}

function slideOut(drawer: HTMLDialogElement, home: HTMLElement) {
  if (matchMedia('(prefers-reduced-motion: reduce)').matches) return;
  // Shown again as a popover, which nobody can reach and which does not block the page.
  drawer.removeAttribute('open');
  drawer.removeAttribute('aria-modal');
  drawer.classList.add('drawer-replacing');
  drawer.inert = true;
  drawer.popover = 'manual';
  home.append(drawer);
  drawer.showPopover();
  const timing: KeyframeAnimationOptions = { duration: 200, easing: 'cubic-bezier(0.32, 0.72, 0, 1)', fill: 'forwards' };
  drawer.animate({ opacity: [1, 0] }, { ...timing, pseudoElement: '::backdrop' });
  const remove = () => drawer.remove();
  drawer.animate({ transform: ['none', 'translateX(100%)'] }, timing).finished.then(remove, remove);
}
