# PRTester

Ferramenta local para testar branches sem Visual Studio: fetch, build, execução e simulação de merge. Projeto independente, sem vínculo com qualquer empresa (licença MIT).

## Instalar (Windows)
```powershell
irm https://raw.githubusercontent.com/otaviopj/PRTester/main/install.ps1 | iex
```
Detalhes e atualização automática: `docs/01-instalacao.md`.

## Rodar (dev)
1. `cd web && npm install && npm run build` (gera `src/PRTester.Agent/wwwroot`)
2. `dotnet run --project src/PRTester.Agent`
3. Abrir http://127.0.0.1:5099

## Testes
`dotnet test`

## Estrutura
- `src/` Domain, Application, Infrastructure (git, MSBuild, IIS Express), Agent (API + SPA)
- `web/` React 19 + TS + Vite + Mantine
- `docs/` guias de uso (atualizar junto com cada mudança de comportamento)
- `install.ps1` instalador/atualizador; `.github/workflows/release.yml` publica releases por tag `v*`
