import { useState } from 'react';
import { ActionIcon, Anchor, Code, Modal, NavLink, Stack, Table, Text, Title, Group, Box } from '@mantine/core';
import { IconHelp } from '@tabler/icons-react';
import Markdown from 'react-markdown';
import remarkGfm from 'remark-gfm';
import manual from '../../docs/02-manual-uso-local.md?raw';

/** O manual é a fonte única: cada "## Título" vira um tópico da Ajuda e de um botão "?". */
const sections = manual.split(/^## /m).slice(1).map((part) => {
  const end = part.indexOf('\n');
  return { title: part.slice(0, end).trim(), body: part.slice(end + 1).trim() };
});

export function ManualText({ children }: { children: string }) {
  return (
    <Markdown remarkPlugins={[remarkGfm]} components={{
      p: ({ children }) => <Text size="sm" mb="xs">{children}</Text>,
      a: ({ href, children }) => <Anchor href={href} target="_blank" rel="noreferrer">{children}</Anchor>,
      li: ({ children }) => <li style={{ fontSize: 'var(--mantine-font-size-sm)' }}>{children}</li>,
      code: ({ children }) => <Code>{children}</Code>,
      table: ({ children }) => <Table withTableBorder mb="xs" fz="sm">{children}</Table>,
      thead: ({ children }) => <Table.Thead>{children}</Table.Thead>,
      tbody: ({ children }) => <Table.Tbody>{children}</Table.Tbody>,
      tr: ({ children }) => <Table.Tr>{children}</Table.Tr>,
      th: ({ children }) => <Table.Th>{children}</Table.Th>,
      td: ({ children }) => <Table.Td>{children}</Table.Td>,
    }}>{children}</Markdown>
  );
}

/** Botão "?" que abre o passo a passo de um tópico do manual. */
export function HelpTip({ topic }: { topic: string }) {
  const [open, setOpen] = useState(false);
  const section = sections.find((s) => s.title === topic);
  return (
    <>
      <ActionIcon variant="subtle" size="sm" radius="xl" aria-label={`Ajuda: ${topic}`} title={`Como fazer: ${topic}`} onClick={() => setOpen(true)}>
        <IconHelp size={16} />
      </ActionIcon>
      <Modal opened={open} onClose={() => setOpen(false)} title={topic} size="lg">
        <ManualText>{section?.body ?? 'Tópico não encontrado no manual.'}</ManualText>
      </Modal>
    </>
  );
}

export default function Help() {
  const [active, setActive] = useState(sections[0]?.title);
  const section = sections.find((s) => s.title === active);
  return (
    <Group align="start" wrap="nowrap" maw={1000}>
      <Stack gap={0} w={220} style={{ flexShrink: 0 }}>
        {sections.map((s) => <NavLink key={s.title} label={s.title} active={s.title === active} onClick={() => { setActive(s.title); window.scrollTo(0, 0); }} />)}
      </Stack>
      <Box style={{ flex: 1, minWidth: 0 }}>
        <Title order={4} mb="sm">{section?.title}</Title>
        <ManualText>{section?.body ?? ''}</ManualText>
      </Box>
    </Group>
  );
}
