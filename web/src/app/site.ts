import { useSession } from './session';
import { stored } from './stored';

const site = stored('clinic.site');

export const setSite = (id: string) => site.set(id);

/** The site being worked at. Undefined when this person has no site yet. */
export function useSite() {
  const { sites } = useSession();
  const saved = site.use();
  return sites.find((s) => s.id === saved) ?? sites[0];
}
