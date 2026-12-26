import { HStack, VStack } from '@astryxdesign/core/Layout';
import { Heading } from '@astryxdesign/core/Text';
import { useEffect, useRef, type ReactNode } from 'react';

type Props = { title: string; actions?: ReactNode; children: ReactNode };

/** The frame of every screen: title, main action, content. Focus moves to the title when the screen opens,
 * so keyboard and screen reader users start in the right place. */
export function Page({ title, actions, children }: Props) {
  const heading = useRef<HTMLHeadingElement>(null);
  useEffect(() => heading.current?.focus(), []);
  return (
    <VStack gap={5} padding={5}>
      <title>{`${title} · Clinic`}</title>
      <HStack gap={3} hAlign="between" vAlign="center" wrap="wrap">
        <Heading level={1} ref={heading} tabIndex={-1} style={{ outline: 'none' }}>
          {title}
        </Heading>
        {actions}
      </HStack>
      {children}
    </VStack>
  );
}
