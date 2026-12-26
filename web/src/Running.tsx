import { useCallback, useEffect, useState } from 'react';
import { Alert, Anchor, Badge, Button, Card, Group, Stack, Text } from '@mantine/core';
import { call } from './api';
import { HelpTip } from './Help';

type Item = { project: string; kind: string; pid: number; url: string | null; repoId: string; service?: string | null };

/** Tudo que está no ar, de todos os repositórios, e serviços temporários que sobraram. */
export default function Running({ refreshKey }: { refreshKey: string }) {
  const [apps, setApps] = useState<Item[]>([]);
  const [leftovers, setLeftovers] = useState<string[]>([]);
  const [busy, setBusy] = useState<string>();
  const [error, setError] = useState<string>();
  const load = useCallback(() => {
    call<{ apps: Item[]; leftovers: string[] }>('/api/running').then((r) => { setApps(r.apps); setLeftovers(r.leftovers); }).catch(() => undefined);
  }, []);
  useEffect(() => { load(); const timer = setInterval(load, 5000); return () => clearInterval(timer); }, [load, refreshKey]);
  const stop = async (repoId?: string) => {
    setBusy(repoId ?? '*'); setError(undefined);
    try { await call(`/api/stop${repoId ? `?repoId=${encodeURIComponent(repoId)}` : ''}`, 'POST'); }
    catch (e) { setError((e as Error).message); }
    finally { setBusy(undefined); load(); }
  };
  if (!apps.length && !leftovers.length) return null;
  return (
    <Card withBorder><Stack gap="xs">
      <Group justify="space-between">
        <Group gap={4}><Text size="xs" c="dimmed" tt="uppercase">Rodando agora</Text><HelpTip topic="Rodando agora" /></Group>
        <Button size="compact-xs" color="red" variant="light" loading={busy === '*'} onClick={() => stop()}>Parar tudo</Button>
      </Group>
      {[...new Set(apps.map((a) => a.repoId))].map((repoId) => (
        <Group key={repoId} gap="xs">
          <Text size="sm" fw={500}>{repoId}</Text>
          {apps.filter((a) => a.repoId === repoId).map((a) => (
            <Badge key={`${a.pid}-${a.project}`} variant="light">{a.url ? <Anchor size="xs" href={a.url} target="_blank" rel="noreferrer">{a.project}</Anchor> : a.project}</Badge>
          ))}
          <Button size="compact-xs" variant="subtle" color="red" loading={busy === repoId} onClick={() => stop(repoId)}>Parar</Button>
        </Group>
      ))}
      {leftovers.length > 0 && <Alert color="yellow" py={4}>Serviço temporário ainda instalado: {leftovers.join(', ')}. "Parar tudo" remove (pede administrador).</Alert>}
      {error && <Alert color="red">{error}</Alert>}
    </Stack></Card>
  );
}
