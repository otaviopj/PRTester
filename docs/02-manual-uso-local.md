# Manual de uso do PRTester

> Fonte única: este arquivo é o menu **Ajuda** e o **?** de cada tela. Mudou comportamento, tela ou configuração, mude aqui no mesmo trabalho (ver `AGENTS.md`). Os títulos `##` são usados pela tela: ao renomear um, ajuste o `topic` no front (há teste que confere).

## Visão geral

O PRTester testa um branch sem abrir o Visual Studio: baixa o que há de novo, compila, sobe o app, roda os testes, simula o merge e gera um relatório. Ele nunca altera o seu clone.

| Menu | Para quê |
|---|---|
| Novo teste | escolher repositório, branch, projetos e banco, e executar |
| Histórico | últimos 50 testes, com relatório e comentário |
| Diagnóstico | o que falta instalar na máquina |
| Ajustes | bancos, cifra, integrações, armazenamento e backup |
| Ajuda | este manual |

**Primeira vez, na ordem:** 1) Diagnóstico; 2) cadastrar o repositório; 3) rodar um branch conhecido; 4) só depois configurar banco e integrações.

## Requisitos

| Item | Para quê | Obrigatório |
|---|---|---|
| Windows 10/11 | IIS Express, WPF e serviços só existem no Windows | sim |
| Git 2.40+ | baixar e comparar branches | sim |
| Visual Studio 2019/2022 ou Build Tools | compilar .NET Framework | sim, para .NET Framework |
| .NET Framework Developer Pack | referências das versões net4x | para .NET Framework |
| IIS Express | subir projetos web .NET Framework | para web |
| .NET SDK | compilar, rodar e testar .NET moderno | para .NET moderno |
| ~5 GB livres, mais o tamanho do clone | pasta de compilação | sim |

O menu **Diagnóstico** confere cada item e mostra o link de download ou o comando `winget`. O PRTester não instala nada sozinho. Docker não é necessário.

## Repositório

1. Em **Link do repositório**, cole a URL de clone (`https://github.com/empresa/projeto.git`) e clique **Localizar**.
2. Se aparecer **Clone encontrado**, clique **Usar este clone**. Nada é baixado nem alterado nele.
3. Sem clone, confira a pasta sugerida e clique **Baixar nesta pasta** (exige 3 GB livres). O git usa o login já salvo no seu Windows.
4. Para vários repositórios, repita e alterne no campo **Repositório**. Cada um tem sua lista de projetos, cifra e pasta de trabalho.

Compilar e testar **executa código do repositório** na sua máquina: cadastre só repositórios em que confia.

## Branches e merge

- **Branch a testar:** com o token do GitHub salvo, a lista vem em três grupos: **Pull requests abertas** (as mais novas primeiro, com número, título, autor e idade), **Branches sem PR aberta** e **PRs fechadas ou mergeadas**. Digite para buscar por número, título, branch ou autor. Os selos **rascunho** e **conflito** (com o destino da PR; calculado para as 30 mais novas) aparecem na lista. Escolher um branch com PR preenche o destino com o da PR, e você pode trocar. PRs vindas de fork não aparecem; das fechadas, só as 300 mexidas por último são reconhecidas.
- Sem token a lista é simples, do mais recente para o mais antigo. `[só local]` = existe só no seu clone (não dá para simular merge nem descobrir projetos; faça push).
- **Branch destino do merge:** padrão `develop`, `main` ou `master`.
- **Buscar últimas alterações:** força o fetch. Commits novos aparecem em aviso azul. Todo teste também faz fetch antes de começar.
- **Somente o branch:** testa o branch como está.
- **Isolado + merge:** mostra na hora se há conflito, com o último autor de cada arquivo. Com **Rodar o resultado do merge** marcado (padrão), o PRTester junta o branch com o destino e compila, testa e **abre o app já mergeado**, como vai ficar depois de aceitar a PR; com conflito, nada roda e os arquivos são listados. Desmarcado, ele roda o branch sozinho e só compila o merge numa pasta temporária. Nada é enviado ao repositório.

## Projetos

1. Marque ao menos um projeto.
2. **Descobrir projetos do branch:** lê os `.csproj`. Com a lista vazia, preenche sozinho; com lista montada, sugere os que faltam e você clica para adicionar.
3. Também dá para digitar o nome do `.csproj` (sem extensão) em **Adicionar projeto**.
4. **Lista grande:** o ícone de olho ao lado do projeto o **oculta** (ele sai da seleção e continua na lista). **Mostrar só os selecionados** oculta todos os outros de uma vez. Em **Ocultos (n)** dá para desocultar um ou **Mostrar todos**. Sempre sobra pelo menos um visível. A escolha é salva por repositório.

| Tipo | O que acontece |
|---|---|
| web .NET Framework | IIS Express, botões HTTP e HTTPS |
| ASP.NET Core | roda em `http://localhost` |
| desktop (WPF, WinForms) | abre a janela |
| console ou worker | saída no log; código de saída diferente de zero é erro |
| testes | roda os testes e lista os que falharam |
| serviço Windows | ver a seção Windows Service |
| biblioteca ou mobile | só compila |

No HTTPS o IIS Express usa o certificado de desenvolvimento; se o navegador avisar, confie nele.

## Executar e acompanhar

1. Clique **Executar teste**. **Cancelar teste** interrompe.
2. Etapas: Atualizar → Preparar → Compilar → Testar → Iniciar → Merge (as que se aplicam). A que falhou fica marcada.
3. Abas:
   - **Resumo:** resultado por projeto, abrir o app, parar.
   - **Erros:** por código, com arquivo e linha. Amarelo = falta algo na máquina ou no ambiente (com orientação); vermelho = erro de build. Na dúvida, confira o log.
   - **Log:** saída completa.
   - **Relatório:** texto pronto para copiar, sem caminhos da sua máquina nem senhas em URL. Revise antes de enviar: mensagens de erro podem citar dados do projeto.
4. App que responde HTTP 500 ou não responde em 2 minutos aparece como **Atenção**.
5. Se o build falhar e houver branch destino, o PRTester compila o mesmo projeto no destino e diz se o erro **já existia**.

## Aprovar o teste

O teste vale para um commit específico. Se o dev enviar algo depois, o que você testou não é mais o que está na PR.

1. Rode o teste (de preferência **Isolado + merge**) e use o app.
2. O PRTester confere o remoto a cada minuto enquanto o resultado está na tela; **Conferir commits novos** faz na hora. Commit novo aparece em vermelho, com autor, mensagem e arquivos. Commit novo no destino aparece em laranja.
3. Deu certo? Clique **Aprovei o teste**. Só vale para teste que passou, com o branch ainda no commit testado. **Desfazer** remove.
4. Na lista de PRs os selos mostram: **a testar**, **testada**, **aprovada**, **falhou**, **com alertas** ou **commit novo** (pelos últimos 50 testes deste PC).

A aprovação fica só neste PC: não aprova a PR no GitHub e não impede o dev de enviar commits.

## Aceitar a PR

É a única ação do PRTester que **altera o repositório no GitHub**, e só acontece com o seu clique e uma confirmação.

1. O token do GitHub precisa de **Contents: Read and write** (ver **Token do GitHub**).
2. No resultado do teste (ou no Histórico), clique **Aceitar a PR…**. O PRTester mostra o que já está certo e o que falta.
3. **Branch atrás do destino?** Clique **Atualizar branch**: o GitHub junta o destino no branch da PR. O dev precisa fazer `git pull` antes de continuar, e você precisa **testar de novo**.
4. Com tudo verde, clique **Aceitar (squash)** e confirme o número, o título e o destino.

Só libera com: PR aberta e fora de rascunho; teste em **Isolado + merge** com o destino da PR e **Rodar o resultado do merge**; teste passou e você clicou **Aprovei o teste**; branch e destino iguais aos testados; branch atualizado; e o GitHub liberando o merge (revisões e verificações obrigatórias continuam valendo, mesmo que o token seja de administrador). Se um commit chegar entre a conferência e o merge, o GitHub recusa.

O branch não é apagado. Merge queue e PRs empilhadas não são tratadas: nesses casos, use o site.

Para fechar a brecha de o destino mudar no último segundo, um administrador pode ligar no GitHub a regra **Require branches to be up to date before merging** no destino.

## Rodando agora

Mostra tudo que está no ar, de todos os repositórios. **Parar** encerra um repositório; **Parar tudo** encerra todos. Apps de repositórios diferentes rodam juntos; a compilação é uma por vez. Um novo teste encerra antes os apps do mesmo repositório. Dois branches do mesmo repositório não rodam juntos.

## Perfil de banco

Sem perfil, o app usa o `Conexao.xml` do próprio branch. **Cuidado:** pode ser um banco compartilhado ou de produção.

**Criar (Ajustes → Bancos):**
1. **Nome** e **Ambiente** (Local, Teste, Homologacao, Producao).
2. **Instância SQL:** o conteúdo de `<InstanciaSQL>` (ex.: `localhost\SQLEXPRESS` ou `servidor.database.windows.net`).
3. **Banco** e **Usuário**.
4. **Senha:** o valor de `<SenhaDB>` como está no XML. Se o seu projeto cifra a senha e você quer digitar em texto normal, configure a **Cifra de senha** e marque "cifrar com a rotina do projeto".
5. **Salvar perfil** e depois **Testar conexão**.

**Usar:** em Novo teste, seção 4, escolha o perfil. Produção exige marcar a confirmação. Se o projeto não tiver `Conexao.xml` com `<Produto>`, o teste falha em vez de iniciar com outro banco. O perfil não passa de um teste para o outro.

A senha é protegida por DPAPI neste usuário do Windows e nunca volta para a tela.

## Importar Conexao.xml

1. Em Ajustes → Bancos, clique **Importar de um Conexao.xml do clone**.
2. Escolha a conexão (instância / banco · arquivo).
3. Ajuste o **Nome do perfil** e o **Ambiente** e clique **Importar**.

O seu clone é só lido e a senha não aparece na tela. Confira o ambiente: marque como Producao o que for produção.

## Cifra de senha

Só é necessário se o seu projeto grava o `SenhaDB` cifrado **e** você quer digitar a senha em texto normal, ou testar a conexão.

1. Ache a dll de cifra: normalmente na pasta `bin\Debug` de um projeto compilado.
2. Ajustes → **Cifra de senha** → **Enviar dll**. O PRTester reconhece a classe e os métodos.
3. Digite a **Chave** usada pelo projeto (quem mantém o projeto informa).
4. **Salvar cifra**.

A dll fica só em `%LOCALAPPDATA%\PRTester\cipher\` (fora do repositório e do backup; em outro PC, envie de novo). A chave é protegida por DPAPI. **Remover** apaga tudo. Envie só dll em que confia: ela é executada.

**Campos avançados** (quando a rotina não é reconhecida): classe com namespace, método que cifra, método que decifra e, se houver, o campo estático que recebe a chave. Também é possível usar a dll compilada no próprio projeto e ler a chave de uma constante.

## Token do GitHub

Serve para listar as PRs no campo **Branch a testar**, comentar na PR e, se você quiser, aceitá-la.

1. Abra https://github.com/settings/personal-access-tokens/new (foto → Settings → Developer settings → Personal access tokens → **Fine-grained tokens** → Generate new token).
2. **Token name:** `PRTester`. **Expiration:** escolha um prazo, por exemplo 90 dias.
3. **Resource owner:** a organização dona do repositório (não a sua conta pessoal, se o repositório for da empresa).
4. **Repository access:** *Only select repositories* e marque o repositório.
5. **Permissions → Repository permissions → Pull requests:** *Read and write*.
   - Só se for **aceitar PR** pelo app: também **Contents:** *Read and write*. Essa permissão deixa o token alterar o código: quem não precisa aceitar PR não deve marcar.
6. **Generate token** e copie na hora: ele não aparece de novo.
7. No PRTester: Ajustes → Integrações → cole em **Token do GitHub** → **Salvar integrações**.

Se a organização exigir aprovação, o token fica *pending* até um administrador aprovar. Se a organização não aparecer em Resource owner, ela bloqueia esse tipo de token: fale com o administrador. Nunca cole o token em chat, e-mail ou arquivo do projeto.

## Jira Cloud

Serve para comentar o resultado na task. Só Jira Cloud (`*.atlassian.net`).

1. Abra https://id.atlassian.com/manage-profile/security/api-tokens (entre com a sua conta).
2. Clique **Create API token** — **o sem escopos**. O botão *Create API token with scopes* **não funciona** com o PRTester.
3. Nome: `PRTester`. Escolha a validade (até 365 dias).
4. **Create** e copie na hora: ele não aparece de novo.
5. No PRTester: Ajustes → Integrações:
   - **Jira Cloud:** `https://suaempresa.atlassian.net` (o começo do endereço que você usa no navegador);
   - **E-mail do Jira:** o da sua conta Atlassian;
   - **API token do Jira:** o copiado.
6. **Salvar integrações**.

O comentário sai no seu nome. Trocar o endereço do Jira apaga o token salvo. Quando o token vencer, crie outro.

## Comentar na PR e no Jira

1. No resultado do teste (aba Resumo) ou no Histórico, clique **Comentar na PR ou no Jira…**.
2. Edite a prévia e acrescente suas observações.
3. Marque a **PR** aberta do branch e/ou a **task**. A chave é lida do nome do branch (ex.: `feature/ABC-123-nova-tela`) e pode ser corrigida.
4. **Imagens (evidências):** cole com `Ctrl+V`, arraste para a prévia ou clique **Anexar imagem…**. PNG, JPG ou GIF; até 5, 10 MB cada e 20 MB no total. O **×** remove.
5. **Enviar comentário**. Nada é enviado sem esse clique.

**Imagem na PR** exige o [GitHub CLI](https://cli.github.com) (`winget install --id GitHub.cli -e`): a API do GitHub não aceita anexos. Não precisa fazer login nele, o PRTester usa o token salvo; a conta precisa ter permissão de push no repositório. **Imagem no Jira** não precisa de nada a mais.

Confira se a imagem não mostra senha ou dado pessoal: o texto é sanitizado, a imagem não.

Limites: só github.com e Jira Cloud.

## Windows Service

Para serviços .NET Framework. Worker .NET moderno roda como console, sem instalar.

1. Selecione o projeto marcado como **serviço Windows**.
2. Escolha um **perfil de banco de teste**.
3. Leia o aviso e marque **Entendi, instalar o serviço temporário**.
4. Ao executar, aceite o pedido de administrador do Windows.
5. Ao terminar, clique **Parar** (novo pedido de administrador): o serviço é removido.

**Atenção:** o serviço executa de verdade suas rotinas (envio de e-mail, gravação em banco). Ele roda como `LocalService`, então autenticação integrada do Windows no SQL não vale: use usuário e senha. Se o agente for fechado sem Parar, o quadro Rodando agora avisa que sobrou um serviço. Se não subir, veja o Visualizador de Eventos.

## Armazenamento

Ajustes → Armazenamento mostra o tamanho das pastas. **Limpar bin/obj** libera espaço (recusa com app rodando). Não toca no seu clone.

## Backup

Ajustes → Backup → **Baixar backup**: repositórios, perfis de banco e configuração da cifra. **Não** entram: tokens, dll enviada e histórico. As senhas e a chave só abrem no mesmo usuário e PC; em outra máquina, cadastre de novo.

## Atualizar o PRTester

A versão aparece no rodapé do menu; **Buscar atualização** consulta o GitHub. Quando há versão nova, clique **Atualizar agora**: o app baixa, troca e reabre. Configurações são mantidas. Se falhar, rode o comando de instalação de `01-instalacao.md`.

## Onde ficam os dados

Tudo em `%LOCALAPPDATA%\PRTester\`.

| Item | Conteúdo | Pode apagar? |
|---|---|---|
| `config.json` | repositórios, projetos, último branch | sim (perde preferências) |
| `profiles.json` | perfis de banco (senha com DPAPI) | sim (perde os perfis) |
| `cipher.json` e `cipher\` | configuração, chave e dll de cifra | sim (configurar de novo) |
| `integrations.json` | tokens (DPAPI) | sim (colar de novo) |
| `history.json` | últimos 50 testes | sim |
| `repos\` | espelhos | sim (recriado) |
| `work\` | pasta de compilação | sim, com nada rodando |
| `app\` | o programa | só para desinstalar |

## Problemas comuns

| Sintoma | O que fazer |
|---|---|
| "MSBuild do Visual Studio não encontrado" | ver Diagnóstico e instalar o Visual Studio ou Build Tools |
| Build falha em pacote NuGet | conferir VPN e rede; ver o log |
| "Perfil de banco não aplicado" | o projeto não tem `Conexao.xml` com `<Produto>`; desmarque o perfil se ele não usa banco |
| Testar conexão falha na senha | o valor está cifrado e falta configurar a cifra, ou foi digitado em texto sem marcar "cifrar" |
| Cifra: "não encontrada compilada" | envie a dll, ou compile o projeto |
| GitHub: token recusado ou não encontrado | conferir validade, repositório marcado e aprovação da organização |
| Jira: token recusado | usar token **sem escopos** e o e-mail da conta certa |
| "Permissão de administrador negada" | aceitar o pedido do Windows para instalar ou remover o serviço |
| Porta 5099 ocupada | já há um PRTester aberto |
| Pasta `work\...` "não é do PRTester" | o app não mexe nela; apague manualmente |

## Desenvolvimento

Para rodar a partir do código: .NET 10 SDK e Node 20+, depois `dotnet run --project src/PRTester.Agent` e abrir http://127.0.0.1:5099. Front alterado: `cd web; npm run build`. O agente só escuta no próprio PC.
