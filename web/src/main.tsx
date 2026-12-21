import '@mantine/core/styles.css';
import { StrictMode } from 'react';
import { createRoot } from 'react-dom/client';
import { MantineProvider } from '@mantine/core';
import App from './App';

// Token efêmero da API: o agente embute no index.html; toda chamada /api leva o cabeçalho.
const token = document.querySelector('meta[name="prtester-token"]')?.getAttribute('content') ?? '';
const baseFetch = window.fetch.bind(window);
window.fetch = (input, init) => {
  const headers = new Headers(init?.headers);
  headers.set('X-PRTester-Token', token);
  return baseFetch(input, { ...init, headers });
};

createRoot(document.getElementById('root')!).render(
  <StrictMode>
    <MantineProvider defaultColorScheme="dark">
      <App />
    </MantineProvider>
  </StrictMode>,
);
