import { useState } from 'react';
import { Alert, Anchor, Badge, Button, Card, Code, CopyButton, Group, Progress, Stack, Tabs, Text } from '@mantine/core';
import { IconAlertTriangle, IconCheck, IconCircle, IconLoader2, IconX } from '@tabler/icons-react';
import Publish from './Publish';
import Review from './Review';
import { call } from './api';
import { HelpTip } from './Help';

export type MergeChk = { clean: boolean; ahead: number; behind: number; conflicts: { path: string; lastAuthor: string; url?: string | null }[]; details: string; branchUrl?: string | null };
type App = { project: string; kind: string; pid: number; url: string | null; httpsUrl?: string | null; warning?: string | null };
type Tests = { total: number; passed: number; failed: number; failures: { name: string; message: string }[]; error?: string | null };
type Step = { key: string; title: string; status: 'todo' | 'current' | 'done' | 'error' };
type Problem = { code?: string | null; message: string; file?: string | null; line?: number | null; project?: string | null; machine: boolean; hint?: string | null; url?: string | null; command?: string | null };
export type Job = {
  id: string; repoId: string; branch: string; sha: string; targetSha?: string; fetchWarning?: string; state: string; stage: string; percent?: number | null; elapsedSeconds: number;
  baseline?: string | null; results: Record<string, string>; tests?: Record<string, Tests>; apps?: App[]; log: string[]; steps?: Step[]; problems?: Problem[]; report?: string; check?: MergeChk; mergeResults?: Record<string, string>; merged?: boolean;
};

const resultText: Record<string, { label: string; color: string }> = {
  built: { label: 'compilou', color: 'teal' },
  running: { label: 'rodando', color: 'teal' },
  'running-with-error': { label: 'rodando com erro', color: 'orange' },
  error: { label: 'falhou', color: 'red' },
  executed: { label: 'executado até o fim', color: 'teal' },
  tested: { label: 'testes ok', color: 'teal' },
  'tests-failed': { label: 'testes falhando', color: 'red' },
};

export function statusOf(job: Job): { label: string; color: string } {
  if (job.state === 'queued') return { label: 'Na fila', color: 'gray' };
  if (job.state === 'running') return { label: 'Em andamento', color: 'blue' };
  if (job.state === 'error') return { label: 'Falhou', color: 'red' };
  const alert = job.apps?.some((a) => a.warning) || job.check?.clean === false || Object.values(job.mergeResults ?? {}).some((v) => v === 'error' || v === 'tests-failed')
    || Object.values(job.results).includes('tests-failed');
  return alert ? { label: 'Concluído com alertas', color: 'orange' } : { label: 'Concluído', color: 'teal' };
}

function StepIcon({ status }: { status: Step['status'] }) {
  if (status === 'done') return <IconCheck size={14} color="var(--mantine-color-teal-6)" />;
  if (status === 'error') return <IconX size={14} color="var(--mantine-color-red-6)" />;
  if (status === 'current') return <IconLoader2 size={14} color="var(--mantine-color-blue-6)" />;
  return <IconCircle size={14} color="var(--mantine-color-dimmed)" />;
}

export function Copy({ value, label = 'Copiar' }: { value: string; label?: string }) {
  return (
    <CopyButton value={value}>
      {({ copied, copy }) => <Button size="compact-xs" variant="light" w="fit-content" onClick={copy}>{copied ? 'Copiado' : label}</Button>}
    </CopyButton>
  );
}

function ProblemCard({ p }: { p: Problem }) {
  return (
    <Alert color={p.machine ? 'yellow' : 'red'} icon={<IconAlertTriangle size={16} />}
      title={`${p.code ?? 'Erro'}${p.project ? ` · ${p.project}` : ''} · ${p.machine ? 'falta algo nesta máquina ou ambiente' : 'erro de build'}`}>
      <Stack gap={4}>
        <Text size="sm">{p.message}</Text>
        {p.file && <Text size="xs" ff="monospace" c="dimmed">{p.file}{p.line ? `:${p.line}` : ''}</Text>}
        {p.hint && <Text size="sm" fw={500}>{p.hint}</Text>}
        {p.url && <Anchor size="sm" href={p.url} target="_blank" rel="noreferrer">Abrir página de download</Anchor>}
        {p.command && <><Code block>{p.command}</Code><Copy value={p.command} label="Copiar comando" /></>}
      </Stack>
    </Alert>
  );
}

export default function JobPanel({ job, target, running, onReview }: { job: Job; target: string | null; running: boolean; onReview?: () => void }) {
  const [tab, setTab] = useState<string | null>(null);
  const [stopping, setStopping] = useState(false);
  const [stopped, setStopped] = useState(false);
  const [stopError, setStopError] = useState<string>();
  const status = statusOf(job);
  const problems = job.problems ?? [];
  const failures = Object.entries(job.tests ?? {}).flatMap(([project, t]) => t.failures.map((f) => ({ project, ...f })));
  const active = tab ?? (job.state === 'error' && problems.length ? 'errors' : job.state === 'running' ? 'log' : 'summary');
  const stop = async () => {
    setStopping(true);
    try {
      await call(`/api/stop?repoId=${encodeURIComponent(job.repoId)}`, 'POST');
      setStopped(true); setStopError(undefined);
    } catch (e) { setStopError((e as Error).message); } finally { setStopping(false); }
  };

  return (
    <Card withBorder><Stack gap="xs">
      <Group justify="space-between">
        <Text size="sm" fw={500}>{job.branch} · {job.sha}{job.targetSha ? ` → ${target} · ${job.targetSha}` : ''}</Text>
        <Group gap={4}><Badge color={status.color}>{status.label}</Badge><HelpTip topic="Executar e acompanhar" /></Group>
      </Group>
      <Group gap="md">
        {job.steps?.map((s) => (
          <Group key={s.key} gap={4} wrap="nowrap">
            <StepIcon status={s.status} />
            <Text size="xs" fw={s.status === 'current' ? 700 : 400} c={s.status === 'todo' ? 'dimmed' : undefined}>{s.title}</Text>
          </Group>
        ))}
      </Group>
      <Progress value={job.percent ?? 100} animated={job.state === 'running'} color={job.state === 'error' ? 'red' : undefined} />
      <Text size="xs" c="dimmed">{job.stage} · {Math.round(job.elapsedSeconds)}s</Text>
      {job.merged && <Text size="xs" c="teal">Rodando o resultado do merge ({job.branch} + {target}).</Text>}
      {job.fetchWarning && <Alert color="yellow">{job.fetchWarning}</Alert>}
      {job.baseline && <Alert color="blue" title="Comparação com o destino">{job.baseline}</Alert>}

      <Tabs value={active} onChange={setTab}>
        <Tabs.List>
          <Tabs.Tab value="summary">Resumo</Tabs.Tab>
          <Tabs.Tab value="errors" rightSection={problems.length + failures.length ? <Badge size="xs" color="red">{problems.length + failures.length}</Badge> : null}>Erros</Tabs.Tab>
          <Tabs.Tab value="log">Log</Tabs.Tab>
          <Tabs.Tab value="report" disabled={!job.report}>Relatório</Tabs.Tab>
        </Tabs.List>

        <Tabs.Panel value="summary" pt="xs"><Stack gap="xs">
          {Object.entries(job.results).map(([project, r]) => {
            const app = job.apps?.find((a) => a.project === project);
            const info = resultText[r] ?? { label: r, color: 'gray' };
            return (
              <Group key={project} gap="xs">
                <Badge variant="light" color={info.color}>{project} · {info.label}</Badge>
                {job.tests?.[project] && <Text size="xs" c={job.tests[project].failed || job.tests[project].error ? 'red' : 'dimmed'}>{job.tests[project].error ?? `${job.tests[project].passed} de ${job.tests[project].total} passaram`}</Text>}
                {app?.url && <Button component="a" href={app.url} target="_blank" size="compact-sm" variant="light">Abrir HTTP ({app.url})</Button>}
                {app?.httpsUrl && <Button component="a" href={app.httpsUrl} target="_blank" size="compact-sm" variant="light" color="teal">Abrir HTTPS ({app.httpsUrl})</Button>}
                {app && !app.url && app.kind !== 'finished' && <Text size="xs">{app.kind === 'service' ? `serviço temporário em execução` : `janela aberta (pid ${app.pid})`}</Text>}
                {app?.warning && <Text size="xs" c="orange">Atenção: {app.warning}</Text>}
              </Group>
            );
          })}
          {Object.keys(job.results).length === 0 && <Text size="sm" c="dimmed">{job.state === 'error' ? job.stage : 'Aguardando a compilação…'}</Text>}
          {!running && !!job.report && <Review jobId={job.id} watch onChanged={onReview} />}
          {!running && !!job.report && <Publish jobId={job.id} />}
          {!running && !!job.apps?.length && (stopped
            ? <Alert color="teal" py={4}>Parado: aplicativos deste repositório encerrados.</Alert>
            : <Button size="xs" color="red" variant="light" w="fit-content" loading={stopping} onClick={stop}>Parar os apps deste repositório</Button>)}
          {stopError && <Alert color="red">{stopError}</Alert>}
        </Stack></Tabs.Panel>

        <Tabs.Panel value="errors" pt="xs"><Stack gap="xs">
          {problems.length + failures.length === 0 && <Text size="sm" c="dimmed">{job.state === 'error' ? 'Nenhum erro de build reconhecido. Veja o log.' : 'Nenhum erro de build.'}</Text>}
          {problems.map((p, i) => <ProblemCard key={i} p={p} />)}
          {failures.map((f, i) => (
            <Alert key={i} color="red" title={`Teste falhou · ${f.project}`}>
              <Text size="sm" ff="monospace">{f.name}</Text>
              <Text size="xs">{f.message}</Text>
            </Alert>
          ))}
        </Stack></Tabs.Panel>

        <Tabs.Panel value="log" pt="xs">
          <Text component="pre" size="xs" ff="monospace" mah={320} style={{ overflow: 'auto', margin: 0 }}>{job.log.join('\n')}</Text>
        </Tabs.Panel>

        <Tabs.Panel value="report" pt="xs"><Stack gap={4}>
          <Text size="xs" c="dimmed">Revise, copie e envie ao dev.</Text>
          <Copy value={job.report ?? ''} label="Copiar relatório" />
          <Text component="pre" size="xs" ff="monospace" style={{ whiteSpace: 'pre-wrap', margin: 0 }}>{job.report}</Text>
        </Stack></Tabs.Panel>
      </Tabs>
    </Stack></Card>
  );
}
