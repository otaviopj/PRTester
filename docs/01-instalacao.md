# Instalação

> Manter atualizado (ver `AGENTS.md`).

## Requisitos
Windows 10/11, Git 2.40+, Visual Studio 2019/2022 ou Build Tools (MSBuild) e IIS Express. **O PRTester não precisa de .NET nem Node instalados** (o pacote é self-contained). Para testar projetos .NET moderno é preciso o .NET SDK; o menu **Diagnóstico** mostra o que falta. O passo a passo de uso está no menu **Ajuda** (`02-manual-uso-local.md`).

## Instalar (tester)
Abra o PowerShell e rode:
```powershell
irm https://raw.githubusercontent.com/otaviopj/PRTester/main/install.ps1 | iex
```
O script baixa o último release, confere o SHA256, instala em `%LOCALAPPDATA%\PRTester\app` e cria o atalho **PRTester** na área de trabalho. Não é preciso baixar o projeto nem ter git para isso.

## Atualizar
- Pelo app: ao abrir, ele consulta o último release; se houver versão nova aparece o aviso **Atualizar agora**. Um clique baixa, troca e reabre.
- Manual: rode o comando de instalação de novo.
Configurações, perfis e worktrees em `%LOCALAPPDATA%\PRTester\` são mantidos.

## Publicar uma versão (mantenedor)
1. Ajuste o repositório padrão em `install.ps1` (`-Repo`) se necessário.
2. `git tag v1.0.0 && git push origin v1.0.0`.
3. O workflow `.github/workflows/release.yml` roda os testes, publica self-contained win-x64 e anexa `PRTester-win-x64.zip` e `.sha256` ao release. O repositório é gravado no build (`UpdateRepo`).
4. Repositório precisa ser **público** para a atualização funcionar sem login.

## Desenvolvimento local
`scripts\instalar.ps1` compila a partir do código-fonte (precisa de .NET 10 SDK e Node 20+).

## Desinstalar
Apague o atalho e `%LOCALAPPDATA%\PRTester\app`. Para limpar tudo (inclui worktrees e config), apague `%LOCALAPPDATA%\PRTester`. Faça o backup antes (Ajustes → Backup).

## Segurança local
A API só aceita `127.0.0.1`, Host/Origin locais e o token efêmero que o agente embute na página a cada início. Abra sempre pelo atalho/URL do agente; ferramentas externas (curl) precisam do token da página.
O instalador confere SHA256 do zip, mas quem controla o repositório controla o que é instalado: proteja a conta com 2FA.

## Aviso
Projeto independente, sem vínculo com qualquer empresa. Licença MIT (`LICENSE`).
