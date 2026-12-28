import { useState } from 'react';
import { Alert, Anchor, Button, Group, Modal, Stack, Text } from '@mantine/core';
import { IconCheck, IconX } from '@tabler/icons-react';
import { call } from './api';
import { HelpTip } from './Help';

type Status = {
  pull?: { number: number; title: string; url: string; branch: string; base: string } | null;
  gates: { label: string; ok: boolean; detail?: string | null }[]; canAccept: boolean; canUpdate: boolean; behind: number;
};

/** Aceitar a PR do teste: mostra o que falta, atualiza o branch e faz o squash, sempre com confirmação. */
export default function Accept({ jobId, onChanged }: { jobId: string; onChanged?: () => void }) {
  const [open, setOpen] = useState(false);
  const [status, setStatus] = useState<Status>();
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string>();
  const [done, setDone] = useState<string>();
  const [confirm, setConfirm] = useState<'merge' | 'update'>();
  const run = async (fn: () => Promise<void>) => {
    setBusy(true); setError(undefined);
    try { await fn(); } catch (e) { setError((e as Error).message); } finally { setBusy(false); }
  };
  const check = () => run(async () => { setStatus(await call<Status>(`/api/accept/${jobId}`)); });
  const start = () => { setOpen(true); setStatus(undefined); setDone(undefined); setConfirm(undefined); void check(); };
  const apply = () => run(async () => {
    const number = status!.pull!.number;
    const action = confirm === 'merge' ? 'merge' : 'update-branch';
    const r = await call<{ message: string }>(`/api/accept/${jobId}/${action}`, 'POST', { number });
    setDone(r.message); setConfirm(undefined); onChanged?.();
  });
  const pr = status?.pull;

  return (
    <>
      <Group gap={4}><Button size="xs" variant="light" color="grape" onClick={start}>Aceitar a PR…</Button><HelpTip topic="Aceitar a PR" /></Group>
      <Modal opened={open} onClose={() => !busy && setOpen(false)} title={pr ? `PR #${pr.number} · ${pr.title}` : 'Aceitar a PR'} size="lg">
        <Stack gap="xs">
          {pr && <Text size="sm">{pr.branch} → {pr.base} · <Anchor href={pr.url} target="_blank" rel="noreferrer" inherit>abrir no GitHub</Anchor></Text>}
          {error && <Alert color="red">{error}</Alert>}
          {done && <Alert color="teal">{done}</Alert>}
          {!status && busy && <Text size="sm" c="dimmed">Conferindo no GitHub…</Text>}
          {!done && status?.gates.map((g) => (
            <Group key={g.label} gap="xs" wrap="nowrap" align="start">
              {g.ok ? <IconCheck size={16} color="var(--mantine-color-teal-6)" /> : <IconX size={16} color="var(--mantine-color-red-6)" />}
              <div>
                <Text size="sm">{g.label}</Text>
                {g.detail && <Text size="xs" c="dimmed">{g.detail}</Text>}
              </div>
            </Group>
          ))}
          {!done && pr && confirm && (
            <Alert color="orange" title={confirm === 'merge' ? 'Confirmar o merge' : 'Confirmar a atualização do branch'}>
              <Stack gap="xs">
                <Text size="sm">{confirm === 'merge'
                  ? `A PR #${pr.number} "${pr.title}" vai entrar em ${pr.base} num commit único (squash). Não dá para desfazer por aqui.`
                  : `Um commit juntando ${pr.base} em ${pr.branch} será criado no GitHub, em seu nome. O dev precisa fazer pull antes de continuar, e você precisa testar de novo.`}</Text>
                <Group>
                  <Button size="xs" color={confirm === 'merge' ? 'grape' : 'orange'} loading={busy} onClick={apply}>{confirm === 'merge' ? `Aceitar a PR #${pr.number}` : 'Atualizar o branch'}</Button>
                  <Button size="xs" variant="subtle" disabled={busy} onClick={() => setConfirm(undefined)}>Cancelar</Button>
                </Group>
              </Stack>
            </Alert>
          )}
          {!done && !confirm && (
            <Group>
              <Button size="xs" color="grape" disabled={!status?.canAccept || busy} onClick={() => setConfirm('merge')}>Aceitar (squash)…</Button>
              {status?.canUpdate && <Button size="xs" color="orange" variant="light" disabled={busy} onClick={() => setConfirm('update')}>Atualizar branch ({status.behind} atrás)…</Button>}
              <Button size="xs" variant="subtle" loading={busy} onClick={check}>Conferir de novo</Button>
            </Group>
          )}
        </Stack>
      </Modal>
    </>
  );
}
