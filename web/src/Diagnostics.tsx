import { Alert, Anchor, Button, Card, Code, Group, Loader, Stack, Text, Title } from '@mantine/core';
import { IconAlertTriangle, IconCheck, IconX } from '@tabler/icons-react';
import { Copy } from './JobPanel';
import { HelpTip } from './Help';

export type Requirement = { name: string; purpose: string; ok: boolean; required: boolean; detail?: string | null; url?: string | null; command?: string | null };

export default function Diagnostics({ items, loading, error, onReload }: { items?: Requirement[]; loading: boolean; error?: string; onReload: () => void }) {
  return (
    <Stack maw={760}>
      <Group justify="space-between">
        <Group gap={4}><Title order={4}>Diagnóstico da máquina</Title><HelpTip topic="Requisitos" /></Group>
        <Button size="xs" variant="light" loading={loading} onClick={onReload}>Verificar de novo</Button>
      </Group>
      <Text size="sm" c="dimmed">O PRTester não instala nada sozinho: use o link ou rode o comando e verifique de novo.</Text>
      {error && <Alert color="red">{error}</Alert>}
      {loading && !items && <Loader size="sm" />}
      {items?.map((r) => (
        <Card key={r.name} withBorder padding="sm"><Stack gap={4}>
          <Group gap="xs" wrap="nowrap">
            {r.ok ? <IconCheck size={18} color="var(--mantine-color-teal-6)" />
              : r.required ? <IconX size={18} color="var(--mantine-color-red-6)" />
                : <IconAlertTriangle size={18} color="var(--mantine-color-yellow-6)" />}
            <Text size="sm" fw={600}>{r.name}</Text>
            <Text size="xs" c="dimmed">{r.purpose}{r.required ? ' · obrigatório' : ''}</Text>
          </Group>
          {r.detail && <Text size="xs" c="dimmed" ff="monospace">{r.detail}</Text>}
          {!r.ok && r.url && <Anchor size="sm" href={r.url} target="_blank" rel="noreferrer">Baixar {r.name}</Anchor>}
          {!r.ok && r.command && <><Code block>{r.command}</Code><Copy value={r.command} label="Copiar comando" /></>}
        </Stack></Card>
      ))}
    </Stack>
  );
}
