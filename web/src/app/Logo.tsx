import { HStack } from '@astryxdesign/core/Layout';
import { Text } from '@astryxdesign/core/Text';
import { PRODUCT } from './product';

/** Two loops of thread woven over and under each other. Together they make a medical cross. The gaps are where one passes under.
 * The same drawing is in public/favicon.svg. */
export const Logo = ({ size = 28 }: { size?: number }) => (
  <svg viewBox="0 0 64 64" width={size} height={size} fill="none" strokeWidth={6} aria-hidden style={{ flexShrink: 0, display: 'block' }}>
    <path d="M22 27.5V48a10 10 0 0 0 20 0v-.5M42 36.5V16a10 10 0 0 0-20 0v.5" stroke="var(--color-accent)" />
    <path d="M47.5 22H48a10 10 0 0 1 0 20H27.5M16.5 42H16a10 10 0 0 1 0-20h20.5" stroke="var(--color-text-primary)" />
  </svg>
);

export const Brand = () => (
  <HStack gap={2} vAlign="center">
    <Logo />
    <Text weight="semibold" size="lg">
      {PRODUCT}
    </Text>
  </HStack>
);
