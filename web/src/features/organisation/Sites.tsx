import { Button } from '@astryxdesign/core/Button';
import { EmptyState } from '@astryxdesign/core/EmptyState';
import { HStack, VStack } from '@astryxdesign/core/Layout';
import { Selector } from '@astryxdesign/core/Selector';
import { Switch } from '@astryxdesign/core/Switch';
import { pixel, proportional, Table } from '@astryxdesign/core/Table';
import { Heading, Text } from '@astryxdesign/core/Text';
import { TextArea } from '@astryxdesign/core/TextArea';
import { TextInput } from '@astryxdesign/core/TextInput';
import { useState } from 'react';
import { api, call, type Schemas } from '../../api/client';
import { EditDrawer, useSave } from '../../app/EditDrawer';
import { Page } from '../../app/Page';
import { useCan } from '../../app/session';
import { fieldStatus, Loaded } from '../../app/states';
import { useSites } from './queries';

type Site = Schemas['SiteResponse'];
type Room = Schemas['RoomResponse'];
type Editing = { site?: Site } | { room?: Room; siteId: string };

export function Sites() {
  const sites = useSites();
  const canEdit = useCan()('OrganisationWrite');
  const [editing, setEditing] = useState<Editing>();
  const close = () => setEditing(undefined);

  return (
    <Page
      title="Sites and rooms"
      actions={canEdit && <Button label="Add site" variant="primary" onClick={() => setEditing({})} />}
    >
      <Loaded query={sites}>
        {(list) =>
          list.length === 0 ? (
            <EmptyState title="No sites yet" description={canEdit ? 'Add the first one to start building a rota.' : 'You have not been assigned to a site.'} />
          ) : (
            <VStack gap={8} maxWidth={900}>
              {list.map((site) => (
                <VStack key={site.id} gap={3} as="section" aria-label={site.name}>
                  <HStack gap={3} hAlign="between" vAlign="start" wrap="wrap">
                    <VStack gap={1}>
                      <Heading level={2}>{site.name}</Heading>
                      <Text color="secondary">
                        {site.address}. {site.phone}.{!site.isActive && ' Closed.'}
                      </Text>
                    </VStack>
                    {canEdit && (
                      <HStack gap={2}>
                        <Button label="Edit site" onClick={() => setEditing({ site })} />
                        <Button label="Add room" onClick={() => setEditing({ siteId: site.id })} />
                      </HStack>
                    )}
                  </HStack>
                  <Table
                    data={site.rooms}
                    idKey="id"
                    density="compact"
                    aria-label={`Rooms at ${site.name}`}
                    emptyState={<EmptyState title="No rooms yet" isCompact />}
                    columns={[
                      { key: 'name', header: 'Room', width: proportional(1, { minWidth: 90 }) },
                      { key: 'type', header: 'Type', width: proportional(1, { minWidth: 100 }) },
                      { key: 'isActive', header: 'Status', width: proportional(1, { minWidth: 80 }), renderCell: (r) => (r.isActive ? 'In use' : 'Not in use') },
                      ...(canEdit
                        ? [
                            {
                              key: 'edit',
                              header: 'Actions',
                              width: pixel(100),
                              renderCell: (room: Room) => (
                                <Button
                                  label={`Edit ${room.name}`}
                                  size="sm"
                                  variant="ghost"
                                  onClick={() => setEditing({ room, siteId: site.id })}
                                >
                                  Edit
                                </Button>
                              ),
                            },
                          ]
                        : []),
                    ]}
                  />
                </VStack>
              ))}
            </VStack>
          )
        }
      </Loaded>
      {editing && ('siteId' in editing ? <RoomForm {...editing} onClose={close} /> : <SiteForm {...editing} onClose={close} />)}
    </Page>
  );
}

function SiteForm({ site, onClose }: { site?: Site; onClose: () => void }) {
  const [name, setName] = useState(site?.name ?? '');
  const [address, setAddress] = useState(site?.address ?? '');
  const [phone, setPhone] = useState(site?.phone ?? '');
  const [isActive, setIsActive] = useState(site?.isActive ?? true);
  const body = { name, address, phone, isActive, version: site?.version ?? 0 };
  const save = useSave<unknown>(
    () => (site ? call(api.PUT('/api/sites/{id}', { params: { path: { id: site.id } }, body })) : call(api.POST('/api/sites', { body }))),
    { refresh: ['sites', 'session'], message: `${name} saved`, onDone: onClose },
  );
  return (
    <EditDrawer title={site ? `Edit ${site.name}` : 'Add site'} save={save} onClose={onClose}>
      <TextInput label="Name" value={name} onChange={setName} status={fieldStatus(save.error, 'name')} />
      <TextArea label="Address" value={address} onChange={setAddress} rows={3} status={fieldStatus(save.error, 'address')} />
      <TextInput label="Phone" type="tel" value={phone} onChange={setPhone} status={fieldStatus(save.error, 'phone')} />
      {site && (
        <Switch
          label="Open"
          description="A closed site keeps its records but cannot be chosen for new work."
          value={isActive}
          onChange={setIsActive}
        />
      )}
    </EditDrawer>
  );
}

const roomTypes = ['Consulting', 'Treatment', 'Other'] as const;

function RoomForm({ room, siteId, onClose }: { room?: Room; siteId: string; onClose: () => void }) {
  const [name, setName] = useState(room?.name ?? '');
  const [type, setType] = useState<Room['type']>(room?.type ?? 'Consulting');
  const [isActive, setIsActive] = useState(room?.isActive ?? true);
  const body = { name, type, isActive, version: room?.version ?? 0 };
  const save = useSave<unknown>(
    () =>
      room
        ? call(api.PUT('/api/rooms/{id}', { params: { path: { id: room.id } }, body }))
        : call(api.POST('/api/sites/{id}/rooms', { params: { path: { id: siteId } }, body })),
    { refresh: ['sites'], message: `${name} saved`, onDone: onClose },
  );
  return (
    <EditDrawer title={room ? `Edit ${room.name}` : 'Add room'} save={save} onClose={onClose}>
      <TextInput label="Name" value={name} onChange={setName} status={fieldStatus(save.error, 'name')} />
      <Selector label="Type" options={[...roomTypes]} value={type} onChange={(v) => setType(v as Room['type'])} />
      {room && <Switch label="In use" value={isActive} onChange={setIsActive} />}
    </EditDrawer>
  );
}
