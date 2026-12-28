import { useState, type ClipboardEvent, type DragEvent } from 'react';
import { ActionIcon, Alert, Anchor, Button, Checkbox, FileButton, Group, Image, Stack, Text, Textarea, TextInput } from '@mantine/core';
import { call } from './api';
import { HelpTip } from './Help';
import { IconX } from '@tabler/icons-react';

type Targets = { pr?: { number: number; title: string; url: string } | null; prError?: string | null; jiraKey?: string | null; jira: boolean; text: string };

/** Comentar o resultado na PR e/ou no Jira: mostra a prévia editável e só envia no clique. */
export default function Publish({ jobId }: { jobId: string }) {
  const [targets, setTargets] = useState<Targets>();
  const [text, setText] = useState('');
  const [toPr, setToPr] = useState(false);
  const [toJira, setToJira] = useState(false);
  const [key, setKey] = useState('');
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string>();
  const [links, setLinks] = useState<string[]>([]);
  const [images, setImages] = useState<{ name: string; url: string; size: number }[]>([]);

  // Colar, arrastar ou escolher: as imagens ficam só na tela até o clique em Enviar.
  const addImages = async (files: File[]) => {
    const list = [...images];
    let problem: string | undefined;
    for (const f of files) {
      if (!['image/png', 'image/jpeg', 'image/gif'].includes(f.type)) problem = 'Só imagens PNG, JPG ou GIF.';
      else if (list.length >= 5) problem = 'No máximo 5 imagens por comentário.';
      else if (f.size > 10 * 1024 * 1024 || list.reduce((t, i) => t + i.size, f.size) > 20 * 1024 * 1024) problem = 'Até 10 MB por imagem e 20 MB no total.';
      else list.push({
        name: f.name, size: f.size,
        url: await new Promise<string>((ok, fail) => { const r = new FileReader(); r.onload = () => ok(String(r.result)); r.onerror = () => fail(r.error); r.readAsDataURL(f); }),
      });
    }
    setImages(list); setError(problem);
  };
  const paste = (e: ClipboardEvent) => {
    const files = [...e.clipboardData.files];
    if (!files.length) return; // texto cola normalmente
    e.preventDefault(); void addImages(files);
  };
  const drop = (e: DragEvent) => {
    if (!e.dataTransfer.files.length) return;
    e.preventDefault(); void addImages([...e.dataTransfer.files]);
  };

  const run = async (fn: () => Promise<void>) => {
    setBusy(true); setError(undefined);
    try { await fn(); } catch (e) { setError((e as Error).message); } finally { setBusy(false); }
  };
  const prepare = () => run(async () => {
    const t = await call<Targets>(`/api/publish/${jobId}`);
    setTargets(t); setText(t.text); setKey(t.jiraKey ?? ''); setToPr(false); setToJira(false); setLinks([]); setImages([]);
  });
  const send = () => run(async () => {
    const r = await call<{ links: string[]; errors: string[] }>(`/api/publish/${jobId}`, 'POST', { text, prNumber: toPr ? targets?.pr?.number : undefined, jiraKey: toJira ? key : undefined, images: images.map((i) => i.url.slice(i.url.indexOf(',') + 1)) });
    setLinks(r.links);
    if (r.errors.length) setError(r.errors.join(' '));
    // Desmarca o que já foi, para um segundo clique não comentar duas vezes.
    if (r.links.length) { setToPr(false); setToJira(false); if (!r.errors.length) setImages([]); }
  });

  if (!targets) return (
    <Stack gap={4}>
      <Group gap={4}><Button size="xs" variant="light" w="fit-content" loading={busy} onClick={prepare}>Comentar na PR ou no Jira…</Button><HelpTip topic="Comentar na PR e no Jira" /></Group>
      {error && <Alert color="red">{error}</Alert>}
    </Stack>
  );

  return (
    <Stack gap="xs" onPaste={paste} onDrop={drop} onDragOver={(e) => e.preventDefault()}>
      <Textarea label="Prévia do comentário (edite e acrescente evidências)" description="Cole (Ctrl+V) ou arraste imagens aqui." autosize minRows={6} maxRows={18} value={text} onChange={(e) => setText(e.currentTarget.value)} />
      <Group gap="xs" align="start">
        {images.map((i, n) => (
          <div key={n} style={{ position: 'relative' }}>
            <Image src={i.url} alt={i.name} w={96} h={72} fit="cover" radius="sm" />
            <ActionIcon size="xs" color="red" variant="filled" aria-label={`Remover imagem ${n + 1}`} style={{ position: 'absolute', top: 2, right: 2 }} onClick={() => setImages(images.filter((_, x) => x !== n))}><IconX size={12} /></ActionIcon>
          </div>
        ))}
        <FileButton multiple accept="image/png,image/jpeg,image/gif" onChange={(f) => void addImages(f)}>
          {(props) => <Button {...props} size="compact-xs" variant="default">Anexar imagem…</Button>}
        </FileButton>
      </Group>
      {images.length > 0 && <Text size="xs" c="orange">Confira se as imagens não mostram senhas ou dados pessoais antes de enviar.</Text>}
      {targets.pr
        ? <Checkbox checked={toPr} onChange={(e) => setToPr(e.currentTarget.checked)} label={<>PR <Anchor href={targets.pr.url} target="_blank" rel="noreferrer">#{targets.pr.number}</Anchor> {targets.pr.title}</>} />
        : <Text size="xs" c="dimmed">{targets.prError ?? 'Nenhuma PR aberta no GitHub para este branch.'}</Text>}
      {targets.jira
        ? <Group gap="xs" align="center">
            <Checkbox checked={toJira} onChange={(e) => setToJira(e.currentTarget.checked)} label="Task no Jira" />
            <TextInput size="xs" placeholder="ABC-123" value={key} onChange={(e) => setKey(e.currentTarget.value)} />
          </Group>
        : <Text size="xs" c="dimmed">Jira não configurado (Ajustes → Integrações).</Text>}
      <Group>
        <Button size="xs" loading={busy} disabled={!text.trim() || (!toPr && !(toJira && key.trim()))} onClick={send}>Enviar comentário</Button>
        <Button size="xs" variant="subtle" onClick={() => setTargets(undefined)}>Fechar</Button>
      </Group>
      {links.map((l) => <Alert key={l} color="teal" py={4}>Comentado: <Anchor href={l} target="_blank" rel="noreferrer">{l}</Anchor></Alert>)}
      {error && <Alert color="red">{error}</Alert>}
    </Stack>
  );
}
