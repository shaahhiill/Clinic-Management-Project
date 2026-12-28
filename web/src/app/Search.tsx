import { Button } from '@astryxdesign/core/Button';
import { CommandPalette, CommandPaletteInput } from '@astryxdesign/core/CommandPalette';
import { useHotkeys, useMediaQuery } from '@astryxdesign/core/hooks';
import { Icon } from '@astryxdesign/core/Icon';
import { VStack } from '@astryxdesign/core/Layout';
import { Text } from '@astryxdesign/core/Text';
import type { SearchableItem } from '@astryxdesign/core/Typeahead';
import { MagnifyingGlassIcon } from '@heroicons/react/24/outline';
import { useMemo, useRef, useState } from 'react';
import { useNavigate } from 'react-router';
import { api, call } from '../api/client';
import { showPatients } from '../features/patients/PatientSearch';
import { showDate } from './dates';
import { useCan } from './session';

type Item = SearchableItem<{ group: string; detail?: string }> & { to: string; before?: () => void };

const pause = (ms: number) => new Promise((done) => setTimeout(done, ms));

/** Ctrl or Cmd+K. It finds only pages this person may open and the patients that the Patients page would show them. */
export function Search({ pages }: { pages: { label: string; to: string }[] }) {
  const navigate = useNavigate();
  const can = useCan();
  const [isOpen, setIsOpen] = useState(false);
  const isNarrow = useMediaQuery('(max-width: 640px)');
  useHotkeys([{ keys: 'mod+k', onPress: () => setIsOpen(true), allowInInputs: true }]);

  // The palette hands back only an ID, so what it stands for is kept here.
  const [shown] = useState(() => new Map<string, Item>());
  const latest = useRef('');
  const source = useMemo(() => {
    const remember = (items: Item[]) => {
      items.forEach((i) => shown.set(i.id, i));
      return items;
    };
    const places: Item[] = [
      ...(can('DemographicsWrite') ? [{ label: 'Register patient', to: '/patients/new' }] : []),
      ...pages,
      { label: 'My account', to: '/account' },
    ].map((p) => ({ id: p.to, ...p, auxiliaryData: { group: 'Go to' } }));
    return {
      bootstrap: () => remember(places),
      async search(query: string): Promise<Item[]> {
        const text = query.trim();
        latest.current = text;
        const found = places.filter((p) => p.label.toLowerCase().includes(text.toLowerCase()));
        if (text.length < 2 || !can('DemographicsRead')) return found;
        // Every search for a patient is logged, so it waits until the typing stops.
        await pause(250);
        if (latest.current !== text) return found;
        const { items } = await call(api.POST('/api/patients/search', { body: { text, page: 1 } })).catch(() => ({ items: [] }));
        return remember([
          ...items.slice(0, 8).map((p) => ({
            id: p.id,
            label: `${p.lastName}, ${p.firstName}`,
            auxiliaryData: { group: 'Patients', detail: `Born ${showDate(p.dateOfBirth)}, ${p.clinicId}${p.canOpen ? '' : '. Not in your care'}` },
            // Someone else's patient cannot be opened. The Patients page is where access is requested.
            ...(p.canOpen ? { to: `/patients/${p.id}` } : { to: '/patients', before: () => showPatients(p.clinicId) }),
          })),
          ...found,
        ]);
      },
    };
  }, [pages, can, shown]);

  return (
    <>
      <Button label="Search" isIconOnly={isNarrow} variant="ghost" icon={<Icon icon={MagnifyingGlassIcon} size="sm" />} tooltip="Ctrl or Cmd and K" onClick={() => setIsOpen(true)} />
      <CommandPalette
        isOpen={isOpen}
        onOpenChange={setIsOpen}
        label="Search"
        // Opened from the keyboard all day, so it is simply there.
        style={{ animation: 'none' }}
        searchSource={source}
        input={<CommandPaletteInput placeholder={can('DemographicsRead') ? 'Patient or page' : 'Page'} />}
        emptySearchText={can('DemographicsRead') ? 'Nothing found. For a patient, try their date of birth or clinic ID.' : 'Nothing found'}
        renderItem={(item) => (
          <VStack>
            <Text>{item.label}</Text>
            {item.auxiliaryData?.detail && <Text type="supporting">{item.auxiliaryData.detail}</Text>}
          </VStack>
        )}
        value=""
        onValueChange={(id) => {
          const item = shown.get(id);
          setIsOpen(false);
          if (!item) return;
          item.before?.();
          void navigate(item.to);
        }}
      />
    </>
  );
}
