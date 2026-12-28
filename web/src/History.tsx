import { useEffect, useState } from 'react';
import { Accordion, Alert, Badge, Group, Loader, Stack, Text, Title } from '@mantine/core';
import { Copy } from './JobPanel';
import Publish from './Publish';
import Review from './Review';

type Entry = { id: string; at: string; repoId: string; branch: string; sha: string; target?: string | null; projects: string[]; outcome: string; seconds: number; report: string };

const color = (outcome: string) => outcome === 'subiu' || outcome === 'compilou' ? 'teal' : outcome === 'FALHOU' ? 'red' : 'orange';

export default function History() {
  const [items, setItems] = useState<Entry[]>();
  const [error, setError] = useState<string>();
  const [open, setOpen] = useState<string | null>(null);
  useEffect(() => {
    fetch('/api/history').then(async (r) => { if (!r.ok) throw new Error(`${r.status} ${r.statusText}`); setItems(await r.json()); })
      .catch((e) => setError(String(e.message)));
  }, []);
  return (
    <Stack maw={760}>
      <Title order={4}>Histórico de testes</Title>
      {error && <Alert color="red">{error}</Alert>}
      {!items && !error && <Loader size="sm" />}
      {items?.length === 0 && <Text size="sm" c="dimmed">Nenhum teste ainda.</Text>}
      <Accordion variant="contained" value={open} onChange={setOpen}>
        {items?.map((e) => (
          <Accordion.Item key={e.id} value={e.id}>
            <Accordion.Control>
              <Group gap="xs">
                <Badge color={color(e.outcome)}>{e.outcome === 'FALHOU' ? 'Falhou' : e.outcome === 'subiu' ? 'Subiu' : e.outcome === 'compilou' ? 'Compilou' : 'Com alertas'}</Badge>
                <Text size="sm" fw={500}>{e.branch}{e.target ? ` → ${e.target}` : ''}</Text>
              </Group>
              <Text size="xs" c="dimmed">{new Date(e.at).toLocaleString('pt-BR')} · {e.repoId} · {e.sha} · {e.projects.join(', ')} · {Math.round(e.seconds)}s</Text>
            </Accordion.Control>
            <Accordion.Panel><Stack gap={4}>
              <Copy value={e.report} label="Copiar relatório" />
              {open === e.id && <Review jobId={e.id} />}
              <Publish jobId={e.id} />
              <Text component="pre" size="xs" ff="monospace" style={{ whiteSpace: 'pre-wrap', margin: 0 }}>{e.report}</Text>
            </Stack></Accordion.Panel>
          </Accordion.Item>
        ))}
      </Accordion>
    </Stack>
  );
}
