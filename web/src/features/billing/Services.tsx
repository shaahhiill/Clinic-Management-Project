import { Button } from '@astryxdesign/core/Button';
import { EmptyState } from '@astryxdesign/core/EmptyState';
import { VStack } from '@astryxdesign/core/Layout';
import { NumberInput } from '@astryxdesign/core/NumberInput';
import { Selector } from '@astryxdesign/core/Selector';
import { Switch } from '@astryxdesign/core/Switch';
import { pixel, proportional, Table } from '@astryxdesign/core/Table';
import { Text } from '@astryxdesign/core/Text';
import { TextInput } from '@astryxdesign/core/TextInput';
import { useState } from 'react';
import { api, call, type Schemas } from '../../api/client';
import { EditDrawer, useSave } from '../../app/EditDrawer';
import { Page } from '../../app/Page';
import { fieldStatus, Loaded } from '../../app/states';
import { showMoney, showVat, useServices } from './queries';

type Service = Schemas['ServiceResponse'];

export function Services() {
  const services = useServices();
  const [editing, setEditing] = useState<{ service?: Service }>();
  return (
    <Page title="Services and prices" actions={<Button label="Add service" variant="primary" onClick={() => setEditing({})} />}>
      <VStack gap={3} maxWidth={900}>
        <Text>Prices do not include VAT. Changing one never alters an invoice that has been issued.</Text>
        <Loaded query={services}>
          {(list) => (
            <Table
              data={list}
              idKey="id"
              density="compact"
              aria-label="Services"
              emptyState={<EmptyState title="No services yet" description="Add what the clinic charges for." isCompact headingLevel={2} />}
              columns={[
                { key: 'code', header: 'Code', width: pixel(100) },
                { key: 'name', header: 'Service', width: proportional(1, { minWidth: 160 }) },
                { key: 'price', header: 'Price', align: 'end', width: pixel(110), renderCell: (s) => showMoney(s.price) },
                { key: 'vatPercent', header: 'VAT', align: 'end', width: pixel(90), renderCell: (s) => showVat(s.vatPercent) },
                { key: 'isActive', header: 'Status', width: pixel(120), renderCell: (s) => (s.isActive ? 'Offered' : 'Not offered') },
                {
                  key: 'edit',
                  header: 'Actions',
                  width: pixel(100),
                  renderCell: (service) => (
                    <Button label={`Edit ${service.name}`} size="sm" variant="ghost" onClick={() => setEditing({ service })}>
                      Edit
                    </Button>
                  ),
                },
              ]}
            />
          )}
        </Loaded>
      </VStack>
      {editing && <ServiceForm {...editing} onClose={() => setEditing(undefined)} />}
    </Page>
  );
}

const rates = [
  { value: 'exempt', label: 'Exempt' },
  { value: '0', label: '0%' },
  { value: '5', label: '5%' },
  { value: '20', label: '20%' },
];

function ServiceForm({ service, onClose }: { service?: Service; onClose: () => void }) {
  const [code, setCode] = useState(service?.code ?? '');
  const [name, setName] = useState(service?.name ?? '');
  const [price, setPrice] = useState<number | null>(service?.price ?? null);
  // Not chosen for them: whether a service is exempt is the clinic's decision.
  const [vat, setVat] = useState(service ? String(service.vatPercent ?? 'exempt') : undefined);
  const [isActive, setIsActive] = useState(service?.isActive ?? true);
  const [wasTried, setWasTried] = useState(false);
  const save = useSave<unknown>(
    () => {
      setWasTried(true);
      if (price === null || !vat) throw new Error('Enter a price and choose a VAT rate.');
      const body = { code, name, price, vatPercent: vat === 'exempt' ? null : Number(vat), isActive, version: service?.version ?? 0 };
      return service ? call(api.PUT('/api/services/{id}', { params: { path: { id: service.id } }, body })) : call(api.POST('/api/services', { body }));
    },
    { refresh: ['services'], message: `${name} saved`, onDone: onClose },
  );
  const missing = (isMissing: boolean, message: string) => (wasTried && isMissing ? ({ type: 'error', message } as const) : undefined);
  return (
    <EditDrawer title={service ? 'Edit service' : 'Add service'} save={save} onClose={onClose}>
      <TextInput label="Code" description="Short and unique, such as CONS" value={code} onChange={setCode} status={fieldStatus(save.error, 'code')} autoComplete="off" />
      <TextInput label="Name" description="Printed on invoices" value={name} onChange={setName} status={fieldStatus(save.error, 'name')} autoComplete="off" />
      <NumberInput label="Price" description="Without VAT" units="GBP" step={null} isWheelEnabled={false} min={0} value={price} onChange={setPrice} status={fieldStatus(save.error, 'price') ?? missing(price === null, 'Enter a price.')} />
      <Selector label="VAT" options={rates.some((r) => r.value === vat) || !vat ? rates : [...rates, { value: vat, label: `${vat}%` }]} value={vat} onChange={setVat} status={fieldStatus(save.error, 'vatPercent') ?? missing(!vat, 'Choose a VAT rate.')} />
      {service && <Switch label="Offered" description="Turn off to stop it being added to new invoices." value={isActive} onChange={setIsActive} />}
    </EditDrawer>
  );
}
