import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { Alert, AppShell, Badge, Button, Card, Chip, Group, Loader, NavLink, Progress, useComputedColorScheme, useMantineColorScheme, SegmentedControl, Checkbox, ActionIcon, Anchor, Select, Stack, Text, TextInput, Title } from '@mantine/core';
import { IconCheck, IconEyeOff, IconFlask, IconHelp, IconHistory, IconMoon, IconPlayerPlay, IconSettings, IconStethoscope, IconSun } from '@tabler/icons-react';
import Settings, { type Profile, envColor } from './Settings';
import JobPanel, { type Job, type MergeChk } from './JobPanel';
import Diagnostics, { type Requirement } from './Diagnostics';
import History from './History';
import Running from './Running';
import Help, { HelpTip } from './Help';
import { groupBranches, pullByBranch, PullOption, type PullsInfo, type Tested } from './pulls';

type Branch = { name: string; sha: string; lastCommit: string; author: string; isCurrent: boolean; localOnly?: boolean };
type Repo = { id: string; name: string; url: string; sourcePath: string; mirrorPath: string; projects?: string[] | null; hidden?: string[] | null };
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
  const { setColorScheme } = useMantineColorScheme();
  const scheme = useComputedColorScheme('dark');
  const [requirements, setRequirements] = useState<Requirement[]>();
  const [checkingReq, setCheckingReq] = useState(false);
  const [reqError, setReqError] = useState<string>();
  const loadRequirements = useCallback(async () => {
    setCheckingReq(true); setReqError(undefined);
    try { setRequirements(await api<Requirement[]>('/api/diagnostics')); }
    catch (e) { setReqError(String((e as Error).message)); }
    finally { setCheckingReq(false); }
  }, []);
  useEffect(() => { loadRequirements(); }, [loadRequirements]);
  const missing = requirements?.filter((r) => !r.ok && r.required) ?? [];
  useEffect(() => { api<typeof upd>('/api/update').then(setUpd).catch(() => undefined); }, []);
  const [catalog, setCatalog] = useState<string[]>([]);
  const [projects, setProjects] = useState<string[]>([]);
  const [newProject, setNewProject] = useState('');
  const [hidden, setHidden] = useState<string[]>([]);
  const [showHidden, setShowHidden] = useState(false);
  const visible = catalog.filter((p) => !hidden.includes(p));
  type Found = { name: string; path: string; kind: string; framework?: string | null };
  const [found, setFound] = useState<Found[]>([]);
  const [discovering, setDiscovering] = useState(false);
  const [discoverNote, setDiscoverNote] = useState<string>();
  const kindText: Record<string, string> = { web: 'web', desktop: 'desktop', console: 'console', worker: 'worker', library: 'biblioteca', test: 'testes', mobile: 'mobile', service: 'serviço Windows' };
  const [confirmServices, setConfirmServices] = useState(false);
  const [showSuggestions, setShowSuggestions] = useState(false);
  const usable = (list: Found[]) => [...new Set(list.filter((p) => p.kind !== 'library' && p.kind !== 'mobile' && /^[A-Za-z0-9._][A-Za-z0-9._ -]*$/.test(p.name)).map((p) => p.name))];
  // hide omitido mantém os ocultos. Nunca fica tudo oculto nem tudo desmarcado.
  const saveCatalog = (list: string[], hide?: string[]) => run(async () => {
    if (!repo) return;
    const saved = await api<string[]>('/api/projects', { repoId: repo.id, projects: list, hidden: hide });
    let off = (hide ?? hidden).filter((x) => saved.includes(x));
    if (off.length >= saved.length) off = [];
    const shown = saved.filter((x) => !off.includes(x));
    setCatalog(saved); setHidden(off);
    setProjects((p) => { const kept = p.filter((x) => shown.includes(x)); return kept.length ? kept : shown.slice(0, 1); });
    setConfig((c) => c && { ...c, repos: c.repos.map((r) => r.id === repo.id ? { ...r, projects: saved, hidden: off } : r) });
  });
  const [view, setView] = useState<'test' | 'history' | 'diagnostics' | 'settings' | 'help'>('test');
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

  const [pullsInfo, setPullsInfo] = useState<PullsInfo>();
  const [history, setHistory] = useState<Tested[]>([]);
  const loadPulls = useCallback(async (r: Repo) => {
    api<Tested[]>('/api/history').then((h) => { if (activeRepo.current === r.id) setHistory(h.filter((x) => x.repoId === r.id)); }).catch(() => undefined);
    try {
      const info = await api<PullsInfo>(`/api/pulls?repoId=${encodeURIComponent(r.id)}`);
      if (activeRepo.current === r.id) setPullsInfo(info);
    } catch (e) { if (activeRepo.current === r.id) setPullsInfo({ configured: true, github: true, pulls: [], forks: 0, error: String((e as Error).message) }); }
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
      void loadPulls(r);
      if (res.warning) setNotice({ text: res.warning, color: 'yellow' });
      else if (moved.length) setNotice({ text: `Commits novos em ${moved.join(', ')}. Lista atualizada; o teste vai usar o commit mais recente.`, color: 'blue' });
      else setNotice({ text: `Branches atualizados às ${new Date().toLocaleTimeString('pt-BR')}.`, color: 'teal' });
    } catch (e) { setNotice({ text: String((e as Error).message), color: 'yellow' }); }
    finally { setRefreshing(false); }
  }, [loadPulls]);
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
        setCatalog(list); setHidden(last.hidden ?? []); setProjects(list.filter((p) => !last.hidden?.includes(p)).slice(0, 1));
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
    setCatalog(list); setHidden(r.hidden ?? []); setShowHidden(false); setProjects(list.filter((p) => !r.hidden?.includes(p)).slice(0, 1));
    setPullsInfo(undefined);
    setBranches([]); setBranch(null); setFound([]); setDiscoverNote(undefined); setNotice(undefined); setJob(undefined); setRunError(undefined);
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

  const [chk, setChk] = useState<MergeChk>();
  useEffect(() => {
    setChk(undefined);
    if (mode !== 'mrg' || !repo || !branch || !target) return;
    api<MergeChk>('/api/merge-check', { repoId: repo.id, branch, target }).then(setChk).catch((e) => setError(String(e.message)));
  }, [mode, repo, branch, target]);
  const [job, setJob] = useState<Job>();
  const [runError, setRunError] = useState<string>();
  const [jobId, setJobId] = useState<string>();
  const [running, setRunning] = useState(false);
  const [runMerged, setRunMerged] = useState(true);
  const execute = async () => {
    if (!repo || !branch) return;
    setRunning(true); setJobId(undefined); setRunError(undefined); setJob(undefined);
    try {
      const { id } = await api<{ id: string }>('/api/jobs', { repoId: repo.id, branch, projects, target: mode === 'mrg' ? target : undefined, runMerged: mode === 'mrg' ? runMerged : undefined, profileId: profileId ?? undefined, confirmProd: profile?.env === 'Producao' ? confirmProd : undefined, confirmServices: needsService ? confirmServices : undefined });
      let j: Job;
      setJobId(id);
      do {
        j = await api<Job>(`/api/jobs/${id}`);
        setJob({ ...j, log: j.log ?? [] });
        if (j.state === 'queued' || j.state === 'running') await new Promise((res) => setTimeout(res, 1000));
      } while (j.state === 'queued' || j.state === 'running');
      if (j.state === 'error') setRunError(j.stage || 'O teste falhou. Veja o log abaixo.');
    } catch (e) { setRunError(String((e as Error).message)); }
    finally { setRunning(false); void loadPulls(repo); }
  };

  // Lê os .csproj do branch; acrescenta à lista os que ainda não estão (bibliotecas ficam de fora: o build já as compila).
  const discover = useCallback(async (r: Repo, b: string, current: string[]) => {
    setDiscovering(true); setDiscoverNote(undefined);
    try {
      const list = await api<Found[]>(`/api/projects/discover?repoId=${encodeURIComponent(r.id)}&branch=${encodeURIComponent(b)}`);
      if (activeRepo.current !== r.id) return;
      setFound(list);
      const added = usable(list).filter((n) => !current.includes(n));
      // Lista vazia: preenche sozinho. Lista já montada: só sugere.
      if (added.length && current.length === 0) {
        const saved = await api<string[]>('/api/projects', { repoId: r.id, projects: added });
        setCatalog(saved); setProjects((p) => p.length ? p : saved.slice(0, 1));
        setConfig((c) => c && { ...c, repos: c.repos.map((x) => x.id === r.id ? { ...x, projects: saved } : x) });
      }
      setDiscoverNote(!added.length ? (list.length ? 'Nenhum projeto novo neste branch.' : 'Nenhum .csproj neste branch.')
        : current.length === 0 ? `${added.length} projeto(s) adicionado(s).` : `${added.length} projeto(s) fora da lista: clique para adicionar.`);
    } catch (e) { setDiscoverNote(String((e as Error).message)); }
    finally { setDiscovering(false); }
  }, []);
  // Repositório sem lista: descobre sozinho.
  useEffect(() => {
    setShowSuggestions(false); setConfirmServices(false);
    if (repo && branch && !branches.find((b) => b.name === branch)?.localOnly) discover(repo, branch, catalog);
    // roda quando o repositório ou o branch mudam
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [repoId, branch]);

  const data = useMemo(() => branches.map((b) => ({
    value: b.name,
    label: `${b.name}${b.isCurrent ? '  (em uso no seu clone)' : ''}${b.localOnly ? '  [só local]' : ''} · ${new Date(b.lastCommit).toLocaleDateString('pt-BR')} · ${b.author} · ${b.sha}`,
  })), [branches]);
  const pulls = useMemo(() => pullByBranch(pullsInfo?.pulls ?? []), [pullsInfo]);
  const branchData = useMemo(() => groupBranches(branches, data, pulls), [branches, data, pulls]);
  // Voltou para a tela de teste: o token pode ter sido salvo em Ajustes e há PRs novas.
  useEffect(() => {
    if (view === 'test' && repo && activeRepo.current === repo.id) void loadPulls(repo);
    // só ao trocar de tela
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [view]);
  // Branch com PR aberta: o destino do merge é o destino da PR.
  const prBase = branch && pulls.get(branch)?.state === 'open' ? pulls.get(branch)!.base : undefined;
  const appliedBase = useRef<string>(undefined);
  useEffect(() => { appliedBase.current = undefined; }, [repoId, branch]);
  useEffect(() => {
    if (!prBase || appliedBase.current === prBase || !branches.some((b) => b.name === prBase)) return;
    appliedBase.current = prBase; setTarget(prBase);
  }, [repoId, branch, prBase, branches]);
  const needsService = projects.some((p) => found.find((f) => f.name === p)?.kind === 'service') || !!runError?.includes('Windows Service');
  const onProjects = (v: string[]) => v.length > 0 && setProjects(v);
  const hasClone = (resolved?.candidates.length ?? 0) > 0;

  return (
    <AppShell navbar={{ width: 200, breakpoint: 'xs' }} padding="md">
      <AppShell.Navbar p="sm">
        <Title order={4} mb="md">PR<Text span c="blue" inherit>Tester</Text></Title>
        <NavLink label="Novo teste" leftSection={<IconFlask size={16} />} active={view === 'test'} onClick={() => setView('test')} />
        <NavLink label="Histórico" leftSection={<IconHistory size={16} />} active={view === 'history'} onClick={() => setView('history')} />
        <NavLink label="Diagnóstico" leftSection={<IconStethoscope size={16} />} active={view === 'diagnostics'} onClick={() => setView('diagnostics')}
          rightSection={missing.length ? <Badge size="xs" color="red">{missing.length}</Badge> : null} />
        <NavLink label="Ajuda" leftSection={<IconHelp size={16} />} active={view === 'help'} onClick={() => setView('help')} />
        <NavLink label="Ajustes" leftSection={<IconSettings size={16} />} active={view === 'settings'} onClick={() => setView('settings')} />
        <Stack gap={2} mt="auto">
          <Button size="compact-xs" variant="subtle" w="fit-content" leftSection={scheme === 'dark' ? <IconSun size={14} /> : <IconMoon size={14} />} onClick={() => setColorScheme(scheme === 'dark' ? 'light' : 'dark')}>{scheme === 'dark' ? 'Tema claro' : 'Tema escuro'}</Button>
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
        {view === 'settings' ? <Settings onChanged={loadProfiles} repo={repo} />
          : view === 'help' ? <Help />
          : view === 'history' ? <History />
          : view === 'diagnostics' ? <Diagnostics items={requirements} loading={checkingReq} error={reqError} onReload={loadRequirements} /> : (
        <Stack maw={760}>
          {missing.length > 0 && (
            <Alert color="red" title="Falta instalar para rodar testes">
              <Group justify="space-between">
                <Text size="sm">{missing.map((r) => r.name).join(', ')}</Text>
                <Button size="xs" variant="light" color="red" onClick={() => setView('diagnostics')}>Ver como instalar</Button>
              </Group>
            </Alert>
          )}
          <Running refreshKey={`${job?.id}-${job?.state}`} />
          <Card withBorder><Stack>
            <Group gap={4}><Text size="xs" c="dimmed" tt="uppercase">1 · Repositório e branches</Text><HelpTip topic="Repositório" /></Group>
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
                  <Text size="xs" c="dimmed">Compilar e testar executa código deste repositório na sua máquina: cadastre só repositórios em que você confia.</Text>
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
            {pullsInfo?.error && <Alert color="yellow">Não foi possível listar as PRs; mostrando todos os branches. {pullsInfo.error}</Alert>}
            {pullsInfo && pullsInfo.github && !pullsInfo.configured && (
              <Group gap={4}><Text size="xs" c="dimmed">Para separar os branches com PR aberta, salve o token do GitHub em Ajustes.</Text><HelpTip topic="Token do GitHub" /></Group>
            )}
            {!!pullsInfo?.forks && <Text size="xs" c="dimmed">{pullsInfo.forks} PR(s) aberta(s) de fork não aparecem aqui.</Text>}
            <Group grow>
              <Select label="Branch a testar" searchable data={branchData} renderOption={({ option }) => <PullOption label={option.label} pull={pulls.get(option.value)} history={history} />} maxDropdownHeight={420} value={branch} onChange={(v) => { setBranch(v); if (repo) refresh(repo, branches, [v, target]); }} disabled={!repo} />
              <Select label="Branch destino do merge" searchable data={data} value={target} onChange={(v) => { setTarget(v); if (repo) refresh(repo, branches, [branch, v]); }} disabled={!repo} />
            </Group>
            {branch && pulls.get(branch)?.state === 'open' && (
              <Anchor size="xs" href={pulls.get(branch)!.url} target="_blank" rel="noreferrer">Abrir a PR #{pulls.get(branch)!.number} no GitHub (destino: {pulls.get(branch)!.base})</Anchor>
            )}
          </Stack></Card>

          <Card withBorder><Stack>
            <Group gap={4}><Text size="xs" c="dimmed" tt="uppercase">2 · O que testar</Text><HelpTip topic="Branches e merge" /></Group>
            <SegmentedControl value={mode} onChange={setMode} data={[{ value: 'iso', label: 'Somente o branch (isolado)' }, { value: 'mrg', label: 'Isolado + merge com destino' }]} />
            {mode === 'mrg' && <Checkbox checked={runMerged} onChange={(e) => setRunMerged(e.currentTarget.checked)} label="Rodar o resultado do merge (recomendado)" description="Compila, testa e abre o app já com o destino, como vai ficar depois de aceitar a PR." />}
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
            <Group gap={4}><Text size="xs" c="dimmed" tt="uppercase">3 · Projetos (sempre pelo menos 1)</Text><HelpTip topic="Projetos" /></Group>
            {catalog.length === 0 && <Text size="sm" c="dimmed">{discovering ? 'Procurando projetos no branch…' : 'Nenhum projeto na lista. Use "Descobrir projetos" ou informe o nome do .csproj.'}</Text>}
            <Chip.Group multiple value={projects} onChange={onProjects}>
              <Group>{visible.map((p) => {
                const info = found.find((f) => f.name === p);
                return (
                  <Group key={p} gap={2} wrap="nowrap">
                    <Chip value={p}>{p}{info ? ` · ${kindText[info.kind] ?? info.kind}` : ''}</Chip>
                    <ActionIcon size="sm" variant="subtle" color="gray" disabled={visible.length === 1 || busy} aria-label={`Ocultar ${p}`} title={visible.length === 1 ? 'Tem que sobrar um projeto visível' : `Ocultar ${p}`} onClick={() => saveCatalog(catalog, [...hidden, p])}><IconEyeOff size={14} /></ActionIcon>
                  </Group>
                );
              })}</Group>
            </Chip.Group>
            <Group gap="xs">
              <Button size="compact-xs" variant="subtle" disabled={busy || projects.length === 0 || projects.length === visible.length} onClick={() => saveCatalog(catalog, catalog.filter((n) => !projects.includes(n)))}>Mostrar só os selecionados</Button>
              {hidden.length > 0 && <Button size="compact-xs" variant="subtle" color="gray" onClick={() => setShowHidden((v) => !v)}>Ocultos ({hidden.length})</Button>}
            </Group>
            {showHidden && hidden.length > 0 && (
              <Group gap={6}>
                {hidden.map((n) => <Button key={n} size="compact-xs" variant="default" disabled={busy} onClick={() => saveCatalog(catalog, hidden.filter((x) => x !== n))}>Desocultar {n}</Button>)}
                <Button size="compact-xs" variant="light" disabled={busy} onClick={() => saveCatalog(catalog, [])}>Mostrar todos</Button>
              </Group>
            )}
            <Group gap="xs">
              <Button size="xs" variant="light" loading={discovering} disabled={!repo || !branch} onClick={() => { setShowSuggestions(true); if (repo && branch) discover(repo, branch, catalog); }}>Descobrir projetos do branch</Button>
              {(showSuggestions || catalog.length === 0) && discoverNote && <Text size="xs" c="dimmed">{discoverNote}</Text>}
            </Group>
            {showSuggestions && catalog.length > 0 && usable(found).some((n) => !catalog.includes(n)) && (
              <Group gap={6}>
                {usable(found).filter((n) => !catalog.includes(n)).map((n) => (
                  <Button key={n} size="compact-xs" variant="default" onClick={() => saveCatalog([...catalog, n])}>+ {n} · {kindText[found.find((f) => f.name === n)!.kind]}</Button>
                ))}
              </Group>
            )}
            <Group align="end" gap="xs">
              <TextInput size="xs" label="Adicionar projeto" placeholder="MeuProjeto.Web" value={newProject} onChange={(e) => setNewProject(e.currentTarget.value)} />
              <Button size="xs" variant="light" disabled={!newProject.trim()} onClick={async () => { const n = newProject.trim(); await saveCatalog([...new Set([...catalog, n])], hidden.filter((x) => x !== n)); setProjects((p) => [...new Set([...p, n])]); setNewProject(''); }}>Adicionar</Button>
              <Button size="xs" variant="subtle" color="red" disabled={projects.length === 0} onClick={() => saveCatalog(catalog.filter((x) => !projects.includes(x)))}>Remover selecionados da lista</Button>
            </Group>
            <Badge variant="light" w="fit-content">{projects.length} selecionado(s)</Badge>
          </Stack></Card>

          <Card withBorder><Stack gap="xs">
            <Group gap={4}><Text size="xs" c="dimmed" tt="uppercase">4 · Banco (opcional)</Text><HelpTip topic="Perfil de banco" /></Group>
            <Select placeholder="Padrão: Conexao.xml do branch" clearable data={profiles.map((p) => ({ value: p.id, label: `${p.name} · ${p.env}` }))} value={profileId} onChange={(v) => { setProfileId(v); setConfirmProd(false); }} />
            {profile && <Badge color={envColor(profile.env)} w="fit-content">{profile.env} · {profile.instancia}/{profile.banco}</Badge>}
            {profile?.env === 'Producao' && <Chip checked={confirmProd} onChange={setConfirmProd} color="red">Confirmo usar o banco de PRODUÇÃO</Chip>}
          </Stack></Card>

          {needsService && (
            <Alert color="orange" title={<Group gap={4}>Windows Service selecionado<HelpTip topic="Windows Service" /></Group>}>
              <Stack gap="xs">
                <Text size="sm">O PRTester instala um serviço temporário (pede administrador) e o remove ao parar. O serviço executa de verdade o que o código faz (envio de e-mail, gravação em banco) com o Conexao.xml em uso.</Text>
                <Chip checked={confirmServices} onChange={setConfirmServices} color="orange">Entendi, instalar o serviço temporário</Chip>
              </Stack>
            </Alert>
          )}
          <Button size="md" leftSection={<IconPlayerPlay size={18} />} disabled={!branch || !repo || projects.length === 0 || (needsService && !confirmServices) || (profile?.env === 'Producao' && !confirmProd)} loading={running} onClick={execute}>
            Executar teste · {projects.length} projeto(s) · {mode === 'iso' ? 'isolado' : runMerged ? 'resultado do merge' : 'isolado + pós-merge'}
          </Button>
          {running && jobId && <Button size="xs" color="red" variant="outline" w="fit-content" onClick={() => fetch(`/api/jobs/${jobId}/cancel`, { method: 'POST' })}>Cancelar teste</Button>}
          {runError && <Alert color="red" title="Não foi possível executar o teste">{runError}</Alert>}
          {job && <JobPanel key={job.id} job={job} target={target} running={running} onReview={() => repo && loadPulls(repo)} />}
          {config && !repo && <Text size="sm" c="dimmed">Cole o link do repositório e clique em Localizar.</Text>}
        </Stack>
        )}
      </AppShell.Main>
    </AppShell>
  );
}
