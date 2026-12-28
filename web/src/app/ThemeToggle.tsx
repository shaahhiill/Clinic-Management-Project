import { Icon } from '@astryxdesign/core/Icon';
import { IconButton } from '@astryxdesign/core/IconButton';
import { MoonIcon, SunIcon } from '@heroicons/react/24/outline';
import { setDark, useIsDark } from './theme';

export function ThemeToggle() {
  const isDark = useIsDark();
  const label = isDark ? 'Use light colours' : 'Use dark colours';
  return <IconButton label={label} tooltip={label} variant="ghost" icon={<Icon icon={isDark ? SunIcon : MoonIcon} />} onClick={() => setDark(!isDark)} />;
}
