# A8: avisar versão nova e atualizar pelo próprio app

Issue opusdom.desktop #20. Servidor: opusdom.app #1863 (endpoint `GET /api/mobile/v1/aplicativos/atual`). Versão alvo: **0.9.0**. Base: a branch `feat/a7-cliente-na-pesquisa` (0.8.0), que é onde este worktree nasceu.

Pedido do Maicon: "No app Windows, implementa notificação quando existir uma versão nova do app e com opção de atualizar nele mesmo ao clicar em Atualizar → Baixar e Instalar."

## Por que não usar `/publicacao/v1/aplicativos/atuais`

Ela exige a credencial de publicação (`opr_...`), que nunca pode estar num app instalado no computador do cliente. O app usa o endpoint novo do servidor, com o token do usuário logado:

`GET /api/mobile/v1/aplicativos/atual?aplicativo=opusdom-desktop&plataforma=windows`
→ 200 `{"data": {"aplicativo", "plataforma", "versao", "sha256", "tamanho", "notas", "publicada_em", "url"}}`; 404 `{"message"}` sem versão publicada; 422 parâmetro inválido. O endpoint ainda não está no servidor de produção: os testes usam a API simulada, e o app trata 404/422/401/rede como "sem aviso" (silêncio), nunca como erro na cara do usuário.

## Fluxo para o usuário

1. Com sessão ativa, o app consulta a versão ao abrir (depois do login/restauração da sessão) e a cada 6 horas enquanto aberto. Sem rede, sem sessão ou com qualquer falha: não mostra nada e tenta de novo no próximo ciclo.
2. Existindo versão **maior** que `VersaoDoApp.Atual` (comparação SemVer correta: `0.10.0 > 0.9.0`; pré-lançamento `0.9.0-rc.1 < 0.9.0`; versão com formato inválido é ignorada), aparece uma **faixa** no alto da janela principal: "Nova versão X.Y.Z disponível" com os botões **Atualizar**, **Ver novidades** e **Depois**.
3. **Depois** esconde a faixa daquela versão até o app ser aberto de novo (só em memória). Uma versão ainda mais nova reaparece.
4. **Ver novidades** e **Atualizar** abrem o mesmo diálogo: versão instalada e a nova, tamanho legível, data, as notas (texto puro) e os botões **Baixar e instalar** e **Agora não**.
5. **Baixar e instalar**: o diálogo mostra "Baixando… N%" com barra de progresso e botão **Cancelar**; depois "Conferindo o arquivo…"; depois "Abrindo o instalador… o OpusDom Desktop vai fechar e abrir de novo". O app abre o instalador (o Windows pede permissão de administrador) e **encerra**. O instalador atualiza no lugar e reabre o app.
6. Falhas mostram texto claro em pt-BR no próprio diálogo, com **Tentar de novo**: sem rede/download interrompido, "O arquivo baixado não confere com o publicado (SHA-256). Ele foi descartado.", disco cheio, "A permissão do Windows foi recusada. A atualização não foi feita." (UAC cancelado, `Win32Exception` com `NativeErrorCode == 1223`: o app **não** fecha). Nunca mostrar exceção crua, caminho de pasta do usuário nem a URL.
7. **Atualizar fica bloqueado enquanto um envio de pedidos está em andamento** ("Aguarde o envio dos pedidos terminar."), para o app nunca fechar no meio de um envio. Pedidos e cadastros locais não se perdem na atualização: o banco fica fora da pasta do programa e o instalador nunca o toca (spec A5).
8. Janela **Sobre**: linha com o estado ("Você está na versão X", "Nova versão Y disponível") e botão **Verificar atualizações** (consulta na hora; resposta "Você está usando a versão mais recente." quando não há nada).

## Core (`src/Opusdom.Desktop.Core/Atualizacao/`, sem UI)

Siga o estilo e o `ClienteApi` existentes (leia `Api/ClienteApi.cs`, `Conexao/IAgendador.cs`, `Sessao/`, `PastasDoApp.cs`, `VersaoDoApp.cs`, e como o `EnvioDePedidos` expõe "enviando agora").

- `VersaoSemantica`: parse e comparação SemVer (major.minor.patch numéricos, pré-lançamento opcional). Funções puras.
- `InformacaoDaVersao` (record): `Versao`, `Sha256`, `Tamanho`, `Notas`, `PublicadaEm`, `Url`. A consulta **valida**: `Versao` é SemVer, `Sha256` tem 64 hex, `Url` é `https` absoluta; resposta fora disso = ignorada como "sem aviso".
- `ConsultaDeVersao`: chama o endpoint pelo `ClienteApi` (com o token da sessão, como as outras chamadas) e devolve `SemNovidade`, `Disponivel(InformacaoDaVersao)` ou `Indisponivel` (qualquer falha; sem exceção para o chamador).
- `BaixadorDoInstalador`: baixa com `HttpClient` (injetável para teste) para `<pasta de dados>\atualizacoes\opusdom-desktop-<versao>-instalador.exe.parcial`, com progresso (`IProgress<double>`) e cancelamento; confere o tamanho declarado (se informado) e o **SHA-256**; só então renomeia para `.exe` e devolve o caminho. **Regras de segurança**: URL só `https`; **não** enviar o token (`Authorization`) ao host do download; redirecionamento para fora de `https` é recusado; nome do arquivo montado **só** a partir da versão já validada como SemVer (nunca de texto do servidor); no erro ou hash divergente, apagar o `.parcial` e o `.exe`; teto de tamanho (ex.: 500 MB) mesmo que o servidor declare mais; limpar `atualizacoes\` de instaladores antigos ao iniciar o serviço.
- `IExecutorDoInstalador` + `ExecutorDoInstalador`: `Process.Start` com `UseShellExecute = true`, `Verb = "runas"`, argumentos `/S /REABRIR` (instalação silenciosa e reabrir o app). Interface existe para o teste usar um falso.
- `ServicoDeAtualizacao`: máquina de estados observável (`Nenhuma`, `Disponivel`, `Baixando(%)`, `Conferindo`, `Instalando`, `Falhou(mensagem)`), `VerificarAsync()`, `BaixarEInstalarAsync()`, `Depois()`, `Cancelar()`. Verifica ao iniciar a sessão e a cada 6 h pelo `IAgendador` (testável sem esperar). Recusa instalar com envio em andamento. Depois de o executor abrir o instalador com sucesso, dispara o evento `PedidoParaFechar` (o App encerra). Se o executor falhar, volta a `Falhou` e **não** fecha.
- Nada de segredo em log nem em mensagem de erro (token, URL assinada).

## App (`src/Opusdom.Desktop.App`)

- Faixa na `JanelaPrincipal` (view model novo ou extensão do `JanelaPrincipalViewModel` sem inchá-lo: prefira um `AtualizacaoViewModel` próprio), diálogo de atualização e linha na `JanelaSobre`. Identidade: #142D4E, #F5F7FA, #536174, borda #D8E0EA, Open Sans, **sem gradiente e sem sombra**, ícones `StreamGeometry` de traço único no padrão de `Tema/` (um ícone novo de "download/seta para baixo", mesma espessura dos existentes). Texto sem travessão. Faixa discreta (fundo #F5F7FA, borda, texto #142D4E, botão primário #142D4E), não cobre o conteúdo (empurra para baixo).
- Fechar: ao receber `PedidoParaFechar`, encerrar o app de forma limpa (o mesmo caminho do "Sair" do app; confira se há algo a liberar, como o monitor e o agendador) **depois** de o instalador já ter sido aberto.
- Acessibilidade: `AutomationProperties.Name` nos botões, foco inicial em "Baixar e instalar", Esc = "Agora não" (fora do download).

## Instalador (`tools/instalador/*.nsi`, `*.nsh`)

- Aceitar `/REABRIR` (usar `FileFunc.nsh`: `${GetParameters}`/`${GetOptions}`): quando presente, ao terminar com sucesso, **abrir o app sem privilégio de administrador** (o instalador roda elevado; abrir o executável direto o abriria elevado). Use `Exec '"$WINDIR\explorer.exe" "$INSTDIR\${EXE_PRINCIPAL}"'` (o explorer abre o programa no contexto do usuário). Sem `/REABRIR`, nada muda. Em modo silencioso (`/S`) o instalador continua fechando o app em execução e atualizando no lugar como já faz; nenhuma `MessageBox` sem `/SD`.
- **Nunca** apagar nada fora da pasta do programa (`$LOCALAPPDATA`/`$APPDATA`), como na A5; o teste de texto existente continua valendo.
- O `makensis` não existe na nuvem: o `.nsi` só tem teste de texto aqui (estenda `tools/instalador.test.mjs`: declara o tratamento de `/REABRIR`, usa `explorer.exe`, não contém `Exec` direto do executável do programa elevado). Compilar e instalar de verdade fica para o PC AMD ("Sem prova").

## Testes esperados (xunit; `node --test tools/*.test.mjs`)

Core (sem rede, sem tela):
1. `VersaoSemantica`: tabela exata (`0.10.0 > 0.9.0`; `0.9.0 > 0.9.0-rc.1`; `0.9.0-rc.2 > 0.9.0-rc.1`; igual não é maior; `abc`, `1.2`, `1.2.3.4` inválidas).
2. `ConsultaDeVersao` com API simulada: maior → `Disponivel`; igual/menor → `SemNovidade`; 404, 422, 401, JSON quebrado, `url` `http://`, `sha256` curto, versão inválida → `Indisponivel` sem exceção.
3. `BaixadorDoInstalador` com `HttpMessageHandler` falso: arquivo íntegro vira `.exe`; hash divergente apaga tudo e falha; tamanho divergente falha; `http://` recusado; redirecionamento para `http` recusado; **a requisição de download não leva `Authorization`**; nome do arquivo ignora lixo vindo do servidor (`Versao = "0.9.0"` só); cancelar apaga o `.parcial`; progresso chega a 1,0; teto de tamanho respeitado; limpeza dos antigos.
4. `ServicoDeAtualizacao`: transições; "Depois" some até nova versão maior; envio em andamento bloqueia e libera depois; executor falso lança `Win32Exception(1223)` → `Falhou` com a mensagem de permissão e **sem** `PedidoParaFechar`; sucesso dispara `PedidoParaFechar` uma vez; verificação periódica pelo agendador falso; sem sessão não consulta.
App (Avalonia.Headless): faixa aparece só com versão maior e some em "Depois"; diálogo mostra versão, notas e tamanho; "Baixar e instalar" chama o serviço; barra de progresso e mensagens de falha; botão bloqueado com envio em andamento; "Sobre" mostra o estado e "Verificar atualizações"; capturas de tela (`docs/capturas/a8-faixa.png`, `a8-dialogo.png`, `a8-baixando.png`, `a8-falha.png`, `a8-sobre.png`) com dados fictícios (versão fictícia 0.9.0, "Loja Demonstração", usuária "Ana Souza"), conferidas visualmente (sem texto cortado, sem sombra).

## Sabotagens mínimas (cada uma vermelha e restaurada com `cp`, nunca `git checkout`)
1. Comparar a versão como texto (`"0.10.0" < "0.9.0"`).
2. Não conferir o SHA-256 (aceitar sempre).
3. Anexar `Authorization` à requisição de download.
4. Disparar `PedidoParaFechar` mesmo quando o executor falha (UAC recusado).
5. Permitir instalar com envio em andamento.

## Fora de escopo
Publicar, criar tag ou Release; assinatura Authenticode (sem certificado, o Windows mostrará "editor desconhecido" no pedido de permissão); atualização sem permissão de administrador; atualização diferencial; canal beta; mexer em regra de negócio de qualquer módulo; novos pacotes NuGet (só os de `Directory.Packages.props`); mexer no servidor (é a #1863, outro subagente).

## Versão e CHANGELOG
Quem integra (o coordenador) sobe para **0.9.0** e escreve a seção do CHANGELOG. **Você não mexe em `Directory.Build.props` nem em `CHANGELOG.md`.**

## Validação e entrega
`dotnet build -c Release` e `dotnet test -c Release` (nuvem: `dotnet-sdk-10.0` já instalado) e `node --test tools/*.test.mjs`. Números reais: avisos e erros do build, testes por projeto (passou/falhou/pulado), saída. Antes de codar: `git rev-parse --show-toplevel` tem de ser `/home/user/wt-a8`, e a base tem de conter o commit da spec (`git log` mostra o 0.8.0 do A7 abaixo). Trabalhe só neste worktree (caminhos absolutos). Devolva commits na branch `feat/a8-atualizacao` (sem push, sem PR), as cinco sabotagens, o que ficou de fora e decisões fora do óbvio.

## Sem prova (esperado)
Instalador não compilado nem executado (sem `makensis`); UAC, reabertura do app, download real do Spaces e SmartScreen só no PC AMD; endpoint do servidor ainda não em produção.
