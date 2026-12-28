# AGENTS.md

Guia para qualquer agente/pessoa que altere este projeto. Regras abaixo são **definidas** e só mudam pelo protocolo da seção 3.

## 1. Regras invioláveis (R)
- R1. Nunca alterar o repositório alvo nem o clone do usuário: só `fetch` no espelho e worktrees próprios em `%LOCALAPPDATA%\PRTester\`. Única exceção (decisão 29): atualizar o branch e aceitar a PR pela API do GitHub, por clique, com confirmação e tudo reconferido no servidor.
- R2. Git e processos sempre via `ArgumentList`, sem shell livre; nomes de branch/projeto/URL validados.
- R3. A API escuta só em `127.0.0.1`. Exposição externa só com token + Host/Origin + Access (ver `docs/03-hospedagem-nuvem.md`).
- R4. Limpeza automática só toca pastas com marcador `.prtester`, nunca com app rodando.
- R5. Banco é opcional; senhas só com DPAPI; ambiente Produção exige confirmação.
- R6. Uma compilação por vez (um worktree reutilizado por repositório); apps de repositórios diferentes podem rodar juntos, e um novo teste encerra só os do mesmo repositório; merge de teste como commit só no espelho (ou em worktree efêmero apagado ao fim).
- R7. Builds net48 usam o MSBuild do Visual Studio; Docker não é requisito.
- R8. Sem commits automáticos neste projeto: o dono decide quando versionar.

## 2. Estrutura (não mover sem protocolo)
```
src/PRTester.Domain          modelos puros
src/PRTester.Application     interfaces
src/PRTester.Infrastructure  git, msbuild, worktree, run, config
src/PRTester.Agent           minimal API + serve wwwroot
web/                          React + Mantine (build → Agent/wwwroot)
tests/PRTester.Tests         xunit
docs/                         manual (01 instalação, 02 uso local, 03 nuvem)
decisions.md                  decisões numeradas
```
Padrões: net10, Nullable, TreatWarningsAsErrors, Central Package Management, `.slnx`. Arquivos em UTF-8 sem BOM (nunca `Set-Content` do PowerShell 5).

## 3. Protocolo para mudar uma regra ou a estrutura
1. Identificar a regra (R#) ou decisão (`decisions.md` #) afetada.
2. Escrever em `decisions.md` uma nova entrada: o que muda, por quê, riscos, alternativas. **Não editar a antiga**: marcar como "Substituída por #N".
3. Avaliar impacto em segurança (R1–R4) e custo para o usuário; se enfraquece R1–R5, **pedir confirmação explícita ao dono** antes.
4. Atualizar `AGENTS.md`, `docs/` e testes no mesmo trabalho.
Mudança sem esses passos = não aceita.

## 4. Definição de pronto
- `dotnet build` sem avisos, `dotnet test` verde, `npm run build` ok.
- `docs/02-manual-uso-local.md` (e `03` se tocar hospedagem) atualizado **em toda mudança**: é o menu Ajuda do app.
- Campo ou ação que exija configuração ganha um botão **?** (`<HelpTip topic="..." />`) apontando para um título `##` do manual, com passo a passo simples.
- `decisions.md` atualizado quando houver decisão nova.
- Marcar no manual o que é **[planejado]** vs implementado; não afirmar o que não foi verificado.
