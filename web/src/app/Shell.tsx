import { AppShell } from '@astryxdesign/core/AppShell';
import { DropdownMenu } from '@astryxdesign/core/DropdownMenu';
import { SideNav, SideNavItem, SideNavSection } from '@astryxdesign/core/SideNav';
import { TopNav, TopNavHeading } from '@astryxdesign/core/TopNav';
import { HomeIcon } from '@heroicons/react/24/outline';
import type { ComponentType, SVGProps } from 'react';
import { Outlet, useLocation } from 'react-router';
import { IdleWarning } from './IdleWarning';
import { signOut, useCan, useSession, type Permission } from './session';

type NavLink = { label: string; to: string; icon: ComponentType<SVGProps<SVGSVGElement>>; needs?: Permission };

const sections: { title: string; links: NavLink[] }[] = [
  { title: 'Work', links: [{ label: 'Home', to: '/', icon: HomeIcon }] },
];

export function Shell() {
  const { displayName } = useSession();
  const can = useCan();
  const { pathname } = useLocation();
  const isCurrent = (to: string) => (to === '/' ? pathname === '/' : pathname === to || pathname.startsWith(`${to}/`));

  return (
    <AppShell
      variant="section"
      topNav={
        <TopNav
          label="Clinic"
          heading={<TopNavHeading heading="Clinic" headingHref="/" />}
          endContent={
            <DropdownMenu
              button={{ label: displayName!, variant: 'ghost' }}
              alignment="end"
              items={[
                { label: 'My account', href: '/account' },
                { label: 'Sign out', onClick: () => void signOut() },
              ]}
            />
          }
        />
      }
      sideNav={
        <SideNav collapsible>
          {sections.map(({ title, links }) => {
            const allowed = links.filter((l) => !l.needs || can(l.needs));
            return (
              allowed.length > 0 && (
                <SideNavSection key={title} title={title}>
                  {allowed.map(({ label, to, icon }) => (
                    <SideNavItem key={to} label={label} href={to} icon={icon} isSelected={isCurrent(to)} />
                  ))}
                </SideNavSection>
              )
            );
          })}
        </SideNav>
      }
    >
      <Outlet key={pathname} />
      <IdleWarning />
    </AppShell>
  );
}
