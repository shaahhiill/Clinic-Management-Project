import { HStack, VStack } from '@astryxdesign/core/Layout';
import { Icon } from '@astryxdesign/core/Icon';
import { Heading, Text } from '@astryxdesign/core/Text';
import { Token } from '@astryxdesign/core/Token';
import { ExclamationTriangleIcon } from '@heroicons/react/24/solid';
import type { Schemas } from '../../api/client';
import { showDate } from '../../app/dates';

type Patient = Schemas['PatientBanner'];

const sexWords = { Female: 'Female', Male: 'Male', Indeterminate: 'Indeterminate', NotKnown: 'Sex not known' } as const;

/** Who this is and what could harm them. Stays in view on every patient screen. */
export function PatientBanner({ patient: p }: { patient: Patient }) {
  return (
    <VStack
      as="section"
      aria-label="Patient"
      gap={2}
      paddingInline={5}
      paddingBlock={3}
      style={{
        position: 'sticky',
        top: 0,
        zIndex: 1,
        background: 'var(--color-background-surface)',
        borderBlockEnd: '1px solid var(--color-border-emphasized)',
      }}
    >
      <HStack gap={5} vAlign="center" wrap="wrap" style={{ rowGap: 'var(--spacing-1)' }}>
        <Heading level={1} type={undefined}>
          {p.lastName.toUpperCase()}, {p.firstName}
        </Heading>
        <Fact label="Born">
          {showDate(p.dateOfBirth)} ({p.age})
        </Fact>
        <Text>{sexWords[p.sex]}</Text>
        <Fact label="Clinic ID">{p.clinicId}</Fact>
        <Fact label="NHS">{p.nhsNumber ? p.nhsNumber.replace(/(\d{3})(\d{3})(\d{4})/, '$1 $2 $3') : 'not recorded'}</Fact>
        {!p.isActive && <Token label="Inactive patient" color="gray" />}
      </HStack>
      <Allergies patient={p} />
      {p.emergencyAccessUntil && (
        <Text>
          <Text weight="semibold">Emergency access</Text> until{' '}
          {new Date(p.emergencyAccessUntil).toLocaleTimeString('en-GB', { hour: '2-digit', minute: '2-digit', timeZone: 'Europe/London' })}. Everything you open is
          reviewed by an administrator.
        </Text>
      )}
    </VStack>
  );
}

const Fact = ({ label, children }: { label: string; children: React.ReactNode }) => (
  <Text hasTabularNumbers>
    <Text color="secondary">{label}</Text> {children}
  </Text>
);

function Allergies({ patient: { allergyStatus, allergies } }: { patient: Patient }) {
  if (allergyStatus === 'NoneKnown') return <Text>No known allergies</Text>;
  if (allergyStatus === 'NotRecorded')
    return (
      <HStack>
        <Token color="yellow" icon={<Icon icon={ExclamationTriangleIcon} size="xsm" />} label="Allergy status not recorded" />
      </HStack>
    );
  return (
    <HStack gap={2} vAlign="center" wrap="wrap" as="ul" aria-label="Allergies" style={{ listStyle: 'none', margin: 0, padding: 0 }}>
      <Text weight="semibold" as="span" aria-hidden>
        Allergies
      </Text>
      {allergies.map((a) => (
        <li key={a.id}>
          <Token
            color={a.severity === 'Severe' ? 'red' : 'yellow'}
            icon={<Icon icon={ExclamationTriangleIcon} size="xsm" />}
            label={`${a.substance}: ${a.reaction.toLowerCase()} (${a.severity.toLowerCase()})`}
          />
        </li>
      ))}
    </HStack>
  );
}
