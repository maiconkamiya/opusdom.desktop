# A0: Fundação do OpusDom Desktop

Fase A0 do plano "OpusDom Desktop para Windows (Pedido de venda offline)" (Claude Doc do projeto). Entrega um app que abre, faz login no
opusdom.app (com verificação em duas etapas), guarda a sessão com segurança, abre de novo sem internet e mostra o estado da conexão. **Sem
pedido, sem cadastros, sem sincronização**: isso vem nas fases A1 a A4. Só mostramos o que existe.

## Decisões já tomadas

- C# / .NET 10, Avalonia 12.1.6, mesmas versões e padrões do Laser Studio (repo `maiconkamiya/laser-studio.app`, pasta local
  `/home/user/laser-studio.app`, em especial `Directory.Build.props`, `Directory.Packages.props`, `global.json`, `tests/Directory.Build.props`,
  `tests/FonteDeVersao.cs`, `src/LaserStudio.App/Tema`, `Program.cs`, `app.manifest`). **Copie e adapte esse esqueleto**, não invente outro.
- Nome do produto: **OpusDom Desktop**. Namespace/prefixo: `Opusdom.Desktop`. Pasta de dados: `%LOCALAPPDATA%\OpusDomDesktop`.
- Pacotes permitidos (os mesmos do PDV Desktop, já aprovados): `Avalonia`, `Avalonia.Desktop`, `Avalonia.Themes.Fluent`, `Avalonia.Headless`,
  `CommunityToolkit.Mvvm`, `Microsoft.Data.Sqlite` (11.0.0), `System.Security.Cryptography.ProtectedData` (11.0.0), `xunit`,
  `xunit.runner.visualstudio`, `Microsoft.NET.Test.Sdk`. Versões iguais às de `/home/user/opusdom.pdv/desktop/avalonia/Directory.Packages.props`.
  Nenhum outro (HTTP é `System.Net.Http`, JSON é `System.Text.Json`).
- O servidor é o opusdom.app; o contrato de login é o da API do app mobile (seção "Contrato de login" abaixo). O app usa `device_name` =
  `OpusDom Desktop ({nome da máquina})`.
- Marca e visual: CLAUDE.md do repo ("Marca"), tema claro apenas, sem gradiente e sem sombra, fonte `Open Sans, Segoe UI, Arial` (embarque do
  arquivo da fonte fica para a fase A5; registre em "Sem prova").

## Estrutura de projetos

```
OpusdomDesktop.sln
Directory.Build.props        net10.0, Nullable, TreatWarningsAsErrors, <Version>0.1.0</Version> (fonte única)
Directory.Packages.props     gestão central, só os pacotes acima
global.json                  igual ao do Laser Studio
src/Opusdom.Desktop.Core     sem referência a Avalonia
src/Opusdom.Desktop.App      WinExe, Avalonia (nome do executável: OpusDomDesktop.exe)
tests/Opusdom.Desktop.Core.Testes
tests/Opusdom.Desktop.App.Testes
CHANGELOG.md                 seção [0.1.0]
README.md                    como compilar e testar (curto)
```

## Contrato de login (API do app mobile do opusdom.app)

Base: `https://opusdom.app` (editável em "Servidor", ver App). Todas as respostas de erro vêm como `{"message": "...", "errors"?: {...}, "codigo"?: "..."}`.

- `POST /api/mobile/v1/login` com `{tenant, email, password, device_name}` (`tenant` = código da empresa, texto). Resposta 200:
  - sem 2FA: `{token, token_type: "Bearer", expires_at: ISO-8601|null, usuario: {id, nome, email}, tenant: {id, nome}}`;
  - com 2FA: `{requer_2fa: true, desafio: "..."}`.
- `POST /api/mobile/v1/login/2fa` com `{desafio, codigo, device_name}`: mesma resposta do login sem 2FA.
- `GET /api/mobile/v1/me` (Bearer): `{usuario: {id, nome, email}, tenant: {id, nome}, permissoes: [string]}`. Chamado logo após o login e a cada
  abertura com internet para renovar o retrato das permissões.
- `POST /api/mobile/v1/logout` (Bearer, 204): revoga o token. Falha de rede ao sair **não** impede sair (o app apaga o local e tenta revogar).
- 401 em qualquer rota autenticada: sessão vencida. O app **não** apaga dados: marca a sessão como "precisa entrar de novo" (A3 usa isso para
  manter a fila de envio).
- 422 do login: mostre `message` ao usuário. 429: "Muitas tentativas, tente em instantes." (respeite `Retry-After` se houver).

## Core

- `VersaoDoApp` (como no Laser Studio, lida da `AssemblyInformationalVersion`).
- `ConfiguracaoDoServidor`: URL base (padrão `https://opusdom.app`; aceita `http://` só para IP/localhost de desenvolvimento), validada e
  normalizada (sem barra final). Persistida na tabela `configuracao` do banco local.
- `ClienteApi` (`System.Net.Http.HttpClient` via `HttpMessageHandler` injetável para teste): `User-Agent: OpusDomDesktop/{versão}`, `Accept:
  application/json`, `Authorization: Bearer` quando há sessão, timeout de 20 s, `Idempotency-Key` opcional por chamada. Traduz respostas em
  `ResultadoApi<T>` (sucesso, `ErroDaApi` com status, mensagem em pt-BR, `codigo`, `errors`; falha de rede/timeout vira `FalhaDeConexao`, nunca
  exceção para a UI). Nenhum segredo (token, senha, código 2FA) entra em mensagem de erro, log ou `ToString`.
- `ServicoDeSessao`: `EntrarAsync(empresa, email, senha)` → `ResultadoDoLogin` (`Concluido(Sessao)`, `Requer2Fa(desafio)`, `Erro`),
  `ConcluirSegundoFatorAsync(desafio, codigo)`, `AtualizarPerfilAsync()` (chama `/me`), `SairAsync()` (revoga, apaga banco e cofre),
  `SessaoAtual` e evento `Alterada`. `Sessao`: `UsuarioId`, `UsuarioNome`, `UsuarioEmail`, `TenantId`, `TenantNome`, `Permissoes`,
  `ExpiraEm`, `Vencida` (bool; verdadeiro após um 401), `PerfilAtualizadoEm`.
- **Uma conta por computador**: com sessão gravada (em dia ou vencida), um login bem sucedido de **outro** usuário ou de **outra** empresa (`usuario.id` ou `tenant.id` diferentes da `SessaoAtual`) é recusado antes de gravar token e sessão, com a mensagem `Este computador está com a conta de {usuário} ({empresa}). Use "Sair" antes de entrar com outra conta.`; o token recebido é descartado (o app tenta revogá-lo com `POST /logout` e ignora falha). Mesma conta troca o token sem apagar nada. Vale para o login e para a segunda etapa. Motivo: nas fases seguintes o banco terá pedidos pendentes de quem entrou antes, que não podem ser enviados com o token de outro usuário.
- `ICofreDeSegredos` (`Gravar(chave, valor)`, `Ler(chave)`, `Apagar(chave)`): implementação `CofreWindowsDpapi` (`ProtectedData`, escopo
  `CurrentUser`, entropia fixa do app, arquivos em `%LOCALAPPDATA%\OpusDomDesktop\cofre\`) e `CofreEmMemoria` para teste. O **token** e
  somente ele vai ao cofre; o banco guarda só um marcador de que há token.
- `BancoLocal` (`Microsoft.Data.Sqlite`): arquivo `dados.db` em `%LOCALAPPDATA%\OpusDomDesktop\` (pasta injetável para teste); migrações
  numeradas e idempotentes em código (tabela `esquema_versao`), uma transação por migração; abre com `PRAGMA journal_mode=WAL` e
  `foreign_keys=ON`. Esta fase cria as tabelas `configuracao` (chave/valor) e `sessao` (uma linha: dados da `Sessao` sem o token).
  Versão do esquema maior que a conhecida: `EsquemaMaisNovoException` com mensagem em pt-BR dizendo para atualizar o app. As fases
  seguintes acrescentam migrações; deixe o mecanismo pronto para isso.
- `MonitorDeConexao`: estado `Conectado`, `SemConexao` ou `Desconhecido`, evento `Alterado`. Alimentado por (a) o resultado de cada chamada à
  API (sucesso ⇒ Conectado; `FalhaDeConexao` ⇒ SemConexao) e (b) um teste de alcance: o evento
  `System.Net.NetworkInformation.NetworkChange.NetworkAvailabilityChanged` dispara uma nova tentativa e, enquanto `SemConexao`, o monitor tenta
  a cada 30 s um `GET {servidor}/api/mobile/v1/me` (qualquer resposta HTTP, mesmo 401, prova que o servidor responde). Relógio e agendador
  injetáveis para teste.

## App

- Janela única `OpusDom Desktop`, 1100 × 720 mínimo 900 × 600, tema da marca.
- **Tela de login** (sem sessão): campos Empresa (código), E-mail, Senha, botão Entrar; link "Servidor" abre um diálogo para editar a URL
  base (validação com mensagem em pt-BR; padrão `https://opusdom.app`). Segunda etapa quando `requer_2fa`: campo "Código de verificação"
  (aceita TOTP ou código de recuperação) e botão Confirmar. Erros do servidor aparecem abaixo do formulário; sem conexão: "Sem conexão com o
  servidor. Conecte-se à internet para entrar pela primeira vez." O botão fica desabilitado enquanto envia; Enter envia.
- **Tela inicial** (com sessão): cabeçalho com nome da empresa e do usuário, indicador de conexão ("Conectado", "Sem conexão") e botão "Sair".
  Corpo: estado vazio honesto, "O módulo Pedido de venda chega nas próximas versões." (nada de botões que não existem). Rodapé: "OpusDom
  Desktop v0.1.0".
- **Abrir sem internet**: com sessão gravada e token no cofre, o app abre direto na tela inicial, indicador "Sem conexão" e faixa "Trabalhando
  sem conexão". Sessão `Vencida` mostra faixa "Sua sessão venceu. Entre de novo para sincronizar." com botão "Entrar" (que reabre o login
  **sem apagar** dados locais).
- **Sair**: confirmação ("Sair apaga os dados deste computador. Continuar?"); depois apaga banco e cofre e volta ao login. (Na A3, com pedidos
  pendentes, a confirmação cita a quantidade.)
- Sobre (menu ou rodapé): nome, versão e "Um produto OpusDom". **Não use o slogan.**
- MVVM com `CommunityToolkit.Mvvm`; lógica testável em view models e no Core, não no code-behind. Ícones, se houver, como `StreamGeometry`
  desenhados por você (traço único, 20 × 20), em `Tema/Icones.axaml`. Nada copiado de pacote de ícones.

## Testes esperados

Core (sem tela e sem rede, `HttpMessageHandler` simulado):
- login sem 2FA grava sessão e token no cofre; com 2FA devolve `Requer2Fa` e `ConcluirSegundoFatorAsync` conclui; senha errada (422) e 429 viram erro
  com mensagem do servidor; sem rede vira `FalhaDeConexao` (não lança);
- token nunca aparece em `ToString`, log, mensagem de erro nem no banco (leia o arquivo `dados.db` inteiro e procure o token);
- `SairAsync` apaga banco e cofre mesmo se a revogação falhar por rede; 401 marca `Vencida` sem apagar;
- `BancoLocal`: cria o esquema do zero, é idempotente ao abrir duas vezes, recusa esquema mais novo, migração com falha desfaz a transação;
- `ConfiguracaoDoServidor`: normaliza barra final, recusa `ftp://`, aceita `http://192.168.0.10:8000`;
- `MonitorDeConexao`: sucesso → Conectado, falha → SemConexao, reconexão ao `NetworkChange` e no ciclo de 30 s (agendador falso);
- `CofreWindowsDpapi`: teste só roda no Windows (`[SkippableFact]` não existe: use `Assert` condicional por `OperatingSystem.IsWindows()`
  e declare "pulado" em "Sem prova"); `CofreEmMemoria` completo.
App (Avalonia.Headless): login válido leva à tela inicial; 2FA mostra o campo do código; erro aparece; abrir com sessão gravada e sem rede vai
direto à tela inicial com a faixa offline; sessão vencida mostra a faixa e "Entrar"; "Sair" pede confirmação e volta ao login.

## Sabotagens mínimas (o subagente confirma e reverte cada uma)

1. Gravar o token também na tabela `sessao`: o teste que procura o token no `dados.db` tem de falhar.
2. Fazer o 401 apagar o banco: o teste de sessão vencida tem de falhar.
3. Fazer `SairAsync` abortar quando a revogação falha: o teste de sair sem rede tem de falhar.

## Fora de escopo

Qualquer tela de pedido, cliente ou produto; carga de dados; fila de envio; instalador e publicação (A5); atualização automática;
tema escuro; internacionalização além de pt-BR; assinatura de código; vídeos e material do produto (issue de continuação na A5).

## Entrega do subagente

Commits e push na branch indicada (sem abrir PR); `Directory.Build.props` em `0.1.0` e `CHANGELOG.md` com a seção `[0.1.0]` (linha de base, o
subagente escreve os dois); `README.md` curto; números reais de `dotnet build -c Release` (avisos e erros) e `dotnet test -c Release` (testes,
falhas, pulados por projeto); as três sabotagens com o resultado de cada; captura de tela das duas telas (headless com Skia se rodar aqui) em
`docs/capturas/a0-login.png` e `docs/capturas/a0-inicial.png`; o que ficou de fora.

## Sem prova (esperado)

Janela real no Windows (DPI, Open Sans, foco e Enter), DPAPI de verdade, `NetworkChange` com a rede real, servidor real (a API foi simulada).
Tudo isso se verifica no PC AMD.
