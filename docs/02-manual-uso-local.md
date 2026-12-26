# Manual de uso: cenário local (padrão)

> Manter atualizado. Mudou comportamento, tela ou endpoint → atualizar este arquivo no mesmo trabalho (ver `AGENTS.md`).
> Estado: reflete o que já está implementado (fatias 1–3). Itens marcados **[planejado]** ainda não existem.

## 1. Requisitos
| Item | Para quê |
|---|---|
| Windows 10/11 | WPF e IIS Express só rodam em Windows |
| Git 2.40+ | fetch, worktree, `merge-tree` |
| Visual Studio 2019/2022 (qualquer edição, ou Build Tools) | MSBuild dos projetos net48 |
| IIS Express | sobe projetos web (.csproj) |
| .NET 10 SDK | só para compilar/rodar o PRTester a partir do código |
| ~5 GB livres (+1,4 GB no primeiro clone) | worktree ~2,3 GB + clone |

Docker **não** é necessário.

## 2. Iniciar
```powershell
cd <pasta onde baixou o PRTester>
dotnet run --project src/PRTester.Agent
```
Abrir http://127.0.0.1:5099. O agente só escuta no próprio PC (`127.0.0.1`).
Front alterado: `cd web; npm run build` (gera `src/PRTester.Agent/wwwroot`).
Uso diário: atalho **PRTester** na área de trabalho (ver `01-instalacao.md`). Backup/restauração: Ajustes → Backup.

## 3. Primeiro uso
1. Cole o link do repositório (`https://github.com/acme/demo.git`) → **Localizar**.
2. Clone encontrado → **Usar este clone** (nada é baixado nem alterado nele).
   Sem clone → **Baixar nesta pasta** (sugestão `Documents\Repos\<projeto>`, ou `<dono>-<projeto>` se a pasta já estiver ocupada; barra de progresso real; exige 3 GB livres).
3. O PRTester cria um espelho em `%LOCALAPPDATA%\PRTester\repos\` (só leitura sobre o seu clone).

4. **Vários repositórios:** cadastre quantos quiser e alterne no campo **Repositório**. Cada um tem sua própria lista de projetos, espelho e pasta de trabalho. Repositórios de donos diferentes com o mesmo nome não se misturam. Apps de **repositórios diferentes rodam ao mesmo tempo**; a compilação é uma por vez. O quadro **Rodando agora** mostra tudo que está no ar, com Parar por repositório e Parar tudo. Dois branches do mesmo repositório não rodam juntos.

## 4. Testar uma demanda
1. **Branch a testar**: lista do mais recente para o mais antigo; digite para buscar. `[só local]` = existe só no seu clone.
2. **Branch destino do merge** (padrão `develop`) e modo **Isolado + merge**: ao escolher, o PRTester simula o merge (N1, instantâneo) e mostra "Merge limpo" ou os arquivos em conflito com o último autor. Ao executar, o branch roda isolado e, se o merge for limpo, o resultado do merge é montado num worktree temporário e **compilado** (N2/N3); o temporário é apagado ao fim. Um **relatório** copiável aparece no painel. Limites: branch só local não simula (faça push); o app pós-merge ainda não é executado, só compilado **[planejado]**.
3. **Projetos**: marque 1 ou mais (sempre ≥ 1).
3.1. **Descobrir projetos:** o PRTester lê os `.csproj` do branch. Com a lista vazia, preenche sozinho; com lista montada, sugere os que faltam. Bibliotecas e projetos mobile não entram. Branch só local não é lido.
3.2. **O que acontece com cada tipo:** web .NET Framework → IIS Express; ASP.NET Core → `dotnet` em porta local (só HTTP); desktop (WPF/WinForms) → abre a janela; console/worker → saída no log, e código de saída diferente de zero é erro; projeto de testes → roda os testes e lista os que falharam. .NET moderno usa `dotnet build`; .NET Framework usa o MSBuild do Visual Studio. Worker .NET moderno (mesmo com suporte a Windows Service) roda como console.
4. **Executar teste**. Etapas: worktree → restore → build → iniciar.
5. Web: botão **Abrir http://localhost:5xxxx/** (porta livre 51000–51999). WPF: a janela abre sozinha.
6. **Parar** encerra os apps. Novo teste também encerra o anterior do mesmo repositório, **antes** de compilar (app aberto travaria os arquivos). Se o teste falhar no meio, os apps que ele já tinha aberto são encerrados. Mantém a pasta de trabalho principal (bin/obj), então rodar de novo é rápido; só apaga o worktree temporário de merge, se tiver sobrado. Para liberar espaço use Ajustes → Armazenamento.
7. Todo teste faz **fetch** antes: usa o commit mais recente do branch e do destino. Os dois SHAs aparecem no card e no relatório. Sem rede, segue com aviso "pode estar desatualizado".
9. A versão instalada aparece no rodapé do menu lateral; **Buscar atualização** consulta o GitHub na hora.
8. Ao abrir a tela, a lista faz fetch sozinha; se o branch escolhido ganhou commits, aparece aviso azul. Botão **Atualizar lista (fetch)** força.


**Projetos web:** cada projeto aparece com dois botoes, `HTTP` e `HTTPS`, com o nome do projeto e a URL. O HTTPS usa o certificado de desenvolvimento do IIS Express (confie nele se o navegador avisar); sem ele o projeto sobe so em HTTP.

**App no ar ou com erro:** depois de iniciar um projeto web, o PRTester chama a página. HTTP 5xx ou falta de resposta em 2 minutos aparecem como **Atenção** no card e no relatório.

**Relatório:** todo teste gera um relatório copiável, com ou sem merge, com sucesso ou falha: commit, perfil de banco, resultado por projeto e os erros de compilação. Caminhos da sua máquina e senhas em URL são removidos. Revise antes de enviar: mensagens de erro podem citar dados do projeto.

**Autor do branch:** a lista mostra quem fez o primeiro commit do branch (normalmente quem abriu o PR). **Parar tudo** encerra os aplicativos e mostra a confirmacao na tela.

## 4.1 Acompanhar o resultado
- **Etapas:** Atualizar → Preparar → Compilar → Iniciar (→ Merge). A etapa que falhou fica marcada.
- **Abas:** *Resumo* (resultado por projeto, abrir app, Parar tudo), *Erros*, *Log* e *Relatório*.
- **Erros:** resumidos por código, com arquivo e linha, sem repetição (até 30 linhas de erro por teste). Amarelo = falta algo na máquina ou no ambiente (com orientação e, quando há, link e comando); vermelho = erro de build. A classificação cobre os códigos mais comuns; na dúvida, confira o log.
- **Histórico** (menu lateral): os últimos 50 testes, com o relatório de cada um. Fica em `%LOCALAPPDATA%\PRTester\history.json` e não entra no backup.
- **Diagnóstico** (menu lateral): confere Git, MSBuild, ferramentas web, Developer Pack do .NET Framework, IIS Express, .NET SDK e disco, com link de download ou comando `winget`. O PRTester não instala nada sozinho. Falta de item obrigatório aparece na tela de novo teste.
- **Tema:** claro ou escuro, no rodapé do menu; o padrão é escuro.

## 4.2 Comentar na PR e no Jira
1. Ajustes → **Integrações**: token do GitHub (fine-grained, só no repositório, *Pull requests: read and write*) e, para o Jira Cloud, endereço `https://suaempresa.atlassian.net`, e-mail e API token. Tokens ficam com DPAPI e não entram no backup.
2. No resultado do teste (aba Resumo) ou no Histórico: **Comentar na PR ou no Jira…**. Aparece a prévia editável; acrescente suas evidências.
3. Marque a PR aberta do branch e/ou a task (chave lida do nome do branch, editável) e clique **Enviar comentário**. Nada é enviado sem esse clique.

Limites: só github.com e Jira Cloud; anexos (prints) não são enviados.

**Windows Service (.NET Framework):** marque a confirmação na tela; o PRTester pede administrador (UAC), instala um serviço temporário `PRTester_*` sob a conta LocalService, inicia e remove ao parar (novo pedido de administrador). O serviço **executa de verdade** suas rotinas com o banco do `Conexao.xml`. Como LocalService, a autenticação integrada do Windows no SQL não vale: use usuário e senha. Se sobrar um serviço (agente fechado sem Parar), o quadro Rodando agora avisa.

**Cancelar teste:** botão durante a execução. **Comparação com o destino:** se o build falhar e houver branch destino, o PRTester compila o mesmo projeto no destino e informa se o erro já existia.

## 5. Banco de dados
- Padrão: o `Conexao.xml` do próprio branch (hoje aponta para o Azure SQL do projeto).
- WPF: copia o `Conexao.xml` versionado em outro projeto do mesmo branch.
- **Cuidado:** isso usa o banco do `Conexao.xml`. Não teste fluxos que gravam dados em banco de produção.
- **Perfis de banco (Ajustes → Bancos):** nome, ambiente (Local/Teste/Homologacao/Producao), instância, banco, usuário e senha (valor de `SenhaDB` do Conexao.xml; guardada com DPAPI, nunca volta para a tela). No "Novo teste", seção 4, escolha o perfil; o `Conexao.xml` do worktree é sobrescrito (web e WPF). No próximo teste, e em **Parar tudo**, o git restaura o XML versionado e o PRTester apaga os `Conexao.xml` das pastas `bin`, então um perfil nunca passa para o teste seguinte. Se o projeto não tiver `Conexao.xml` com `<Produto>`, o teste **falha** em vez de iniciar com outro banco. Perfil de **Produção** exige marcar a confirmação.
- **Testar conexão** (Ajustes → Bancos): abre a conexão com o perfil, usando a cifra do repositório selecionado, se configurada. Sem cifra, a senha vai como está no perfil.
- **Importar de um Conexao.xml:** lê os `Conexao.xml` do seu clone (sem alterar) e cria o perfil; a senha não aparece na tela.
- **Cifra do projeto** (opcional, Ajustes, por repositório): **Enviar dll** → o PRTester reconhece a classe e os métodos → digite a **chave** → **Salvar cifra**. Depois é só digitar a senha em texto normal no perfil e marcar "cifrar com a rotina do projeto". A dll fica apenas em `%LOCALAPPDATA%\PRTester\cipher\` (fora do repositório e do backup; em outro PC, envie de novo); a chave é protegida por DPAPI e não volta para a tela. **Remover** apaga configuração, chave e dll. Em **Campos avançados** dá para ajustar classe, métodos e campo da chave, ou usar uma dll compilada no próprio projeto e ler a chave de uma constante. Reconhecimento: métodos que recebem e devolvem texto, com nomes de cifrar e decifrar (chave em campo estático ou segundo parâmetro). Envie só dll em que você confia: ela é executada na sua máquina.
- **[planejado]** banco de teste a partir de `.bak`.
- **Ajustes → Armazenamento:** mostra tamanho de worktree/espelho e o botão "Limpar bin/obj" (recusa com app rodando).

## 6. Onde ficam os dados
| Caminho | Conteúdo | Pode apagar? |
|---|---|---|
| `%LOCALAPPDATA%\PRTester\config.json` | repositórios, último branch | sim (perde preferências) |
| `%LOCALAPPDATA%\PRTester\history.json` | últimos 50 testes e relatórios | sim (perde o histórico) |
| `%LOCALAPPDATA%\PRTester\repos\` | espelhos | sim (recriado) |
| `%LOCALAPPDATA%\PRTester\work\` | worktree de build (~2,3 GB) | sim, com nada rodando |

**Backup:** Ajustes → Backup (repositórios, perfis de banco e cifra). Tokens e histórico não entram.

## 7. Problemas comuns
| Sintoma | Causa / ação |
|---|---|
| "MSBuild do Visual Studio não encontrado" | instalar VS ou Build Tools; o PRTester varre `C:\Program Files*\Microsoft Visual Studio\` |
| "Espaço insuficiente" | liberar disco (≥ 3 GB para clonar) |
| Build falha em pacote NuGet | checar VPN/rede; ver log no painel |
| "Perfil de banco não aplicado" | o projeto não tem `Conexao.xml` com `<Produto>`; desmarque o perfil se ele não usa banco |
| Porta 5099 ocupada | outro agente aberto; encerrar `PRTester.Agent.exe` |
| Pasta `work\...` "não é do PRTester" | pasta sem `.prtester`; o app não mexe, apague manualmente |
