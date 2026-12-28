import { Badge, Group, Text } from '@mantine/core';

export type Pull = { number: number; title: string; url: string; author: string; draft: boolean; state: 'open' | 'closed' | 'merged'; createdAt: string; branch: string; base: string; headSha: string; conflict?: boolean | null };
export type PullsInfo = { configured: boolean; github: boolean; pulls: Pull[]; forks: number; error?: string | null };

type Item = { value: string; label: string };

export type Tested = { repoId: string; branch: string; fullSha?: string | null; outcome: string; approvedAt?: string | null };

/** Situação da PR pelo último teste do branch (o histórico vem do mais novo para o mais antigo). */
export function testBadge(pull: Pull, history: Tested[]) {
  const last = history.find((h) => h.branch === pull.branch);
  if (!last) return { label: 'a testar', color: 'blue' };
  if (last.fullSha !== pull.headSha) return { label: 'commit novo', color: 'orange' };
  if (last.approvedAt) return { label: 'aprovada', color: 'teal' };
  if (last.outcome === 'FALHOU') return { label: 'falhou', color: 'red' };
  return last.outcome === 'subiu' || last.outcome === 'compilou' ? { label: 'testada', color: 'cyan' } : { label: 'com alertas', color: 'yellow' };
}

/** Uma PR por branch: a aberta mais nova; sem aberta, a fechada mais nova. */
export function pullByBranch(pulls: Pull[]) {
  const map = new Map<string, Pull>();
  const rank = (p: Pull) => (p.state === 'open' ? 1 : 0);
  for (const p of pulls) {
    const cur = map.get(p.branch);
    if (!cur || rank(p) > rank(cur) || (rank(p) === rank(cur) && p.createdAt > cur.createdAt)) map.set(p.branch, p);
  }
  return map;
}

function age(date: string) {
  const min = Math.max(0, Math.round((Date.now() - new Date(date).getTime()) / 60000));
  if (min < 60) return `há ${min} min`;
  if (min < 48 * 60) return `há ${Math.floor(min / 60)} h`;
  return `há ${Math.floor(min / 1440)} dias`;
}

/** Grupos do combo: PRs abertas (mais novas primeiro), branches sem PR, PRs encerradas. */
export function groupBranches(branches: { name: string }[], plain: Item[], pulls: Map<string, Pull>) {
  if (pulls.size === 0) return plain;
  // develop/main e destinos de PR não são "encerrados" só porque já saíram numa PR de release.
  const bases = new Set(['develop', 'main', 'master', ...[...pulls.values()].map((p) => p.base)]);
  const names = new Set(branches.map((b) => b.name));
  const open = plain.filter((i) => names.has(i.value) && pulls.get(i.value)?.state === 'open')
    .sort((a, b) => pulls.get(b.value)!.createdAt.localeCompare(pulls.get(a.value)!.createdAt))
    .map((i) => { const p = pulls.get(i.value)!; return { value: i.value, label: `#${p.number} · ${p.title} · ${p.branch} · ${p.author} · ${age(p.createdAt)}` }; });
  const done = (i: Item) => { const p = pulls.get(i.value); return !!p && p.state !== 'open' && !bases.has(i.value); };
  const closed = plain.filter(done).map((i) => { const p = pulls.get(i.value)!; return { value: i.value, label: `${i.value} · #${p.number} ${p.state === 'merged' ? 'mergeada' : 'fechada'}` }; });
  const rest = plain.filter((i) => !done(i) && pulls.get(i.value)?.state !== 'open');
  return [
    { group: `Pull requests abertas (${open.length})`, items: open },
    { group: `Branches sem PR aberta (${rest.length})`, items: rest },
    { group: `PRs fechadas ou mergeadas (${closed.length})`, items: closed },
  ].filter((g) => g.items.length > 0);
}

export function PullOption({ label, pull, history }: { label: string; pull?: Pull; history: Tested[] }) {
  const tested = pull?.state === 'open' ? testBadge(pull, history) : undefined;
  return (
    <Group justify="space-between" wrap="nowrap" w="100%" gap="xs">
      <Text size="sm" style={{ wordBreak: 'break-word' }}>{label}</Text>
      {pull?.state === 'open' && (
        <Group gap={4} wrap="nowrap" style={{ flexShrink: 0 }}>
          {tested && <Badge size="xs" color={tested.color}>{tested.label}</Badge>}
          {pull.draft && <Badge size="xs" color="gray">rascunho</Badge>}
          {pull.conflict && <Badge size="xs" color="red">conflito</Badge>}
        </Group>
      )}
    </Group>
  );
}
