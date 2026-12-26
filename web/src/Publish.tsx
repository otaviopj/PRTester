import { useState } from 'react';
import { Alert, Anchor, Button, Checkbox, Group, Stack, Text, Textarea, TextInput } from '@mantine/core';
import { call } from './api';
import { HelpTip } from './Help';

type Targets = { pr?: { number: number; title: string; url: string } | null; prError?: string | null; jiraKey?: string | null; jira: boolean; text: string };

/** Comentar o resultado na PR e/ou no Jira: mostra a prévia editável e só envia no clique. */
export default function Publish({ jobId }: { jobId: string }) {
  const [targets, setTargets] = useState<Targets>();
  const [text, setText] = useState('');
  const [toPr, setToPr] = useState(false);
  const [toJira, setToJira] = useState(false);
  const [key, setKey] = useState('');
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string>();
  const [links, setLinks] = useState<string[]>([]);

  const run = async (fn: () => Promise<void>) => {
    setBusy(true); setError(undefined);
    try { await fn(); } catch (e) { setError((e as Error).message); } finally { setBusy(false); }
  };
  const prepare = () => run(async () => {
    const t = await call<Targets>(`/api/publish/${jobId}`);
    setTargets(t); setText(t.text); setKey(t.jiraKey ?? ''); setToPr(false); setToJira(false); setLinks([]);
  });
  const send = () => run(async () => {
    const r = await call<{ links: string[]; errors: string[] }>(`/api/publish/${jobId}`, 'POST', { text, prNumber: toPr ? targets?.pr?.number : undefined, jiraKey: toJira ? key : undefined });
    setLinks(r.links);
    if (r.errors.length) setError(r.errors.join(' '));
    // Desmarca o que já foi, para um segundo clique não comentar duas vezes.
    if (r.links.length) { setToPr(false); setToJira(false); }
  });

  if (!targets) return (
    <Stack gap={4}>
      <Group gap={4}><Button size="xs" variant="light" w="fit-content" loading={busy} onClick={prepare}>Comentar na PR ou no Jira…</Button><HelpTip topic="Comentar na PR e no Jira" /></Group>
      {error && <Alert color="red">{error}</Alert>}
    </Stack>
  );

  return (
    <Stack gap="xs">
      <Textarea label="Prévia do comentário (edite e acrescente evidências)" autosize minRows={6} maxRows={18} value={text} onChange={(e) => setText(e.currentTarget.value)} />
      {targets.pr
        ? <Checkbox checked={toPr} onChange={(e) => setToPr(e.currentTarget.checked)} label={<>PR <Anchor href={targets.pr.url} target="_blank" rel="noreferrer">#{targets.pr.number}</Anchor> {targets.pr.title}</>} />
        : <Text size="xs" c="dimmed">{targets.prError ?? 'Nenhuma PR aberta no GitHub para este branch.'}</Text>}
      {targets.jira
        ? <Group gap="xs" align="center">
            <Checkbox checked={toJira} onChange={(e) => setToJira(e.currentTarget.checked)} label="Task no Jira" />
            <TextInput size="xs" placeholder="ABC-123" value={key} onChange={(e) => setKey(e.currentTarget.value)} />
          </Group>
        : <Text size="xs" c="dimmed">Jira não configurado (Ajustes → Integrações).</Text>}
      <Group>
        <Button size="xs" loading={busy} disabled={!text.trim() || (!toPr && !(toJira && key.trim()))} onClick={send}>Enviar comentário</Button>
        <Button size="xs" variant="subtle" onClick={() => setTargets(undefined)}>Fechar</Button>
      </Group>
      {links.map((l) => <Alert key={l} color="teal" py={4}>Comentado: <Anchor href={l} target="_blank" rel="noreferrer">{l}</Anchor></Alert>)}
      {error && <Alert color="red">{error}</Alert>}
    </Stack>
  );
}
