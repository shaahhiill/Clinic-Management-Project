import { Button } from '@astryxdesign/core/Button';
import { EmptyState } from '@astryxdesign/core/EmptyState';
import { FileInput } from '@astryxdesign/core/FileInput';
import { VStack } from '@astryxdesign/core/Layout';
import { Link } from '@astryxdesign/core/Link';
import { pixel, Table } from '@astryxdesign/core/Table';
import { useQuery } from '@tanstack/react-query';
import { useState } from 'react';
import { api, call } from '../../api/client';
import { showWhen } from '../../app/dates';
import { EditDrawer, useSave } from '../../app/EditDrawer';
import { Part } from '../../app/Page';
import { useCan } from '../../app/session';
import { fieldStatus, Loaded } from '../../app/states';
import { forPatient, usePatientId } from './queries';

type Kind = 'clinical' | 'administrative';
const titles = { clinical: 'Clinical documents', administrative: 'Administrative documents' };

export function Documents() {
  const can = useCan();
  return (
    <VStack gap={8} maxWidth={920}>
      {can('ClinicalHistoryRead') && <DocumentList kind="clinical" canAdd={can('ClinicalHistoryWrite')} />}
      {can('AdminDocumentsRead') && <DocumentList kind="administrative" canAdd={can('AdminDocumentsWrite')} />}
    </VStack>
  );
}

function DocumentList({ kind, canAdd }: { kind: Kind; canAdd: boolean }) {
  const patientId = usePatientId();
  const [isAdding, setIsAdding] = useState(false);
  const documents = useQuery({
    queryKey: ['patient', patientId, 'documents', kind],
    queryFn: () => call(api.GET(`/api/patients/{patientId}/documents/${kind}`, forPatient(patientId))),
  });
  return (
    <Part title={titles[kind]} actions={canAdd && <Button label={`Add ${kind} document`} onClick={() => setIsAdding(true)} />}>
      <Loaded query={documents} rows={2}>
        {(list) => (
          <Table
            data={list}
            idKey="id"
            density="compact"
            aria-label={titles[kind]}
            emptyState={<EmptyState title="No documents" isCompact />}
            columns={[
              {
                key: 'fileName',
                header: 'File',
                renderCell: (d) => (
                  <Link href={`/api/patients/${patientId}/documents/${kind}/${d.id}`} download={d.fileName}>
                    {d.fileName}
                  </Link>
                ),
              },
              { key: 'size', header: 'Size', width: pixel(110), align: 'end', renderCell: (d) => `${Math.max(1, Math.round(d.size / 1024)).toLocaleString('en-GB')} KB` },
              { key: 'uploadedBy', header: 'Added', renderCell: (d) => `${d.uploadedBy}, ${showWhen(d.uploadedAt)}` },
            ]}
          />
        )}
      </Loaded>
      {isAdding && <AddDocument kind={kind} onClose={() => setIsAdding(false)} />}
    </Part>
  );
}

function AddDocument({ kind, onClose }: { kind: Kind; onClose: () => void }) {
  const patientId = usePatientId();
  const [file, setFile] = useState<File | null>(null);
  const save = useSave(
    () => {
      const form = new FormData();
      if (file) form.append('file', file);
      return call(
        api.POST(`/api/patients/{patientId}/documents/${kind}`, {
          ...forPatient(patientId),
          body: form as unknown as { file: string },
          bodySerializer: () => form,
        }),
      );
    },
    { refresh: ['patient'], message: 'Document added', onDone: onClose },
  );
  return (
    <EditDrawer title={`Add ${kind} document`} save={save} submitLabel="Add document" onClose={onClose}>
      <FileInput
        label="File"
        description="PDF, PNG or JPEG, up to 10 MB. Check that it belongs to this patient."
        accept=".pdf,.png,.jpg,.jpeg"
        maxSize={10 * 1024 * 1024}
        value={file}
        onChange={(f) => setFile(f as File | null)}
        status={fieldStatus(save.error, 'file') ?? (save.error && !file ? { type: 'error', message: 'Choose a file.' } : undefined)}
      />
    </EditDrawer>
  );
}
