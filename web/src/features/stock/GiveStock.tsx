import { VStack } from '@astryxdesign/core/Layout';
import { NumberInput } from '@astryxdesign/core/NumberInput';
import { RadioList, RadioListItem } from '@astryxdesign/core/RadioList';
import { Text } from '@astryxdesign/core/Text';
import { useQuery } from '@tanstack/react-query';
import { useState } from 'react';
import { api, call } from '../../api/client';
import { showDate } from '../../app/dates';
import { EditDrawer, useSave } from '../../app/EditDrawer';
import { useSite } from '../../app/site';
import { fieldStatus, Loaded } from '../../app/states';

/** Gives a patient what a doctor prescribed, from the clinic's own stock. One batch at a time, so that the record names the batch. */
export function GiveStock({ patientId, prescriptionId, onClose }: { patientId: string; prescriptionId: string; onClose: () => void }) {
  const site = useSite();
  const [id] = useState(() => crypto.randomUUID());
  const [chosen, setChosen] = useState<string>();
  const [quantity, setQuantity] = useState<number | null>(null);
  const at = { patientId, id: prescriptionId };
  const options = useQuery({
    queryKey: ['patient', patientId, 'prescriptions', prescriptionId, 'stock', site?.id],
    queryFn: () => call(api.GET('/api/patients/{patientId}/prescriptions/{id}/stock', { params: { path: at, query: { siteId: site!.id } } })),
    enabled: !!site,
    staleTime: 0,
  });
  // The one that expires soonest, unless the person chooses another.
  const batchId = chosen ?? options.data?.flatMap((o) => o.batches)[0]?.id;
  const choose = (batch: string) => {
    setChosen(batch);
    // A number typed for one medicine must not be kept for another.
    setQuantity(null);
  };
  const unit = options.data?.find((o) => o.batches.some((b) => b.id === batchId))?.unit;
  const save = useSave(() => call(api.POST('/api/patients/{patientId}/prescriptions/{id}/stock', { params: { path: at }, body: { id, batchId: batchId!, quantity: quantity! } })), {
    refresh: ['patient', 'stock'],
    message: 'Recorded as given',
    onDone: onClose,
  });
  if (!site) return null;
  return (
    <EditDrawer title="Give from stock" save={save} submitLabel="Record as given" onClose={onClose}>
      <Text>From {site.name}. Check the name, strength, batch and expiry date on the pack against this screen.</Text>
      <Loaded query={options} rows={3}>
        {(list) => (
          <VStack gap={5}>
            {list.map((o) => (
              <VStack key={o.medicine} gap={2}>
                {o.batches.length === 0 ? (
                  <Text>
                    <Text weight="semibold">{o.medicine}</Text>: none in stock here.
                  </Text>
                ) : (
                  <RadioList label={o.medicine} description={`Prescribed: ${o.prescribed}. Given from stock so far: ${o.issuedBefore} ${o.unit}.`} value={batchId ?? ''} onChange={choose}>
                    {o.batches.map((b) => (
                      <RadioListItem key={b.id} value={b.id} label={`Batch ${b.number}, use by ${showDate(b.expiresOn)}`} description={`${b.quantity} ${o.unit} left${b.isExpiringSoon ? '. Expires soon' : ''}`} />
                    ))}
                  </RadioList>
                )}
              </VStack>
            ))}
            {batchId && (
              <NumberInput
                label="How many"
                units={unit}
                isIntegerOnly
                min={1}
                value={quantity}
                onChange={setQuantity}
                status={fieldStatus(save.error, 'quantity') ?? (save.error && quantity === null ? { type: 'error', message: 'Enter how many.' } : undefined)}
              />
            )}
          </VStack>
        )}
      </Loaded>
    </EditDrawer>
  );
}
