import { AppShell } from '@astryxdesign/core/AppShell';
import { Banner } from '@astryxdesign/core/Banner';
import { DropdownMenu } from '@astryxdesign/core/DropdownMenu';
import { useMediaQuery } from '@astryxdesign/core/hooks';
import { Icon } from '@astryxdesign/core/Icon';
import { Selector } from '@astryxdesign/core/Selector';
import { SideNav, SideNavItem, SideNavSection } from '@astryxdesign/core/SideNav';
import { TopNav, TopNavHeading } from '@astryxdesign/core/TopNav';
import { ClipboardDocumentListIcon, Cog6ToothIcon, ArchiveBoxIcon, BanknotesIcon, BeakerIcon, EnvelopeIcon, FlagIcon, BuildingOffice2Icon, ChartBarIcon, CalendarIcon, ClockIcon, ShieldExclamationIcon, TagIcon, UserGroupIcon, CalendarDaysIcon, HomeIcon, UserCircleIcon, UsersIcon } from '@heroicons/react/24/outline';
import { useMemo, type ComponentType, type SVGProps } from 'react';
import { Outlet, useLocation } from 'react-router';
import { Logo } from './Logo';
import { PRODUCT } from './product';
import { IdleWarning } from './IdleWarning';
import { Search } from './Search';
import { ThemeToggle } from './ThemeToggle';
import { setSite, useSite } from './site';
import { reportPermissions, signOut, useCan, useSession, type Permission } from './session';

type NavLink = { label: string; to: string; icon: ComponentType<SVGProps<SVGSVGElement>>; needs?: Permission | Permission[] };

const sections: { title: string; links: NavLink[] }[] = [
  {
    title: 'Your record',
    links: [
      { label: 'Home', to: '/', icon: HomeIcon, needs: 'PortalView' },
      { label: 'Appointments', to: '/my/appointments', icon: CalendarIcon, needs: 'PortalView' },
      { label: 'Medicines', to: '/my/medicines', icon: ArchiveBoxIcon, needs: 'PortalView' },
      { label: 'Test results', to: '/my/results', icon: BeakerIcon, needs: 'PortalView' },
      { label: 'Invoices', to: '/my/invoices', icon: BanknotesIcon, needs: 'PortalView' },
      { label: 'Your details', to: '/my/details', icon: UserGroupIcon, needs: 'PortalView' },
    ],
  },
  {
    title: 'Work',
    links: [
      // Every member of staff has this one. Patients have their own link above.
      { label: 'Home', to: '/', icon: HomeIcon, needs: 'DemographicsRead' },
      { label: 'Appointments', to: '/appointments', icon: CalendarIcon, needs: 'AppointmentsRead' },
      { label: 'Waiting queue', to: '/queue', icon: ClockIcon, needs: 'AppointmentsRead' },
      { label: 'Patients', to: '/patients', icon: UserGroupIcon, needs: 'DemographicsRead' },
      { label: 'Lab tests', to: '/labs', icon: BeakerIcon, needs: 'LabsRead' },
      { label: 'Stock', to: '/stock', icon: ArchiveBoxIcon, needs: 'StockRead' },
      { label: 'Follow-ups', to: '/follow-ups', icon: FlagIcon, needs: 'FollowUpDatesRead' },
      { label: 'Messages', to: '/messages', icon: EnvelopeIcon, needs: 'MessagesRead' },
      { label: 'Reports', to: '/reports', icon: ChartBarIcon, needs: reportPermissions },
    ],
  },
  {
    title: 'Billing',
    links: [
      { label: 'Invoices', to: '/invoices', icon: BanknotesIcon, needs: 'InvoicesRead' },
      { label: 'Services and prices', to: '/services', icon: TagIcon, needs: 'ServicesWrite' },
    ],
  },
  {
    title: 'Organisation',
    links: [
      { label: 'Rota', to: '/rota', icon: CalendarDaysIcon, needs: 'OrganisationRead' },
      { label: 'Staff', to: '/staff', icon: UsersIcon, needs: 'OrganisationRead' },
      { label: 'Sites and rooms', to: '/sites', icon: BuildingOffice2Icon, needs: 'OrganisationRead' },
    ],
  },
  {
    title: 'Oversight',
    links: [
      { label: 'Emergency access', to: '/emergency-access', icon: ShieldExclamationIcon, needs: 'EmergencyAccessReview' },
      { label: 'Audit log', to: '/audit', icon: ClipboardDocumentListIcon, needs: 'AuditRead' },
      { label: 'Settings', to: '/settings', icon: Cog6ToothIcon, needs: 'SettingsManage' },
    ],
  },
];

export function Shell() {
  const { displayName, sites, organisationName, isDemo } = useSession();
  const site = useSite();
  const can = useCan();
  const { pathname } = useLocation();
  const isNarrow = useMediaQuery('(max-width: 640px)');
  const allowed = useMemo(() => sections.map((s) => ({ ...s, links: s.links.filter((l) => !l.needs || [l.needs].flat().some(can)) })).filter((s) => s.links.length > 0), [can]);
  const pages = useMemo(() => allowed.flatMap((s) => s.links), [allowed]);
  const isCurrent = (to: string) => (to === '/' ? pathname === '/' : pathname === to || pathname.startsWith(`${to}/`));

  return (
    <AppShell
      variant="section"
      banner={isDemo && <Banner status="info" container="section" title="Demo: nothing you do is saved" description="Every person and result here is invented." />}
      topNav={
        <TopNav
          label={PRODUCT}
          heading={<TopNavHeading logo={<Logo size={24} />} heading={organisationName} headingHref="/" />}
          endContent={
            <>
              <Search pages={pages} />
              {sites.length > 1 && (
                <Selector
                  label="Site"
                  isLabelHidden
                  variant="ghost"
                  options={sites.map((s) => ({ value: s.id, label: s.name }))}
                  value={site!.id}
                  onChange={setSite}
                />
              )}
              <ThemeToggle />
              <DropdownMenu
                button={{ label: displayName!, variant: 'ghost', isIconOnly: isNarrow, icon: isNarrow && <Icon icon={UserCircleIcon} /> }}
                alignment="end"
                items={[
                  { label: 'My account', href: '/account' },
                  { label: 'Sign out', onClick: () => void signOut() },
                ]}
              />
            </>
          }
        />
      }
      sideNav={
        <SideNav collapsible>
          {allowed.map(({ title, links }) => (
            <SideNavSection key={title} title={title}>
              {links.map(({ label, to, icon }) => (
                <SideNavItem key={to} label={label} href={to} icon={icon} isSelected={isCurrent(to)} />
              ))}
            </SideNavSection>
          ))}
        </SideNav>
      }
    >
      <Outlet />
      <IdleWarning />
    </AppShell>
  );
}
