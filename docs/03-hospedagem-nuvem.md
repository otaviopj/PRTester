# Hospedagem na nuvem: cenários e instruções

> Manter atualizado. Estado: **nada disto está implementado** (Fase 3). Este documento é o plano de uso e os limites.
> Valores de planos/recursos de provedores (hospedagem compartilhada, Cloudflare) devem ser conferidos no site deles antes de contratar.

## 1. Regra de ouro
O PRTester precisa de **Windows com desktop + Visual Studio/MSBuild + IIS Express + git + acesso à rede/VPN do projeto**. Nenhum hosting compartilhado (hospedagem compartilhada) nem Cloudflare executa isso. Portanto:

- **Build, execução e merge sempre rodam numa máquina Windows sua** (o "agente").
- A nuvem só pode servir **tela, fila e relatórios**; ou apenas **expor** o agente local.

## 2. Cenários
| # | Cenário | O que vai para a nuvem | Esforço | Risco | Recomendação |
|---|---|---|---|---|---|
| A | **Só local** | nada | pronto | mínimo | padrão |
| B | **Cloudflare Tunnel + Access** | nada hospedado; um túnel expõe `127.0.0.1:5099` com login | baixo | médio (exposição) | primeiro passo para acesso remoto |
| C | **Painel central no hospedagem compartilhada ASP.NET** + agente local por *polling* | painel (login, fila, relatórios) em ASP.NET Core | alto | baixo (agente só faz conexão de saída) | fase futura, se houver vários testers |
| D | Front estático no Cloudflare Pages + túnel para a API | só arquivos estáticos | médio | médio | só se quiser URL bonita |
| E | Rodar build/execução no hospedagem compartilhada | — | **inviável** | — | descartado (sem git/VS/IIS Express/WPF/net48 desktop) |

## 3. Cenário B: Cloudflare Tunnel + Access
Pré-requisito: domínio no Cloudflare (conta gratuita serve para Tunnel e Access básico).
1. Instalar `cloudflared` no PC do agente.
2. `cloudflared tunnel login` → `cloudflared tunnel create prtester`.
3. Rota: `prtester.seudominio.com` → `http://127.0.0.1:5099`.
4. **Antes de ligar o túnel:** criar uma *Access application* com política "somente e-mails X". Sem isso, qualquer pessoa com a URL dispara builds no seu PC.
5. Rodar `cloudflared tunnel run prtester` (ou como serviço; o agente continua sendo app de usuário).

Limites: PC precisa estar ligado, logado e na VPN; o agente hoje **não tem login próprio** (ver pendência de token/Host/Origin em `decisions.md`). **Obrigatório** implementar token + checagem de Host/Origin antes de usar este cenário.

## 4. Cenário C: painel no hospedagem compartilhada ASP.NET
Modelo: o agente **liga para fora** (HTTPS) e pergunta "há teste na fila?"; devolve status, log e relatório. Nada entra na sua rede.
- Painel: ASP.NET Core (publicar por Web Deploy/FTP conforme o provedor), login (Identity), fila, histórico, relatórios .md/.html, SQLite ou SQL do plano.
- Agente: ganha modo `--painel <url> --chave <token>`; polling a cada poucos segundos; envia log em lotes.
- Segurança: chave por agente, HTTPS, nenhum comando livre vindo do painel (só `repoId`, `branch`, `projetos`, validados como hoje).
- Apps testados (IIS Express/WPF) continuam acessíveis só no PC do agente; o painel mostra status/relatório, não o app.
Instruções de publicação serão escritas aqui quando o painel existir.

## 5. Decisão sugerida
1. Hoje: A.
2. Se precisar de acesso fora do PC: B (com token no agente primeiro).
3. Se vários testers/relatórios centrais: C.
