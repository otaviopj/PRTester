import { useCallback, useEffect, useState } from 'react';
import { Button, Card, FileButton, Group, PasswordInput, Select, Stack, Text, TextInput } from '@mantine/core';
import { call } from './api';
import { HelpTip } from './Help';

export type Act = (fn: () => Promise<string | void>) => Promise<void>;
export type RepoRef = { id: string };

type Cipher = { library: string; type: string; encryptMethod: string; decryptMethod: string; keyField?: string | null; keyLibrary?: string | null; keySource?: string | null };
const noCipher: Cipher = { library: '', type: '', encryptMethod: '', decryptMethod: '', keyField: '', keyLibrary: '', keySource: '' };
type CipherView = { config?: Cipher | null; hasKey: boolean; uploadedDll?: string | null };
type Candidate = { type: string; encryptMethod: string; decryptMethod: string; keyFields: string[] };
type Found = { file: string; index: number; instancia: string; banco: string; usuario: string };

export function CipherCard({ repoId, act }: { repoId: string; act: Act }) {
  const [form, setForm] = useState<Cipher>(noCipher);
  const [key, setKey] = useState('');
  const [view, setView] = useState<CipherView>();
  const [candidates, setCandidates] = useState<Candidate[]>([]);
  const [advanced, setAdvanced] = useState(false);
  const load = useCallback(async () => {
    const v = await call<CipherView>(`/api/cipher?repoId=${encodeURIComponent(repoId)}`);
    setView(v); setForm(v.config ?? noCipher); setKey('');
  }, [repoId]);
  useEffect(() => { setCandidates([]); setAdvanced(false); load().catch(() => { setView(undefined); setForm(noCipher); }); }, [load]);

  const pick = (library: string, c: Candidate) => setForm({ ...noCipher, library, type: c.type, encryptMethod: c.encryptMethod, decryptMethod: c.decryptMethod, keyField: c.keyFields[0] ?? '' });
  const upload = (file: File | null) => file && act(async () => {
    const r = await fetch(`/api/cipher/dll?repoId=${encodeURIComponent(repoId)}&name=${encodeURIComponent(file.name)}`, { method: 'POST', body: file });
    const j = await r.json().catch(() => ({}));
    if (!r.ok) throw new Error((j as { error?: string }).error ?? r.statusText);
    const found = j as Candidate[];
    setCandidates(found);
    setView((v) => ({ config: v?.config, hasKey: v?.hasKey ?? false, uploadedDll: file.name }));
    if (found.length) { pick(file.name, found[0]); return 'Dll recebida e rotina reconhecida. Digite a chave e salve.'; }
    setForm({ ...noCipher, library: file.name }); setAdvanced(true);
    return 'Dll recebida, mas não reconheci a rotina: preencha classe e métodos abaixo.';
  });

  const field = (name: keyof Cipher, label: string, placeholder: string) => (
    <TextInput label={label} placeholder={placeholder} value={form[name] ?? ''} onChange={(e) => setForm({ ...form, [name]: e.currentTarget.value })} />
  );
  return (
    <Card withBorder><Stack>
      <Group gap={4}><Text size="xs" c="dimmed" tt="uppercase">Cifra de senha do projeto (opcional)</Text><HelpTip topic="Cifra de senha" /></Group>
      <Text size="sm" c="dimmed">Envie a dll que o seu projeto usa para cifrar o SenhaDB e digite a chave. A dll fica só neste PC (não vai para o backup) e a chave é protegida por DPAPI. Vale para o repositório selecionado.</Text>
      <Group>
        <FileButton onChange={upload} accept=".dll">{(p) => <Button variant="light" {...p}>Enviar dll</Button>}</FileButton>
        <Text size="sm">{view?.uploadedDll ?? (form.library ? `${form.library} (compilada no projeto)` : 'Nenhuma dll')}</Text>
      </Group>
      {candidates.length > 1 && (
        <Select label="Rotina encontrada" allowDeselect={false} value={form.type} data={candidates.map((c) => ({ value: c.type, label: `${c.type} (${c.encryptMethod} / ${c.decryptMethod})` }))}
          onChange={(v) => { const c = candidates.find((x) => x.type === v); if (c) pick(form.library, c); }} />
      )}
      <PasswordInput label={<Group gap={4}>Chave<HelpTip topic="Cifra de senha" /></Group>} placeholder={view?.hasKey ? 'salva (vazio = manter)' : form.keySource ? 'lida do projeto (digite para substituir)' : ''} value={key} onChange={(e) => setKey(e.currentTarget.value)} />
      <Button variant="subtle" size="compact-sm" w="fit-content" onClick={() => setAdvanced(!advanced)}>{advanced ? 'Ocultar campos avançados' : 'Campos avançados'}</Button>
      {advanced && (
        <Stack gap="xs">
          <Group grow>{field('library', 'Dll da cifra', 'MinhaCifra.dll')}{field('type', 'Classe', 'Namespace.Classe')}</Group>
          <Group grow>{field('encryptMethod', 'Método que cifra', 'Encrypt')}{field('decryptMethod', 'Método que decifra', 'Decrypt')}</Group>
          {field('keyField', 'Campo que recebe a chave (vazio se ela for parâmetro ou não precisar)', 'Namespace.Classe.campo')}
          <Text size="xs" c="dimmed">Em vez de digitar a chave, pode ser lida de uma dll compilada no projeto:</Text>
          <Group grow>{field('keyLibrary', 'Dll onde está a chave', 'MeuDominio.dll')}{field('keySource', 'Constante com a chave', 'Namespace.Classe.CHAVE')}</Group>
        </Stack>
      )}
      <Group>
        <Button onClick={() => act(async () => { await call('/api/cipher', 'POST', { repoId, config: { ...form, key } }); await load(); return 'Cifra salva.'; })}>Salvar cifra</Button>
        <Button variant="subtle" color="red" onClick={() => act(async () => { await call('/api/cipher', 'POST', { repoId, config: null }); setCandidates([]); await load(); return 'Cifra, chave e dll enviada removidas.'; })}>Remover</Button>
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
      <Group gap={4}>
      <Button variant="light" w="fit-content" onClick={() => act(async () => {
        const list = await call<Found[]>(`/api/conexao?repoId=${encodeURIComponent(repoId)}`);
        setItems(list); setSelected(null);
        return list.length ? `${list.length} conexão(ões) encontrada(s) no seu clone.` : 'Nenhum Conexao.xml no seu clone.';
      })}>Importar de um Conexao.xml do clone</Button>
      <HelpTip topic="Importar Conexao.xml" />
      </Group>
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
      <Group gap={4}><Text size="xs" c="dimmed" tt="uppercase">Integrações (opcional)</Text><HelpTip topic="Comentar na PR e no Jira" /></Group>
      <Text size="sm" c="dimmed">Para comentar o resultado na PR e na task. Tokens protegidos por DPAPI neste usuário; nunca voltam para a tela nem entram no backup.</Text>
      <PasswordInput label={<Group gap={4}>Token do GitHub<HelpTip topic="Token do GitHub" /></Group>} description="Fine-grained, só no repositório, com Pull requests: leitura e escrita." placeholder={view?.hasGitHubToken ? 'salvo (vazio = manter)' : ''} value={form.gitHubToken} onChange={set('gitHubToken')} />
      <Group grow>
        <TextInput label={<Group gap={4}>Jira Cloud<HelpTip topic="Jira Cloud" /></Group>} placeholder="https://suaempresa.atlassian.net" value={form.jiraUrl} onChange={set('jiraUrl')} />
        <TextInput label="E-mail do Jira" value={form.jiraEmail} onChange={set('jiraEmail')} />
      </Group>
      <PasswordInput label={<Group gap={4}>API token do Jira<HelpTip topic="Jira Cloud" /></Group>} description="Use o token sem escopos (Create API token)." placeholder={view?.hasJiraToken ? 'salvo (vazio = manter)' : ''} value={form.jiraToken} onChange={set('jiraToken')} />
      <Group>
        <Button onClick={() => act(async () => { apply(await call<Integrations>('/api/integrations', 'POST', form)); return 'Integrações salvas.'; })}>Salvar integrações</Button>
        <Button variant="subtle" color="red" onClick={() => act(async () => { await call('/api/integrations', 'DELETE'); apply({ hasGitHubToken: false, hasJiraToken: false }); return 'Tokens apagados.'; })}>Apagar tokens</Button>
      </Group>
    </Stack></Card>
  );
}
