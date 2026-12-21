# Decisões
Formato: não editar entradas antigas; substituir por nova e marcar a antiga (ver AGENTS.md §3).

1. Agente nativo Windows (.NET 10) em 127.0.0.1:5099 + SPA; não é serviço (WPF/IIS Express precisam do desktop).
2. UI: React + Mantine, tema escuro, sem login (local).
3. Repositório: modo A (espelho com alternates), clone do usuário só leitura.
4. Worktrees em %LOCALAPPDATA%\PRTester\work; 1 reutilizado + merge efêmero; limite em GB.
5. Banco opcional; perfis em Ajustes, senha com DPAPI; banco de teste na Fase 2.
6. Merge N1/N2/N3 no MVP.
7. Nuvem: build/execução nunca na nuvem (hospedagem compartilhada/Cloudflare não executam VS/IIS Express/WPF). Opções: Cloudflare Tunnel + Access, ou painel central com agente local por polling. Detalhes em docs/03-hospedagem-nuvem.md.
8. Pendência de segurança: token efêmero + checagem Host/Origin na API; obrigatório antes de qualquer exposição via túnel.
10. Merge: N1 `git merge-tree --write-tree` no espelho; N2 merge `--no-commit --no-ff` em worktree efêmero `<repo>-merge`; N3 = build pós-merge (execução pós-merge adiada). Relatório .md no job. Verificado com um branch de teste → develop (limpo, build ok). Caso com conflito ainda sem teste real.
11. Segurança (parcial da #8): `/api` só aceita Host 127.0.0.1/localhost:5099 e Origin local (403 caso contrário). Token efêmero ainda pendente; continua obrigatório antes de túnel.
12. Perfis de banco em profiles.json com senha DPAPI (CurrentUser); overlay em Conexao.xml do worktree; Produção exige confirmação na API e na UI. Projeto marcado SupportedOSPlatform windows.
14. Fetch a cada execução (SHA do branch e do destino registrados no job/relatório; falha de rede = aviso, segue). `/api/branches/refresh` + aviso na UI de commits novos. Parar NÃO apaga o worktree principal (rebuild lento ~30-100 s); só o temporário `<repo>-merge`, também limpo no boot do agente.
13. Token efêmero (resolve a pendência #8 para uso local): gerado a cada início, embutido no index.html (meta), exigido em `/api` via `X-PRTester-Token`. Backup/restore em `/api/backup` e `/api/restore` (config.json + profiles.json). Instalação por `scripts/instalar.ps1` (publish em %LOCALAPPDATA%\PRTester\app + atalho com `--open`). Túnel/nuvem ainda exige Access na frente (docs/03).
9. Documentação (docs/02 e 03) e AGENTS.md são parte da entrega e mudam junto com o código.
15. Distribuição pública: nome PRTester, MIT, sem termos da empresa no repo (projetos vêm da config local projects, pasta padrão Documents\Repos). install.ps1 único (irm|iex) baixa o último release (zip self-contained win-x64 + sha256), instala em %LOCALAPPDATA%\PRTester\app e guarda cópia p/ o botão Atualizar do app (/api/update, /api/update/apply). Release por tag * via GitHub Actions. Repositório precisa ser público (privado exigiria token em cada máquina).
16. Execucao web com HTTP e HTTPS: IIS Express sobe com config propria (%LOCALAPPDATA%\PRTester\iis\<porta>.config, site unico, http 51000-51999 + https 44300-44399 com certificado de desenvolvimento); sem porta/modelo, cai para so HTTP. MSBuild de 64 bits (Bin\amd64) preferido (32 bits estoura memoria em .rpt grande). Autor exibido por branch = autor do primeiro commit do branch (quem abriu o PR), top 60. Em Development a checagem de atualizacao fica desligada. Nao enfraquece R1-R5.
17. Agent.csproj roda 'npm ci' (se faltar node_modules) + 'npm run build' antes do build quando wwwroot/index.html nao existe (wwwroot segue ignorado no git). Release nao muda: o workflow ja gera o front antes. Exige Node/npm no PATH so em clone novo. Nao enfraquece R1-R5.
18. Atualizacao com progresso: o agente nao encerra ao clicar Atualizar; o install.ps1 grava a etapa em %LOCALAPPDATA%\PRTester\update-status.txt (-StatusFile) e a tela le /api/update/status. O script derruba o agente so ao trocar os arquivos; em erro grava 'ERRO: ...', restaura a versao anterior e reabre o app. A tela mostra links de changelog (pagina do release no GitHub) da versao atual e da nova. Nao enfraquece R1-R5.
