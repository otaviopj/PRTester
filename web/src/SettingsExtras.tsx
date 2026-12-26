import { useEffect, useState } from 'react';
import { Button, Card, Group, PasswordInput, Select, Stack, Text, TextInput } from '@mantine/core';
import { call } from './api';

export type Act = (fn: () => Promise<string | void>) => Promise<void>;
export type RepoRef = { id: string };

type Cipher = { library: string; type: string; encryptMethod: string; decryptMethod: string; keyField?: string | null; keyLibrary?: string | null; keySource?: string | null };
const noCipher: Cipher = { library: '', type: '', encryptMethod: '', decryptMethod: '', keyField: '', keyLibrary: '', keySource: '' };
type Found = { file: string; index: number; instancia: string; banco: string; usuario: string };

export function CipherCard({ repoId, act }: { repoId: string; act: Act }) {
  const [form, setForm] = useState<Cipher>(noCipher);
  useEffect(() => {
    call<{ config?: Cipher | null }>(`/api/cipher?repoId=${encodeURIComponent(repoId)}`).then((r) => setForm(r.config ?? noCipher)).catch(() => setForm(noCipher));
  }, [repoId]);
  const field = (name: keyof Cipher, label: string, placeholder: string) => (
    <TextInput label={label} placeholder={placeholder} value={form[name] ?? ''} onChange={(e) => setForm({ ...form, [name]: e.currentTarget.value })} />
  );
  return (
    <Card withBorder><Stack>
      <Text size="xs" c="dimmed" tt="uppercase">Cifra de senha do projeto (opcional)</Text>
      <Text size="sm" c="dimmed">Indique a rotina que o seu projeto usa para cifrar o SenhaDB. O PRTester a chama na dll compilada; chave e algoritmo continuam no projeto. Vale para o repositório selecionado.</Text>
      <Group grow>{field('library', 'Dll da cifra', 'MinhaCifra.dll')}{field('type', 'Classe', 'Namespace.Classe')}</Group>
      <Group grow>{field('encryptMethod', 'Método que cifra', 'Encrypt')}{field('decryptMethod', 'Método que decifra', 'Decrypt')}</Group>
      <Text size="xs" c="dimmed">Só se a chave precisar ser atribuída antes:</Text>
      <Group grow>{field('keyField', 'Campo que recebe a chave', 'Namespace.Classe.campo')}{field('keyLibrary', 'Dll onde está a chave', 'MeuDominio.dll')}{field('keySource', 'Constante com a chave', 'Namespace.Classe.CHAVE')}</Group>
      <Group>
        <Button onClick={() => act(async () => { await call('/api/cipher', 'POST', { repoId, config: form }); return 'Cifra salva.'; })}>Salvar cifra</Button>
        <Button variant="subtle" color="red" onClick={() => act(async () => { await call('/api/cipher', 'POST', { repoId, config: null }); setForm(noCipher); return 'Cifra removida.'; })}>Remover</Button>
      </Group>
    </Stack></Card>
  );
}

export function ImportConexao({ repoId, envs, act }: { repoId: string; envs: string[]; act: Act }) {
  const [items, setItems] = useState<Found[]>();
  const [selected, setSelected] = useState<string | null>(null);
  const [name, setName] = useState('');
  const [env, setEnv] = useState('Teste');
  const item = selected === null ? undefined : items?.[Number(selected)];
  return (
    <Stack gap="xs">
      <Button variant="light" w="fit-content" onClick={() => act(async () => {
        const list = await call<Found[]>(`/api/conexao?repoId=${encodeURIComponent(repoId)}`);
        setItems(list); setSelected(null);
        return list.length ? `${list.length} conexão(ões) encontrada(s) no seu clone.` : 'Nenhum Conexao.xml no seu clone.';
      })}>Importar de um Conexao.xml do clone</Button>
      {!!items?.length && (
        <Group align="end">
          <Select style={{ flex: 1 }} label="Conexão" value={selected} onChange={(v) => { setSelected(v); if (v !== null) setName(items[Number(v)].banco); }}
            data={items.map((f, i) => ({ value: String(i), label: `${f.instancia} / ${f.banco} · ${f.file}` }))} />
          <TextInput label="Nome do perfil" value={name} onChange={(e) => setName(e.currentTarget.value)} />
          <Select label="Ambiente" data={envs} value={env} onChange={(v) => setEnv(v ?? 'Teste')} allowDeselect={false} w={140} />
          <Button disabled={!item || !name.trim()} onClick={() => item && act(async () => {
            await call('/api/profiles/import', 'POST', { repoId, file: item.file, index: item.index, name, env });
            setItems(undefined); setSelected(null);
            return 'Perfil importado.';
          })}>Importar</Button>
        </Group>
      )}
    </Stack>
  );
}

type Integrations = { hasGitHubToken: boolean; jiraUrl?: string | null; jiraEmail?: string | null; hasJiraToken: boolean };

export function IntegrationsCard({ act }: { act: Act }) {
  const [view, setView] = useState<Integrations>();
  const [form, setForm] = useState({ gitHubToken: '', jiraUrl: '', jiraEmail: '', jiraToken: '' });
  const apply = (v: Integrations) => { setView(v); setForm({ gitHubToken: '', jiraToken: '', jiraUrl: v.jiraUrl ?? '', jiraEmail: v.jiraEmail ?? '' }); };
  useEffect(() => { call<Integrations>('/api/integrations').then(apply).catch(() => undefined); }, []);
  const set = (name: keyof typeof form) => (e: React.ChangeEvent<HTMLInputElement>) => setForm({ ...form, [name]: e.currentTarget.value });
  return (
    <Card withBorder><Stack>
      <Text size="xs" c="dimmed" tt="uppercase">Integrações (opcional)</Text>
      <Text size="sm" c="dimmed">Para comentar o resultado na PR e na task. Tokens protegidos por DPAPI neste usuário; nunca voltam para a tela nem entram no backup.</Text>
      <PasswordInput label="Token do GitHub" description="Fine-grained, só no repositório, com Pull requests: leitura e escrita." placeholder={view?.hasGitHubToken ? 'salvo (vazio = manter)' : ''} value={form.gitHubToken} onChange={set('gitHubToken')} />
      <Group grow>
        <TextInput label="Jira Cloud" placeholder="https://suaempresa.atlassian.net" value={form.jiraUrl} onChange={set('jiraUrl')} />
        <TextInput label="E-mail do Jira" value={form.jiraEmail} onChange={set('jiraEmail')} />
      </Group>
      <PasswordInput label="API token do Jira" description="Criado em id.atlassian.com → Security → API tokens." placeholder={view?.hasJiraToken ? 'salvo (vazio = manter)' : ''} value={form.jiraToken} onChange={set('jiraToken')} />
      <Group>
        <Button onClick={() => act(async () => { apply(await call<Integrations>('/api/integrations', 'POST', form)); return 'Integrações salvas.'; })}>Salvar integrações</Button>
        <Button variant="subtle" color="red" onClick={() => act(async () => { await call('/api/integrations', 'DELETE'); apply({ hasGitHubToken: false, hasJiraToken: false }); return 'Tokens apagados.'; })}>Apagar tokens</Button>
      </Group>
    </Stack></Card>
  );
}
