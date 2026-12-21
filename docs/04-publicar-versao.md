# Publicar uma nova versão (mantenedor)

O release é gerado pelo GitHub Actions (`.github/workflows/release.yml`) quando você envia uma **tag** `vX.Y.Z`. Os testers recebem o aviso "Atualizar agora" no app.

## Passo a passo
1. Garanta que está na `main`, atualizada e com tudo commitado:
   ```powershell
   git checkout main
   git pull
   git status        # deve estar limpo
   ```
2. Rode os testes localmente (opcional, o workflow também roda):
   ```powershell
   dotnet test PRTester.slnx
   ```
3. Escolha a versão (semântica): `v1.0.1` correção, `v1.1.0` funcionalidade nova, `v2.0.0` mudança incompatível.
4. Crie e envie a tag:
   ```powershell
   git tag v1.0.1
   git push origin v1.0.1
   ```
5. Acompanhe em **GitHub → Actions → release**. Leva alguns minutos.
6. Ao terminar, em **Releases** aparecem `PRTester-win-x64.zip`, `PRTester-win-x64.zip.sha256` e as notas geradas automaticamente.
7. Confira: abra o PRTester numa máquina com versão anterior; o aviso azul "Nova versão" deve aparecer (a consulta é cacheada por 1 hora; reinicie o app para forçar).

## Regras
- A tag **precisa** começar com `v` e ter três números (`v1.2.3`). O app compara a versão numérica; tag fora desse padrão não é vista como atualização.
- A versão nova precisa ser **maior** que a instalada, senão ninguém recebe o aviso.
- O repositório precisa ser **público**, senão `install.ps1` e a atualização exigem login.
- Nunca reutilize nem mova uma tag já publicada. Para corrigir, publique a próxima versão.
- O workflow grava a versão e o repositório no executável (`-p:Version`, `-p:UpdateRepo`); não edite versão em arquivo.

## Se algo falhar
- Workflow vermelho: abra o log em Actions. Causa comum: teste quebrado ou `npm ci` sem `package-lock.json` commitado.
- Tag errada enviada: apague o release e a tag, depois publique de novo com número novo:
  ```powershell
  gh release delete v1.0.1 --yes
  git push origin :refs/tags/v1.0.1
  git tag -d v1.0.1
  ```
- Release ruim já distribuído: publique uma versão maior com a correção (quem já atualizou só avança).

## Primeira publicação
Antes da primeira tag, o `install.ps1` não funciona (não há release). Publique `v1.0.0` logo após o primeiro push.

## Segurança
Quem controla a conta e o repositório controla o que os testers instalam. Use 2FA e ative proteção da branch `main`. O instalador confere o SHA256 do zip, mas o hash vem do próprio release.
