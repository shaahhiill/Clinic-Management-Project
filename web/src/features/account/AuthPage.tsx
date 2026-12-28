import { Card } from '@astryxdesign/core/Card';
import { Icon } from '@astryxdesign/core/Icon';
import { Center } from '@astryxdesign/core/Center';
import { HStack, VStack } from '@astryxdesign/core/Layout';
import { Heading, Text } from '@astryxdesign/core/Text';
import { ShieldCheckIcon } from '@heroicons/react/24/outline';
import type { ReactNode } from 'react';
import { Brand, Logo } from '../../app/Logo';
import { PRODUCT } from '../../app/product';
import { useSessionQuery } from '../../app/session';
import { ThemeToggle } from '../../app/ThemeToggle';
import './auth.css';

type Props = {
  title: string;
  intro?: string;
  /** Said quietly below the form. */
  note?: string;
  children: ReactNode;
};

/** The frame of the screens shown before someone is signed in. */
export function AuthPage({ title, intro, note, children }: Props) {
  const organisation = useSessionQuery().data?.organisationName;
  return (
    <VStack minHeight="100dvh" className="auth">
      <title>{`${title} · ${PRODUCT}`}</title>
      <HStack as="header" hAlign="between" vAlign="center" padding={4}>
        <Brand />
        <ThemeToggle />
      </HStack>
      <Center role="main" padding={4} style={{ flex: 1 }}>
        <Card width="100%" maxWidth={580} padding={0} elevation="high" className="auth-card">
          <VStack gap={6}>
            <VStack gap={3} hAlign="center">
              <Logo size={104} />
              <Heading level={1} justify="center">
                {title}
              </Heading>
              {organisation && organisation !== PRODUCT && <Text color="secondary">{organisation}</Text>}
              {intro && (
                <Text color="secondary" justify="center">
                  {intro}
                </Text>
              )}
            </VStack>
            {children}
            {note && (
              <HStack gap={3}>
                <Icon icon={ShieldCheckIcon} color="accent" size="lg" />
                <Text type="supporting">{note}</Text>
              </HStack>
            )}
          </VStack>
        </Card>
      </Center>
    </VStack>
  );
}
