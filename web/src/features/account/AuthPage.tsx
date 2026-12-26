import { Card } from '@astryxdesign/core/Card';
import { Center } from '@astryxdesign/core/Center';
import { VStack } from '@astryxdesign/core/Layout';
import { Heading, Text } from '@astryxdesign/core/Text';
import type { ReactNode } from 'react';

/** The frame of the screens shown before someone is signed in. */
export function AuthPage({ title, intro, children }: { title: string; intro?: string; children: ReactNode }) {
  return (
    <Center minHeight="100dvh" padding={4} role="main" style={{ background: 'var(--color-background-body)' }}>
      <title>{`${title} · Clinic`}</title>
      <Card width="100%" maxWidth={420} padding={6}>
        <VStack gap={5}>
          <VStack gap={1}>
            <Heading level={1}>{title}</Heading>
            {intro && <Text color="secondary">{intro}</Text>}
          </VStack>
          {children}
        </VStack>
      </Card>
    </Center>
  );
}
