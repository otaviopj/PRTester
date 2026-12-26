import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { Alert, AppShell, Badge, Button, Card, Chip, Group, Loader, NavLink, Progress, SegmentedControl, Select, Stack, Text, TextInput, Title } from '@mantine/core';
import { IconCheck, IconFlask, IconPlayerPlay, IconSettings } from '@tabler/icons-react';
import Settings, { type Profile, envColor } from './Settings';

type Branch = { name: string; sha: string; lastCommit: string; author: string; isCurrent: boolean; localOnly?: boolean };
type Repo = { id: string; name: string; url: string; sourcePath: string; mirrorPath: string; projects?: string[] | null };
type Config = { repos: Repo[]; lastRepoId?: string; lastBranch?: string; defaultCloneRoot: string; projects?: string[] };
type Resolve = { defaultFolder: string; candidates: { path: string; origin: string }[] };


async function api<T>(url: string, body?: unknown): Promise<T> {
  const r = await fetch(url, body ? { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(body) } : undefined);
  const text = await r.text();
  let j: { error?: string } | undefined;
  try { j = text ? JSON.parse(text) : undefined; } catch { /* resposta não-JSON */ }
  if (!r.ok) throw new Error(j?.error ?? (text.trim().slice(0, 300) || `${r.status} ${r.statusText}`));
  return j as T;
}

export default function App() {
  const [config, setConfig] = useState<Config>();
  const [repo, setRepo] = useState<Repo>();
  const [url, setUrl] = useState('');
  const [resolved, setResolved] = useState<Resolve>();
  const [folder, setFolder] = useState('');
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string>();
  const [branches, setBranches] = useState<Branch[]>([]);
  const [branch, setBranch] = useState<string | null>(null);
  const [target, setTarget] = useState<string | null>('develop');
  const [mode, setMode] = useState('iso');
  const [upd, setUpd] = useState<{ current: string; latest?: string; available: boolean; error?: string; dev?: boolean; releaseBase?: string }>();
  const [updating, setUpdating] = useState(false);
  const [updStage, setUpdStage] = useState('');
  const [checking, setChecking] = useState(false);
  const [checkedAt, setCheckedAt] = useState<string>();
  const checkUpdate = async () => {
    setChecking(true);
    try { setUpd(await api<NonNullable<typeof upd>>('/api/update?force=true')); setCheckedAt(new Date().toLocaleTimeString('pt-BR')); }
    catch { /* mantém o estado anterior */ }
    finally { setChecking(false); }
  };
  const [updError, setUpdError] = useState<string>();
  // Aplica a atualização e acompanha as etapas (o instalador grava a etapa; o app cai e volta ao trocar os arquivos).
  const applyUpdate = async () => {
    setUpdating(true); setUpdError(undefined); setUpdStage('Iniciando atualização...');
    try { await api('/api/update/apply', {}); } catch (e) { setUpdating(false); setUpdError(String((e as Error).message)); return; }
    let down = false;
    let downTicks = 0;
    for (let i = 0; i < 180; i++) {
      await new Promise((r) => setTimeout(r, 1000));
      try {
        if (down) {
          // Novo processo = novo token: a página antiga não consegue chamar /api. Basta o servidor responder em '/'.
          const r = await fetch('/', { cache: 'no-store' });
          if (r.ok) { setUpdStage('Concluído. Recarregando...'); location.reload(); return; }
          if (++downTicks === 25) setUpdStage('Reiniciando o PRTester... se a página não recarregar sozinha, pressione Ctrl+F5.');
        } else {
          const s = await api<{ status?: string | null }>('/api/update/status');
          if (s.status?.startsWith('ERRO')) { setUpdating(false); setUpdError(s.status); return; }
          if (s.status) setUpdStage(s.status);
        }
      } catch {
        if (!down) { down = true; setUpdStage('Reiniciando o PRTester...'); }
      }
    }
    setUpdating(false); setUpdError('A atualização demorou demais. Feche e abra o PRTester; se continuar, rode o instalador de novo.');
  };
  const [stopping, setStopping] = useState(false);
  const [stopped, setStopped] = useState(false);
  useEffect(() => { api<typeof upd>('/api/update').then(setUpd).catch(() => undefined); }, []);
  const [catalog, setCatalog] = useState<string[]>([]);
  const [projects, setProjects] = useState<string[]>([]);
  const [newProject, setNewProject] = useState('');
  const saveCatalog = (list: string[]) => run(async () => {
    if (!repo) return;
    const saved = await api<string[]>('/api/projects', { repoId: repo.id, projects: list });
    setCatalog(saved); setProjects((p) => p.filter((x) => saved.includes(x)));
    setConfig((c) => c && { ...c, repos: c.repos.map((r) => r.id === repo.id ? { ...r, projects: saved } : r) });
  });
  const [view, setView] = useState<'test' | 'settings'>('test');
  const [profiles, setProfiles] = useState<Profile[]>([]);
  const [profileId, setProfileId] = useState<string | null>(null);
  const [confirmProd, setConfirmProd] = useState(false);
  const loadProfiles = useCallback(() => { api<Profile[]>('/api/profiles').then(setProfiles).catch(() => setProfiles([])); }, []);
  useEffect(() => { loadProfiles(); }, [loadProfiles]);
  const profile = profiles.find((p) => p.id === profileId);

  const activeRepo = useRef<string>(undefined); // descarta respostas de um repositório que já não está selecionado
  const loadBranches = useCallback(async (r: Repo, preferred?: string) => {
    activeRepo.current = r.id;
    const b = await api<Branch[]>(`/api/branches?repoId=${encodeURIComponent(r.id)}`);
    if (activeRepo.current !== r.id) return;
    setBranches(b);
    setTarget((cur) => cur && b.some((x) => x.name === cur) ? cur : ['develop', 'main', 'master'].find((n) => b.some((x) => x.name === n)) ?? null);
    // Não sobrescreve a escolha do usuário feita enquanto a lista carregava (fetch deixa o carregamento lento).
    setBranch((cur) => cur && b.some((x) => x.name === cur) ? cur
      : preferred && b.some((x) => x.name === preferred) ? preferred : (b.find((x) => x.isCurrent)?.name ?? b[0]?.name ?? null));
  }, []);

  // Fetch silencioso: avisa se o branch escolhido (ou o destino) ganhou commits desde a lista carregada.
  const [notice, setNotice] = useState<{ text: string; color: string }>();
  const [refreshing, setRefreshing] = useState(false);
  const refresh = useCallback(async (r: Repo, current: Branch[], watch: (string | null)[]) => {
    setRefreshing(true);
    try {
      const res = await api<{ branches: Branch[]; warning?: string }>('/api/branches/refresh', { repoId: r.id });
      if (activeRepo.current !== r.id) return;
      const before = new Map(current.map((b) => [b.name, b.sha]));
      const moved = watch.filter((n): n is string => !!n).filter((n) => {
        const now = res.branches.find((b) => b.name === n)?.sha;
        return before.has(n) && now && before.get(n) !== now;
      });
      setBranches(res.branches);
      if (res.warning) setNotice({ text: res.warning, color: 'yellow' });
      else if (moved.length) setNotice({ text: `Commits novos em ${moved.join(', ')}. Lista atualizada; o teste vai usar o commit mais recente.`, color: 'blue' });
      else setNotice({ text: `Branches atualizados às ${new Date().toLocaleTimeString('pt-BR')}.`, color: 'teal' });
    } catch (e) { setNotice({ text: String((e as Error).message), color: 'yellow' }); }
    finally { setRefreshing(false); }
  }, []);
  const repoId = repo?.id;
  useEffect(() => {
    if (repo && branches.length) refresh(repo, branches, [branch, target]);
    // roda uma vez por repositório carregado
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [repoId, branches.length > 0]);

  useEffect(() => {
    api<Config>('/api/config').then(async (c) => {
      setConfig(c);
      const last = c.repos.find((r) => r.id === c.lastRepoId) ?? c.repos[0];
      if (last) {
        const list = last.projects ?? c.projects ?? [];
        setCatalog(list); setProjects(list.slice(0, 1));
        setRepo(last); setUrl(last.url); await loadBranches(last, c.lastBranch);
      }
    }).catch((e) => setError(String(e.message ?? e)));
  }, [loadBranches]);

  const run = async (fn: () => Promise<void>) => {
    setBusy(true); setError(undefined);
    try { await fn(); } catch (e) { setError(String((e as Error).message)); } finally { setBusy(false); }
  };

  const selectRepo = async (r: Repo, list: string[]) => {
    setRepo(r); setUrl(r.url); setResolved(undefined);
    setCatalog(list); setProjects(list.slice(0, 1));
    setBranches([]); setBranch(null); setNotice(undefined); setJob(undefined); setRunError(undefined);
    await loadBranches(r);
  };
  const switchRepo = (id: string | null) => {
    const r = config?.repos.find((x) => x.id === id);
    if (r && r.id !== repo?.id) run(() => selectRepo(r, r.projects ?? config?.projects ?? []));
  };
  // Depois de cadastrar, relê a config (lista de repositórios e projetos de cada um).
  const openRegistered = async (r: Repo) => {
    const c = await api<Config>('/api/config');
    setConfig(c);
    const saved = c.repos.find((x) => x.id === r.id) ?? r;
    await selectRepo(saved, saved.projects ?? []);
  };

  const resolve = () => run(async () => {
    const r = await api<Resolve>('/api/repos/resolve', { url });
    setResolved(r);
    setFolder(r.candidates[0]?.path ?? r.defaultFolder);
  });

  const register = () => run(async () => {
    await openRegistered(await api<Repo>('/api/repos', { url, sourcePath: folder }));
  });

  const [clone, setClone] = useState<{ percent?: number | null; message: string }>();
  const startClone = () => run(async () => {
    const job = await api<{ id: string; state: string; percent?: number | null; message: string }>('/api/repos/clone', { url, folder });
    let j = job;
    setClone(j);
    while (j.state === 'running') {
      await new Promise((res) => setTimeout(res, 700));
      j = await (await fetch(`/api/clone/${job.id}`)).json();
      setClone(j);
    }
    if (j.state === 'error') throw new Error(j.message);
    setClone(undefined);
    await openRegistered(await api<Repo>('/api/repos', { url, sourcePath: folder }));
  });

  type Job = { id: string; branch: string; sha: string; targetSha?: string; fetchWarning?: string; state: string; stage: string; percent?: number | null; elapsedSeconds: number; results: Record<string, string>; apps?: { project: string; kind: string; pid: number; url: string | null; httpsUrl?: string | null; warning?: string | null }[]; log: string[] };
  type MergeChk = { clean: boolean; ahead: number; behind: number; conflicts: { path: string; lastAuthor: string; url?: string | null }[]; details: string; branchUrl?: string | null };
  const [chk, setChk] = useState<MergeChk>();
  useEffect(() => {
    setChk(undefined);
    if (mode !== 'mrg' || !repo || !branch || !target) return;
    api<MergeChk>('/api/merge-check', { repoId: repo.id, branch, target }).then(setChk).catch((e) => setError(String(e.message)));
  }, [mode, repo, branch, target]);
  const [job, setJob] = useState<Job & { check?: MergeChk; mergeResults?: Record<string, string>; report?: string }>();
  const [runError, setRunError] = useState<string>();
  const [running, setRunning] = useState(false);
  const execute = async () => {
    if (!repo || !branch) return;
    setRunning(true); setRunError(undefined); setJob(undefined); setStopped(false);
    try {
      const { id } = await api<{ id: string }>('/api/jobs', { repoId: repo.id, branch, projects, target: mode === 'mrg' ? target : undefined, profileId: profileId ?? undefined, confirmProd: profile?.env === 'Producao' ? confirmProd : undefined });
      let j: NonNullable<typeof job>;
      do {
        j = await api<NonNullable<typeof job>>(`/api/jobs/${id}`);
        setJob({ ...j, log: j.log ?? [] });
        if (j.state === 'queued' || j.state === 'running') await new Promise((res) => setTimeout(res, 1000));
      } while (j.state === 'queued' || j.state === 'running');
      if (j.state === 'error') setRunError(j.stage || 'O teste falhou. Veja o log abaixo.');
    } catch (e) { setRunError(String((e as Error).message)); }
    finally { setRunning(false); }
  };

  const data = useMemo(() => branches.map((b) => ({
    value: b.name,
    label: `${b.name}${b.isCurrent ? '  (em uso no seu clone)' : ''}${b.localOnly ? '  [só local]' : ''} · ${new Date(b.lastCommit).toLocaleDateString('pt-BR')} · ${b.author} · ${b.sha}`,
  })), [branches]);
  const onProjects = (v: string[]) => v.length > 0 && setProjects(v);
  const hasClone = (resolved?.candidates.length ?? 0) > 0;

  return (
    <AppShell navbar={{ width: 200, breakpoint: 'sm' }} padding="md">
      <AppShell.Navbar p="sm">
        <Title order={4} mb="md">PR<Text span c="blue" inherit>Tester</Text></Title>
        <NavLink label="Novo teste" leftSection={<IconFlask size={16} />} active={view === 'test'} onClick={() => setView('test')} />
        <NavLink label="Ajustes" leftSection={<IconSettings size={16} />} active={view === 'settings'} onClick={() => setView('settings')} />
        <Stack gap={2} mt="auto">
          {upd?.dev
            ? <Text size="xs" c="dimmed">Modo desenvolvimento</Text>
            : upd?.releaseBase && upd.current
              ? <Text size="xs" c="dimmed" component="a" href={`${upd.releaseBase}${upd.current}`} target="_blank" rel="noreferrer" td="underline" title="Ver o que mudou nesta versão">Versão {upd.current} · o que mudou</Text>
              : <Text size="xs" c="dimmed">Versão {upd?.current ?? '…'}</Text>}
          {upd?.dev ? null : upd?.available
            ? (upd.releaseBase
              ? <Text size="xs" c="blue" component="a" href={`${upd.releaseBase}${upd.latest}`} target="_blank" rel="noreferrer" td="underline" title="Ver o que mudou na nova versão">Nova: {upd.latest} · o que mudou</Text>
              : <Text size="xs" c="blue">Nova: {upd.latest}</Text>)
            : <>
                <Button size="compact-xs" variant="subtle" w="fit-content" loading={checking} disabled={checking} onClick={checkUpdate}>{checking ? 'Buscando...' : 'Buscar atualização'}</Button>
                {upd?.error
                  ? <Text size="xs" c="red">{upd.error}</Text>
                  : upd?.latest && <Text size="xs" c="dimmed">Você está na última versão{checkedAt ? ` (verificado às ${checkedAt})` : ''}.</Text>}
              </>}
        </Stack>
      </AppShell.Navbar>
      <AppShell.Main>
        {updError && <Alert color="red" mb="md" title="Falha ao atualizar" withCloseButton onClose={() => setUpdError(undefined)}>{updError}</Alert>}
        {upd?.available && (
          <Alert color="blue" mb="md" title={`Nova versão ${upd.latest} disponível (atual ${upd.current})`}>
            <Group justify="space-between" wrap="nowrap">
              <Text size="sm">{updating ? updStage : 'Suas configurações e perfis são mantidos.'}</Text>
              <Button size="xs" loading={updating} onClick={applyUpdate}>Atualizar agora</Button>
            </Group>
          </Alert>
        )}
        {view === 'settings' ? <Settings onChanged={loadProfiles} /> : (
        <Stack maw={760}>
          <Card withBorder><Stack>
            <Text size="xs" c="dimmed" tt="uppercase">1 · Repositório e branches</Text>
            {(config?.repos.length ?? 0) > 0 && (
              <Select label="Repositório" allowDeselect={false} disabled={running || busy} value={repo?.id ?? null} onChange={switchRepo}
                data={config?.repos.map((r) => ({ value: r.id, label: r.id })) ?? []} />
            )}
            <Group align="end" wrap="nowrap">
              <TextInput style={{ flex: 1 }} label="Link do repositório" placeholder="https://github.com/org/repo.git" value={url} onChange={(e) => { setUrl(e.currentTarget.value); setResolved(undefined); }} />
              <Button onClick={resolve} loading={busy} disabled={!url.trim()} variant="light">Localizar</Button>
            </Group>

            {repo && !resolved && (
              <Group gap="xs"><IconCheck size={16} color="var(--mantine-color-teal-5)" /><Text size="sm">Usando <Text span ff="monospace" inherit>{repo.sourcePath}</Text></Text></Group>
            )}

            {resolved && (
              <Alert color={hasClone ? 'teal' : 'blue'} title={hasClone ? 'Clone encontrado' : 'Primeiro uso: onde salvar?'}>
                <Stack gap="xs">
                  {hasClone
                    ? <Text size="sm">Vou reaproveitar este clone, sem baixar nada de novo e sem alterá-lo.</Text>
                    : <Text size="sm" c="dimmed">Ainda não há clone. Pasta sugerida abaixo; vou baixar o repositório (~1,4 GB) nela.</Text>}
                  <TextInput value={folder} onChange={(e) => setFolder(e.currentTarget.value)} />
                  {clone && (
                    <Stack gap={4}>
                      <Progress value={clone.percent ?? 100} animated={clone.percent == null} />
                      <Text size="xs" c="dimmed">{clone.message}</Text>
                    </Stack>
                  )}
                  <Group>
                    <Button onClick={hasClone ? register : startClone} loading={busy} disabled={!folder}>{hasClone ? 'Usar este clone' : 'Baixar nesta pasta'}</Button>
                    <Button variant="subtle" onClick={() => setResolved(undefined)} disabled={busy}>Cancelar</Button>
                  </Group>
                </Stack>
              </Alert>
            )}

            {error && <Alert color="red">{error}</Alert>}
            {busy && <Loader size="xs" />}
            {notice && <Alert color={notice.color}>{notice.text}</Alert>}
            <Group justify="flex-end">
              <Button size="xs" variant="subtle" loading={refreshing} disabled={!repo} onClick={() => repo && refresh(repo, branches, [branch, target])}>Buscar últimas alterações (branch e destino)</Button>
            </Group>
            <Group grow>
              <Select label="Branch a testar" searchable data={data} value={branch} onChange={(v) => { setBranch(v); if (repo) refresh(repo, branches, [v, target]); }} disabled={!repo} />
              <Select label="Branch destino do merge" searchable data={data} value={target} onChange={(v) => { setTarget(v); if (repo) refresh(repo, branches, [branch, v]); }} disabled={!repo} />
            </Group>
          </Stack></Card>

          <Card withBorder><Stack>
            <Text size="xs" c="dimmed" tt="uppercase">2 · O que testar</Text>
            <SegmentedControl value={mode} onChange={setMode} data={[{ value: 'iso', label: 'Somente o branch (isolado)' }, { value: 'mrg', label: 'Isolado + merge com destino' }]} />
            {mode === 'mrg' && !chk && <Text size="xs" c="dimmed">Simulando merge…</Text>}
            {chk && (
              <Alert color={chk.clean ? 'teal' : 'red'} title={chk.clean ? 'Merge limpo' : `Conflito em ${chk.conflicts.length} arquivo(s)`}>
                <Text size="xs">
                  {chk.branchUrl ? <a href={chk.branchUrl} target="_blank" rel="noreferrer">{branch}</a> : branch}
                  : {chk.ahead} à frente, {chk.behind} atrás de {target}.
                </Text>
                {chk.conflicts.map((c) => (
                  <Text key={c.path} size="xs" ff="monospace">
                    {c.url ? <a href={c.url} target="_blank" rel="noreferrer">{c.path}</a> : c.path} · {c.lastAuthor}
                  </Text>
                ))}
              </Alert>
            )}
          </Stack></Card>

          <Card withBorder><Stack>
            <Text size="xs" c="dimmed" tt="uppercase">3 · Projetos (sempre pelo menos 1)</Text>
            {catalog.length === 0 && <Text size="sm" c="dimmed">Nenhum projeto cadastrado. Informe o nome do .csproj (sem extensão) abaixo.</Text>}
            <Chip.Group multiple value={projects} onChange={onProjects}>
              <Group>{catalog.map((p) => <Chip key={p} value={p}>{p}</Chip>)}</Group>
            </Chip.Group>
            <Group align="end" gap="xs">
              <TextInput size="xs" label="Adicionar projeto" placeholder="MeuProjeto.Web" value={newProject} onChange={(e) => setNewProject(e.currentTarget.value)} />
              <Button size="xs" variant="light" disabled={!newProject.trim()} onClick={async () => { const n = newProject.trim(); await saveCatalog([...catalog, n]); setProjects((p) => [...p, n]); setNewProject(''); }}>Adicionar</Button>
              <Button size="xs" variant="subtle" color="red" disabled={projects.length === 0} onClick={() => saveCatalog(catalog.filter((x) => !projects.includes(x)))}>Remover selecionados da lista</Button>
            </Group>
            <Badge variant="light" w="fit-content">{projects.length} selecionado(s)</Badge>
          </Stack></Card>

          <Card withBorder><Stack gap="xs">
            <Text size="xs" c="dimmed" tt="uppercase">4 · Banco (opcional)</Text>
            <Select placeholder="Padrão: Conexao.xml do branch" clearable data={profiles.map((p) => ({ value: p.id, label: `${p.name} · ${p.env}` }))} value={profileId} onChange={(v) => { setProfileId(v); setConfirmProd(false); }} />
            {profile && <Badge color={envColor(profile.env)} w="fit-content">{profile.env} · {profile.instancia}/{profile.banco}</Badge>}
            {profile?.env === 'Producao' && <Chip checked={confirmProd} onChange={setConfirmProd} color="red">Confirmo usar o banco de PRODUÇÃO</Chip>}
          </Stack></Card>

          <Button size="md" leftSection={<IconPlayerPlay size={18} />} disabled={!branch || !repo || projects.length === 0 || (profile?.env === 'Producao' && !confirmProd)} loading={running} onClick={execute}>
            Executar teste · {projects.length} projeto(s) · {mode === 'iso' ? 'isolado' : 'isolado + pós-merge'}
          </Button>
          {runError && <Alert color="red" title="Não foi possível executar o teste">{runError}</Alert>}
          {job && (
            <Card withBorder><Stack gap="xs">
              <Group justify="space-between">
                <Text size="sm" fw={500}>{job.branch} · {job.sha}{job.targetSha ? ` → ${target} · ${job.targetSha}` : ''}</Text>
                <Badge color={job.state === 'error' ? 'red' : job.state === 'done' ? 'teal' : 'blue'}>{job.state}</Badge>
              </Group>
              <Progress value={job.percent ?? 100} animated={job.state === 'running'} color={job.state === 'error' ? 'red' : undefined} />
              <Text size="xs" c="dimmed">{job.stage} · {Math.round(job.elapsedSeconds)}s</Text>
              {job.fetchWarning && <Alert color="yellow">{job.fetchWarning}</Alert>}
              {job.apps?.map((a) => (
                <Group key={a.pid} gap="xs">
                  <Badge variant="light">{a.project}</Badge>
                  {a.url ? <>
                    <Button component="a" href={a.url} target="_blank" size="xs" variant="light">{a.project} · HTTP ({a.url})</Button>
                    {a.httpsUrl && <Button component="a" href={a.httpsUrl} target="_blank" size="xs" variant="light" color="teal">{a.project} · HTTPS ({a.httpsUrl})</Button>}
                  </> : <Text size="xs">janela aberta (pid {a.pid})</Text>}
                  {a.warning && <Text size="xs" c="orange">Atenção: {a.warning}</Text>}
                </Group>
              ))}
              {!running && !!job.apps?.length && (stopped
                ? <Alert color="teal" py={4}>Tudo parado: aplicativos encerrados.</Alert>
                : <Button size="xs" color="red" variant="light" w="fit-content" loading={stopping} onClick={async () => {
                    setStopping(true);
                    try { await fetch('/api/stop', { method: 'POST' }); setStopped(true); } finally { setStopping(false); }
                  }}>Parar tudo (encerrar aplicativos)</Button>)}
              {job.report && (
                <Stack gap={4}>
                  <Text size="xs" c="dimmed">Relatório do teste (revise, copie e envie ao dev):</Text>
                  <Text component="pre" size="xs" ff="monospace" style={{ whiteSpace: 'pre-wrap', margin: 0 }}>{job.report}</Text>
                  <Button size="xs" variant="light" w="fit-content" onClick={() => navigator.clipboard.writeText(job.report ?? '')}>Copiar</Button>
                </Stack>
              )}
              <Text component="pre" size="xs" ff="monospace" mah={240} style={{ overflow: 'auto', margin: 0 }}>{job.log.join('\n')}</Text>
            </Stack></Card>
          )}
          {config && !repo && <Text size="sm" c="dimmed">Cole o link do repositório e clique em Localizar.</Text>}
        </Stack>
        )}
      </AppShell.Main>
    </AppShell>
  );
}
