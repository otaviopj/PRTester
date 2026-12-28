import { useCallback, useEffect, useState } from 'react';
import { Alert, Button, Group, Stack, Text } from '@mantine/core';
import { IconCheck } from '@tabler/icons-react';
import Accept from './Accept';
import { call } from './api';
import { HelpTip } from './Help';

type ReviewData = {
  passed: boolean; approvedAt?: string | null; branchMoved: boolean; commits: { sha: string; author: string; message: string }[];
  files: string[]; targetMoved: boolean; targetCommits: number; warning?: string | null;
};

/** Commits novos depois do teste e o "Aprovei o teste". watch: confere sozinho a cada minuto. */
export default function Review({ jobId, watch, onChanged }: { jobId: string; watch?: boolean; onChanged?: () => void }) {
  const [data, setData] = useState<ReviewData>();
  const [error, setError] = useState<string>();
  const [busy, setBusy] = useState(false);
  const load = useCallback(async (fn?: () => Promise<ReviewData>) => {
    setBusy(true);
    try { setData(await (fn ? fn() : call<ReviewData>(`/api/review/${jobId}`))); setError(undefined); return true; }
    catch (e) { setError((e as Error).message); return false; }
    finally { setBusy(false); }
  }, [jobId]);
  useEffect(() => {
    void load();
    if (!watch) return;
    const timer = setInterval(() => void load(), 60000);
    return () => clearInterval(timer);
  }, [load, watch]);
  const approve = async (approved: boolean) => {
    if (await load(() => call<ReviewData>(`/api/review/${jobId}/approve`, 'POST', { approved }))) onChanged?.();
  };

  return (
    <Stack gap="xs">
      {error && <Alert color="yellow">{error}</Alert>}
      {data?.warning && <Alert color="yellow">{data.warning}</Alert>}
      {data?.branchMoved && (
        <Alert color="red" title="O branch mudou depois deste teste">
          <Stack gap={2}>
            <Text size="sm">O que foi testado não é mais o que está na PR. Teste de novo.</Text>
            {data.commits.map((c) => <Text key={c.sha} size="xs"><Text span ff="monospace" inherit>{c.sha}</Text> · {c.author} · {c.message}</Text>)}
            {data.files.length > 0 && <Text size="xs" c="dimmed">Arquivos ({data.files.length}{data.files.length === 50 ? ' ou mais' : ''}): {data.files.slice(0, 8).join(', ')}{data.files.length > 8 ? '…' : ''}</Text>}
          </Stack>
        </Alert>
      )}
      {data?.targetMoved && <Alert color="orange">O destino recebeu {data.targetCommits} commit(s) depois deste teste. Teste de novo para validar junto com eles.</Alert>}
      {data && (
        <Group gap="xs">
          {data.approvedAt
            ? <>
                <Alert color="teal" py={4} icon={<IconCheck size={16} />}>Você aprovou este teste em {new Date(data.approvedAt).toLocaleString('pt-BR')}.</Alert>
                <Button size="compact-xs" variant="subtle" color="gray" loading={busy} onClick={() => approve(false)}>Desfazer</Button>
              </>
            : <Button size="xs" color="teal" leftSection={<IconCheck size={14} />} loading={busy} disabled={!data.passed || data.branchMoved} title={data.passed ? undefined : 'Só teste que passou pode ser aprovado'} onClick={() => approve(true)}>Aprovei o teste</Button>}
          <Button size="compact-xs" variant="subtle" loading={busy} onClick={() => load()}>Conferir commits novos</Button>
          <HelpTip topic="Aprovar o teste" />
          <Accept jobId={jobId} onChanged={() => { void load(); onChanged?.(); }} />
        </Group>
      )}
    </Stack>
  );
}
