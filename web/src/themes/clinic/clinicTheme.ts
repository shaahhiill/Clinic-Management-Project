import { defineTheme } from '@astryxdesign/core/theme';
import { neutralTheme } from '@astryxdesign/theme-neutral';

/** Neutral with one blue-green accent, tighter corners, and control borders that reach 3:1 contrast.
 * Values and measured contrast are in Docs/Design.md. */
export const clinicTheme = defineTheme({
  name: 'clinic',
  extends: neutralTheme,
  tokens: {
    '--color-accent': ['#0f6a73', '#7ccad1'],
    '--color-accent-muted': ['#0f6a731a', '#7ccad129'],
    '--color-on-accent': ['#ffffff', '#08272b'],
    '--color-text-accent': ['#0f6a73', '#7ccad1'],
    '--color-icon-accent': ['#0f6a73', '#7ccad1'],
    '--color-border-control': ['#767c7e', '#8b9193'],
    // Information stays quiet. Red and amber keep their strength for clinical status.
    '--color-info-muted': ['#e4eef2', '#7ccad11f'],
    '--color-on-info-muted': ['#17434d', '#b5e2e6'],
    '--radius-inner': '0.25rem',
    '--radius-element': '0.375rem',
    '--radius-container': '0.5rem',
    '--radius-page': '0.75rem',
  },
});
