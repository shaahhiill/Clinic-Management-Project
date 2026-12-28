import { Banner } from '@astryxdesign/core/Banner';
import { Button } from '@astryxdesign/core/Button';
import { DateInput } from '@astryxdesign/core/DateInput';
import { EmptyState } from '@astryxdesign/core/EmptyState';
import { HStack, VStack } from '@astryxdesign/core/Layout';
import { Selector } from '@astryxdesign/core/Selector';
import { pixel, proportional, Table } from '@astryxdesign/core/Table';
import { Text } from '@astryxdesign/core/Text';
import { keepPreviousData, useQuery } from '@tanstack/react-query';
import { useEffect, useState } from 'react';
import { useNavigate, useParams, useSearchParams } from 'react-router';
import { api, ApiError, call, type Schemas } from '../../api/client';
import { addDays, today, type ISODate } from '../../app/dates';
import { EditDrawer, useSave } from '../../app/EditDrawer';
import { Page } from '../../app/Page';
import { setSite, useSite } from '../../app/site';
import { fieldStatus, Loaded } from '../../app/states';

type Report = Schemas['ReportListItem'];
/** Every report has the same addresses under its own name, so one stands for all of them here. */
const pathOf = (slug: string) => `/api/reports/${slug}` as '/api/reports/income';

const isDate = (text: string | null): text is ISODate => !!text && /^\d{4}-\d\d-\d\d$/.test(text);

export function Reports() {
  const site = useSite();
  const { slug } = useParams();
  const [params, setParams] = useSearchParams();
  const reports = useQuery({ queryKey: ['reports'], queryFn: () => call(api.GET('/api/reports')), staleTime: Infinity });

  // A link from a colleague names its site. After that the choice at the top of the page decides.
  const linked = params.get('site');
  useEffect(() => {
    if (!linked) return;
    setSite(linked);
    setParams((p) => { p.delete('site'); return p; }, { replace: true });
  }, [linked, setParams]);

  if (!site)
    return (
      <Page title="Reports">
        <EmptyState title="No site to show" description="You have not been assigned to an open site." headingLevel={2} />
      </Page>
    );
  return (
    <Page title={`Reports, ${site.name}`}>
      <Loaded query={reports} rows={3}>
        {(all) => {
          const report = slug ? all.find((r) => r.slug === slug) : all[0];
          return report ? (
            <Body key={report.slug} siteId={site.id} report={report} all={all} />
          ) : (
            <EmptyState title="No such report" description="The link may be wrong, or your role may not include it." headingLevel={2} actions={<Button label="See your reports" href="/reports" />} />
          );
        }}
      </Loaded>
    </Page>
  );
}

function Body({ siteId, report, all }: { siteId: string; report: Report; all: Report[] }) {
  const navigate = useNavigate();
  const [params, setParams] = useSearchParams();
  const [isSending, setIsSending] = useState(false);
  const from = isDate(params.get('from')) ? (params.get('from') as ISODate) : addDays(today(), -30);
  const to = isDate(params.get('to')) ? (params.get('to') as ISODate) : today();
  const query = { siteId, from, to };
  const result = useQuery({
    queryKey: ['report', report.slug, siteId, from, to],
    queryFn: () => call(api.GET(pathOf(report.slug), { params: { query } })),
    placeholderData: keepPreviousData,
  });
  const change = (next: { from?: ISODate; to?: ISODate }) => setParams({ from, to, ...next }, { replace: true });
  const file = (kind: 'csv' | 'pdf') => `/api/reports/${report.slug}/${kind}?${new URLSearchParams(query)}`;
  // The server's words belong beside the date they are about.
  const badDates = result.error instanceof ApiError && result.error.fields.to ? fieldStatus(result.error, 'to') : undefined;
  const isReady = !!result.data && !result.isPlaceholderData && !result.error;

  return (
    <VStack gap={5}>
      <HStack gap={3} vAlign="start" wrap="wrap">
        <Selector
          label="Report"
          options={all.map((r) => ({ value: r.slug, label: r.title }))}
          value={report.slug}
          onChange={(next) => void navigate({ pathname: `/reports/${next}`, search: `?${new URLSearchParams({ from, to })}` })}
          width={210}
        />
        {report.hasPeriod && (
          <>
            <DateInput label="From" weekStartsOn="mon" value={from} onChange={(v) => v && change({ from: v })} width={182} />
            <DateInput label="To" weekStartsOn="mon" value={to} onChange={(v) => v && change({ to: v })} width={182} status={badDates} />
          </>
        )}
      </HStack>
      <Text>{report.description}</Text>
      {badDates ? null : (
        <Loaded query={result}>
          {(r) => (
            <VStack gap={4}>
              <HStack gap={2} vAlign="center" wrap="wrap">
                <Button label="Download CSV" href={isReady ? file('csv') : undefined} isDisabled={!isReady} />
                {r.canPrint && <Button label="Download PDF" href={isReady ? file('pdf') : undefined} isDisabled={!isReady} />}
                {report.canSend && <Button label="Send to a colleague" variant="ghost" onClick={() => setIsSending(true)} />}
              </HStack>
              <Text type="supporting">A downloaded file is no longer protected by this system. Keep it somewhere safe, and delete it when you are done.</Text>
              {r.totalRows > r.rows.length && (
                <Banner status="info" title={`Showing the first ${r.rows.length} of ${r.totalRows.toLocaleString('en-GB')} rows`} description={r.canPrint ? 'The downloads have all of them.' : 'The CSV has all of them. It is too long for a PDF.'} />
              )}
              <Rows title={report.title} result={r} />
            </VStack>
          )}
        </Loaded>
      )}
      {isSending && <Send report={report} siteId={siteId} from={from} to={to} onClose={() => setIsSending(false)} />}
    </VStack>
  );
}

/** Wide enough for the longest word in the column, so that headings wrap between words and short values take little room. */
function widthOf(name: string, cells: string[]) {
  const longest = Math.max(...[name, ...cells].flatMap((text) => text.split(' ')).map((word) => word.length));
  return Math.max(68, longest * 9 + 18);
}

type Row = { id: string; cells: string[]; isTotal?: boolean };

function Rows({ title, result: r }: { title: string; result: Schemas['ReportResponse'] }) {
  const rows: Row[] = r.rows.map((cells, i) => ({ id: String(i), cells }));
  if (r.totals) rows.push({ id: 'total', cells: r.totals, isTotal: true });
  return (
    <Table
      data={rows}
      idKey="id"
      density="compact"
      aria-label={title}
      emptyState={<EmptyState title="Nothing to report" description="Try another period or site." isCompact headingLevel={2} />}
      columns={r.columns.map((c, i) => ({
        key: c.name,
        header: c.name,
        align: c.isNumber ? ('end' as const) : ('start' as const),
        width: c.isNumber ? pixel(widthOf(c.name, rows.map((row) => row.cells[i]!))) : proportional(1, { minWidth: widthOf(c.name, rows.map((row) => row.cells[i]!)) + (r.columns[i - 1]?.isNumber ? 16 : 0) }),
        renderCell: (row: Row) => (
          <Text hasTabularNumbers weight={row.isTotal ? 'semibold' : 'normal'}>
            {row.cells[i]}
          </Text>
        ),
      }))}
    />
  );
}

function Send({ report, siteId, from, to, onClose }: { report: Report; siteId: string; from: ISODate; to: ISODate; onClose: () => void }) {
  const [recipientId, setRecipientId] = useState<string>();
  const base = pathOf(report.slug);
  const people = useQuery({
    queryKey: ['report', report.slug, 'recipients', siteId],
    queryFn: () => call(api.GET(`${base}/recipients`, { params: { query: { siteId } } })),
  });
  const save = useSave(() => call(api.POST(`${base}/send`, { body: { siteId, from, to, recipientId: recipientId! } })), { refresh: [] });
  const outcome = save.data?.outcome;
  return (
    <EditDrawer title="Send to a colleague" save={save} submitLabel="Send link" onClose={onClose}>
      <Text>Emails a link to {report.title}. It contains no figures. Your colleague signs in to open it.</Text>
      <Loaded query={people} rows={1}>
        {(list) =>
          list.length === 0 ? (
            <Text>Nobody else at this site may see this report.</Text>
          ) : (
            <Selector
              label="Colleague"
              options={list.map((p) => ({ value: p.id, label: p.name }))}
              value={recipientId}
              onChange={setRecipientId}
              status={fieldStatus(save.error, 'recipientId') ?? (save.error && !recipientId ? { type: 'error', message: 'Choose a colleague.' } : undefined)}
            />
          )
        }
      </Loaded>
      <VStack aria-live="polite">
        {outcome === 'Sent' && <Banner status="success" title="Sent" description="The mail server accepted it." />}
        {outcome === 'NotConfigured' && <Banner status="warning" title="Not sent" description="No mail server is set up. Give your colleague the address of this page instead." />}
      </VStack>
    </EditDrawer>
  );
}
