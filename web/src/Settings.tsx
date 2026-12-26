import { useCallback, useEffect, useState } from 'react';
import { Alert, Badge, Button, Card, Checkbox, FileButton, Group, Select, Stack, Table, Text, TextInput, Title } from '@mantine/core';

export type Profile = { id: string; name: string; env: string; instancia: string; banco: string; usuario: string };
import { call } from './api';
import { CipherCard, ImportConexao, IntegrationsCard, type RepoRef } from './SettingsExtras';
import { HelpTip } from './Help';
type StorageItem = { name: string; path: string; bytes: number; managed: boolean };

export const ENVS = ['Local', 'Teste', 'Homologacao', 'Producao'];
const ENV_COLOR: Record<string, string> = { Local: 'gray', Teste: 'blue', Homologacao: 'yellow', Producao: 'red' };
export const envColor = (e: string) => ENV_COLOR[e] ?? 'gray';

const empty = { id: undefined as string | undefined, name: '', env: 'Teste', instancia: '', banco: '', usuario: '', senha: '' };

export default function Settings({ onChanged, repo }: { onChanged: () => void; repo?: RepoRef }) {
  const [encrypt, setEncrypt] = useState(false);
  const [profiles, setProfiles] = useState<Profile[]>([]);
  const [form, setForm] = useState(empty);
  const [storage, setStorage] = useState<StorageItem[]>([]);
  const [msg, setMsg] = useState<{ ok: boolean; text: string }>();

  const load = useCallback(async () => {
    setProfiles(await call<Profile[]>('/api/profiles'));
    setStorage(await call<StorageItem[]>('/api/storage'));
  }, []);
  useEffect(() => { load().catch((e) => setMsg({ ok: false, text: e.message })); }, [load]);

  const act = async (fn: () => Promise<string | void>) => {
    try { const t = await fn(); setMsg({ ok: true, text: t ?? 'Ok.' }); await load(); onChanged(); }
    catch (e) { setMsg({ ok: false, text: (e as Error).message }); }
  };

  const save = () => act(async () => { await call('/api/profiles', 'POST', { ...form, encrypt, repoId: repo?.id }); setForm(empty); setEncrypt(false); return 'Perfil salvo.'; });
  const del = (id: string) => act(async () => { await call(`/api/profiles/${id}`, 'DELETE'); return 'Perfil removido.'; });
  const test = (id: string) => act(async () => (await call<{ message: string }>(`/api/profiles/${id}/test?repoId=${encodeURIComponent(repo?.id ?? '')}`, 'POST')).message);
  const clean = () => act(async () => {
    const r = await call<{ freedBytes: number }>('/api/storage/clean', 'POST');
    return `Liberado ${(r.freedBytes / 1024 / 1024).toFixed(0)} MB (bin/obj).`;
  });

  const backup = async () => {
    const blob = await (await fetch('/api/backup')).blob();
    const a = document.createElement('a');
    a.href = URL.createObjectURL(blob); a.download = 'prtester-backup.zip'; a.click();
    URL.revokeObjectURL(a.href);
  };
  const restore = (f: File | null) => f && act(async () => {
    const r = await fetch('/api/restore', { method: 'POST', body: f });
    if (!r.ok) throw new Error(((await r.json().catch(() => ({}))) as { error?: string }).error ?? 'Falha ao restaurar.');
    return 'Backup restaurado. Recarregue a página.';
  });

  const total = storage.reduce((n, s) => n + s.bytes, 0);

  return (
    <Stack maw={760}>
      <Title order={3}>Ajustes</Title>
      {msg && <Alert color={msg.ok ? 'teal' : 'red'} withCloseButton onClose={() => setMsg(undefined)}>{msg.text}</Alert>}

      <Card withBorder><Stack>
        <Group gap={4}><Text size="xs" c="dimmed" tt="uppercase">Bancos (opcional)</Text><HelpTip topic="Perfil de banco" /></Group>
        <Text size="sm" c="dimmed">Sem perfil, o app usa o Conexao.xml do próprio branch. A senha é o valor de SenhaDB do Conexao.xml e fica protegida por DPAPI neste usuário do Windows; nunca volta para a tela.</Text>
        {profiles.length > 0 && (
          <Table><Table.Tbody>
            {profiles.map((p) => (
              <Table.Tr key={p.id}>
                <Table.Td>{p.name}</Table.Td>
                <Table.Td><Badge color={envColor(p.env)}>{p.env}</Badge></Table.Td>
                <Table.Td><Text size="xs" ff="monospace">{p.instancia} / {p.banco}</Text></Table.Td>
                <Table.Td>
                  <Group gap="xs" justify="flex-end">
                    <Button size="compact-xs" variant="subtle" onClick={() => test(p.id)}>Testar conexão</Button>
                    <Button size="compact-xs" variant="subtle" onClick={() => setForm({ ...p, senha: '' })}>Editar</Button>
                    <Button size="compact-xs" variant="subtle" color="red" onClick={() => del(p.id)}>Remover</Button>
                  </Group>
                </Table.Td>
              </Table.Tr>
            ))}
          </Table.Tbody></Table>
        )}
        <Group grow>
          <TextInput label="Nome" value={form.name} onChange={(e) => setForm({ ...form, name: e.currentTarget.value })} />
          <Select label="Ambiente" data={ENVS} value={form.env} onChange={(v) => setForm({ ...form, env: v ?? 'Teste' })} allowDeselect={false} />
        </Group>
        <Group grow>
          <TextInput label="Instância SQL" value={form.instancia} onChange={(e) => setForm({ ...form, instancia: e.currentTarget.value })} />
          <TextInput label="Banco" value={form.banco} onChange={(e) => setForm({ ...form, banco: e.currentTarget.value })} />
        </Group>
        <Group grow>
          <TextInput label="Usuário" value={form.usuario} onChange={(e) => setForm({ ...form, usuario: e.currentTarget.value })} />
          <TextInput label={form.id ? 'Senha (vazio = manter)' : 'Senha (SenhaDB)'} type="password" value={form.senha} onChange={(e) => setForm({ ...form, senha: e.currentTarget.value })} />
        </Group>
        {repo && <Checkbox checked={encrypt} onChange={(e) => setEncrypt(e.currentTarget.checked)} label="Digitei a senha em texto normal: cifrar com a rotina do projeto (configure abaixo)" />}
        <Group>
          <Button onClick={save}>{form.id ? 'Atualizar perfil' : 'Salvar perfil'}</Button>
          {form.id && <Button variant="subtle" onClick={() => setForm(empty)}>Cancelar</Button>}
        </Group>
        {repo && <ImportConexao repoId={repo.id} envs={ENVS} act={act} />}
      </Stack></Card>

      {repo && <CipherCard repoId={repo.id} act={act} />}
      <IntegrationsCard act={act} />

      <Card withBorder><Stack>
        <Group gap={4}><Text size="xs" c="dimmed" tt="uppercase">Armazenamento · {(total / 1024 / 1024 / 1024).toFixed(1)} GB</Text><HelpTip topic="Armazenamento" /></Group>
        <Table><Table.Tbody>
          {storage.map((s) => (
            <Table.Tr key={s.path}>
              <Table.Td>{s.name}</Table.Td>
              <Table.Td><Text size="xs" ff="monospace">{s.path}</Text></Table.Td>
              <Table.Td ta="right">{(s.bytes / 1024 / 1024).toFixed(0)} MB</Table.Td>
            </Table.Tr>
          ))}
        </Table.Tbody></Table>
        <Group>
          <Button variant="light" onClick={clean}>Limpar bin/obj</Button>
          <Text size="xs" c="dimmed">Recusado se houver app rodando. Não toca no seu clone.</Text>
        </Group>
      </Stack></Card>

      <Card withBorder><Stack>
        <Group gap={4}><Text size="xs" c="dimmed" tt="uppercase">Backup</Text><HelpTip topic="Backup" /></Group>
        <Text size="sm" c="dimmed">Salva repositórios, último branch e perfis de banco. As senhas só abrem neste usuário do Windows/PC; em outra máquina, recadastre-as.</Text>
        <Group>
          <Button variant="light" onClick={backup}>Baixar backup</Button>
          <FileButton onChange={restore} accept="application/zip">{(p) => <Button variant="subtle" {...p}>Restaurar backup</Button>}</FileButton>
        </Group>
      </Stack></Card>
    </Stack>
  );
}
