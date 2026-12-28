import { Banner } from '@astryxdesign/core/Banner';
import { Button } from '@astryxdesign/core/Button';
import { EmptyState } from '@astryxdesign/core/EmptyState';
import { HStack, VStack } from '@astryxdesign/core/Layout';
import { NumberInput } from '@astryxdesign/core/NumberInput';
import { Selector } from '@astryxdesign/core/Selector';
import { Heading, Text } from '@astryxdesign/core/Text';
import { useState } from 'react';
import { useNavigate, useParams, useSearchParams } from 'react-router';
import { api, call, type Schemas } from '../../api/client';
import { useSave } from '../../app/EditDrawer';
import { useSite } from '../../app/site';
import { fieldStatus, Loaded, SaveError } from '../../app/states';
import { forPatient, usePatientId } from '../patients/queries';
import { useInvoice } from './Invoice';
import { showMoney, showVat, useServices } from './queries';

type Line = { key: number; serviceId?: string; quantity: number };

/** Prices and totals are worked out by the server, so this only collects what was provided. */
export function NewInvoice() {
  const patientId = usePatientId();
  const site = useSite();
  const appointmentId = useSearchParams()[0].get('visit');
  // Made once, so that pressing the button twice creates one draft.
  const [id] = useState(() => crypto.randomUUID());
  if (!site) return <EmptyState title="No site to invoice from" description="You have not been assigned to an open site." headingLevel={2} />;
  return (
    <Lines
      title={`New invoice, ${site.name}`}
      start={[]}
      back={`/patients/${patientId}/billing`}
      id={id}
      save={(lines) => call(api.POST('/api/patients/{patientId}/invoices', { ...forPatient(patientId), body: { id, siteId: site.id, appointmentId, lines } }))}
    />
  );
}

export function EditInvoice() {
  const id = useParams().invoiceId!;
  const patientId = usePatientId();
  return (
    <Loaded query={useInvoice(id)} rows={3}>
      {(d) => (
        <Lines
          title="Edit draft invoice"
          start={d.lines}
          back={`/patients/${patientId}/billing/${id}`}
          id={id}
          save={(lines) => call(api.PUT('/api/invoices/{id}', { params: { path: { id } }, body: { lines, version: d.version } }))}
        />
      )}
    </Loaded>
  );
}

type Props = { title: string; start: Schemas['LineRequest'][]; back: string; id: string; save: (lines: Schemas['LineRequest'][]) => Promise<unknown> };

function Lines({ title, start, back, id, save: send }: Props) {
  const patientId = usePatientId();
  const navigate = useNavigate();
  const services = useServices();
  const [lines, setLines] = useState<Line[]>(() => (start.length ? start.map((l, key) => ({ key, serviceId: l.serviceId, quantity: l.quantity })) : [{ key: 0, quantity: 1 }]));
  const change = (key: number, next: Partial<Line>) => setLines(lines.map((l) => (l.key === key ? { ...l, ...next } : l)));
  const isComplete = lines.every((l) => l.serviceId);
  const [wasTried, setWasTried] = useState(false);
  const save = useSave(() => send(lines.map((l) => ({ serviceId: l.serviceId!, quantity: l.quantity }))), {
    refresh: ['patient', 'invoices', 'invoice'],
    message: 'Draft saved',
    onDone: () => void navigate(`/patients/${patientId}/billing/${id}`, { replace: true }),
  });
  return (
    <form
      noValidate
      onSubmit={(e) => {
        e.preventDefault();
        setWasTried(true);
        if (isComplete && !save.isPending) save.mutate();
      }}
    >
      <VStack gap={5} maxWidth={720}>
        <Heading level={2}>{title}</Heading>
        <Loaded query={services} rows={3}>
          {(list) => {
            const offered = list.filter((s) => s.isActive);
            if (offered.length === 0) return <Banner status="info" title="The price list is empty" description="Add services and prices first." endContent={<Button label="Services and prices" href="/services" />} />;
            return (
              <>
                {lines.map((line, i) => {
                  const suffix = lines.length > 1 ? ` ${i + 1}` : '';
                  return (
                    <HStack key={line.key} gap={3} vAlign="start" wrap="wrap">
                      <Selector
                        label={`Service${suffix}`}
                        options={offered.map((s) => ({ value: s.id, label: `${s.name}, ${showMoney(s.price)}${s.vatPercent ? ` plus ${showVat(s.vatPercent)} VAT` : ''}` }))}
                        value={offered.some((s) => s.id === line.serviceId) ? line.serviceId : undefined}
                        onChange={(serviceId) => change(line.key, { serviceId })}
                        hasSearch
                        width="min(100%, 420px)"
                        status={wasTried && !line.serviceId ? { type: 'error', message: 'Choose a service.' } : undefined}
                      />
                      <NumberInput label={`Quantity${suffix}`} isIntegerOnly min={1} max={999} width={110} value={line.quantity} onChange={(quantity) => change(line.key, { quantity })} status={fieldStatus(save.error, `lines[${i}].quantity`)} />
                      {lines.length > 1 && (
                        <Button label={`Remove service ${i + 1}`} variant="ghost" style={{ alignSelf: 'end', flexShrink: 0 }} onClick={() => setLines(lines.filter((l) => l.key !== line.key))}>
                          Remove
                        </Button>
                      )}
                    </HStack>
                  );
                })}
                <Button label="Add another service" style={{ alignSelf: 'start' }} onClick={() => setLines([...lines, { key: Math.max(...lines.map((l) => l.key)) + 1, quantity: 1 }])} />
              </>
            );
          }}
        </Loaded>
        <SaveError error={save.error} />
        <Text type="supporting">You will see the total before anything is issued.</Text>
        <HStack gap={2}>
          <Button type="submit" variant="primary" label="Save draft" isLoading={save.isPending} />
          <Button label="Go back" href={back} />
        </HStack>
      </VStack>
    </form>
  );
}
