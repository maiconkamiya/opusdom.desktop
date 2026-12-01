# A5: instalador, ícone e empacotador

Fase A5 do plano "OpusDom Desktop (Pedido de venda offline)". Issue opusdom.desktop #11. Versão alvo: **0.6.0**. Base: `main` (0.5.0, depois da A4).

Modelo: o instalador do Laser Studio, em `/home/user/laser-studio.app` (spec `docs/specs/2026-11-29-f8-instalador-design.md`, `tools/empacotar.mjs`, `tools/instalador/instalador.nsi`, `identidade.nsh`, `processos.nsh`, `tools/gerar-icone.mjs` e os três testes `tools/*.test.mjs`). **Leia esses arquivos antes de escrever** e adapte para o OpusDom Desktop: o código é nosso nos dois repositórios, mas não compartilhe arquivo entre eles.

## Objetivo

Entregar o OpusDom Desktop como instalador Windows próprio, gerado por empacotador local, com ícone nosso, atualização no lugar e desinstalação que preserva os dados do usuário. **O agente não publica nada** (a publicação no opusdom.app só ocorre com o "pode publicar" do dono e depende de o servidor aceitar o aplicativo `opusdom-desktop`, opusdom.app #1854).

## Fora de escopo

Publicar, criar tag ou GitHub Release; assinatura Authenticode (sem certificado, o SmartScreen avisará); atualização automática dentro do app; associação de tipo de arquivo (o app não abre arquivos); executar o `makensis` na nuvem (ele não existe aqui: o empacotador roda no PC AMD, e na nuvem valem os testes das funções puras e o `--dry-run`); novos pacotes NuGet; mexer em regra de negócio de qualquer módulo.

## Entregas

### 1. Ícone próprio
- `src/Opusdom.Desktop.App/Recursos/icone.ico` (multi-tamanho 16, 24, 32, 48, 64, 128, 256, entradas PNG), usado como `<ApplicationIcon>` do `.csproj` e como `Icon` da janela principal e da janela "Sobre".
- Desenho nosso, traço único, sem gradiente nem sombra: quadrado arredondado #142D4E com uma prancheta/folha de pedido simples (cantos arredondados, duas linhas) em #F5F7FA. Nada que lembre marca de concorrente e diferente do ícone do Laser Studio.
- Gerado por `tools/gerar-icone.mjs` (Node puro, sem dependência, `zlib` para os PNGs e contêiner ICO), versionado junto com o `.ico`. Teste confere cabeçalho, quantidade e tamanhos das entradas.

### 2. Empacotador `tools/empacotar.mjs`
Mesma lógica do Laser Studio (etapas, códigos de saída e opções iguais: `--dry-run`, `--exigir-limpa`, `--pasta-publicada`, `RUNTIME_MINIMO_SEGURO` = `10.0.14`, código 4 sem `makensis`, 5 runtime abaixo do mínimo, 3 árvore suja), adaptada:
- `dotnet publish src/Opusdom.Desktop.App -c Release -r win-x64 --self-contained true` (pasta, não arquivo único). Executável `OpusDomDesktop.exe`; `deps.json` `OpusDomDesktop.deps.json`.
- Versão lida de `Directory.Build.props`. Saída: `opusdom-desktop-<versão>-<commit>-instalador.exe`, mesmo nome no `.nsi`.
- Funções puras exportadas e testadas por `node --test tools/empacotar.test.mjs` com valores exatos (`0.6.0` → `0.6.0.0`; `0.6.0-rc.3` → `0.6.0.3`; `10.0.13` recusado, `10.0.14` e `10.0.100` aceitos; `10.0.9` recusado comparando números, não texto). Nenhum segredo, rede ou publicação.

### 3. Script NSIS `tools/instalador/instalador.nsi` (+ `identidade.nsh`, `processos.nsh`)
- Instala por máquina em `Arquivos de Programas\OpusDom Desktop`, atalho "OpusDom Desktop" no Menu Iniciar e na Área de Trabalho (este desmarcável), desinstalador `Desinstalar OpusDom Desktop.exe`, entrada em "Aplicativos" com versão, editor "OpusDom", ícone e tamanho.
- **Atualiza no lugar**: acha a instalação anterior pela chave de desinstalação, fecha o app (processo `OpusDomDesktop.exe`), roda o desinstalador antigo em silêncio, confere o código de saída, instala na mesma pasta. Falhou a remoção: para com mensagem clara.
- **Nunca toca nos dados do usuário**: a pasta de dados do app (veja `PastasDoApp` no Core: `%LOCALAPPDATA%\<NomeDaPasta>`, com o banco e o cofre DPAPI) fica intacta na atualização e na desinstalação. Nenhuma instrução apaga, move ou grava fora da pasta do programa, dos atalhos e das chaves do instalador. Sair da conta continua sendo o jeito de apagar os dados (comportamento do app, não do desinstalador); a tela final do desinstalador diz isso em uma frase.
- Identidade própria e disjunta (GUID novo, chaves, nome de pasta, nunca as do Laser Studio nem as do PDV Desktop), português do Brasil, `RequestExecutionLevel admin`, LZMA sólida, `-DSEM_COMPRESSAO` só para testes. Exige Windows 10 ou 11 de 64 bits.

### 4. Marca e textos
Interface do instalador em pt-BR, sem travessão, marca da A0 (nada de gradiente/sombra nas imagens do instalador, se houver). Nome do produto sempre "OpusDom Desktop".

## Testes esperados

- Ícone: cabeçalho ICO válido, 7 entradas, tamanhos corretos, PNG decodificável.
- Empacotador: funções puras acima + montagem da linha do `makensis` + leitura da versão do `Directory.Build.props` (teste lê o arquivo real) + leitura do `deps.json`.
- `.nsi` (teste de texto, como `tools/instalador.test.mjs` do Laser Studio): declara a chave de desinstalação própria, `RequestExecutionLevel admin`, o nome do instalador igual ao do empacotador, **não contém** nenhum `RMDir`/`Delete` que alcance `$LOCALAPPDATA`, `$APPDATA` ou a pasta de dados, e não contém o GUID nem o nome de pasta de outro produto.
- App (headless, projeto de testes existente): `icone.ico` embutido/acessível e janela principal com `Icon` não nulo.
- Roda sem erro: `dotnet build -c Release`, `dotnet test -c Release` e `node --test tools/*.test.mjs`; `node tools/empacotar.mjs --dry-run` imprime o comando sem executar. O `makensis` não roda na nuvem.

## Sabotagens mínimas (o subagente prova cada uma vermelha e restaura com `cp`)
1. Trocar `10.0.14` por `10.0.13` em `RUNTIME_MINIMO_SEGURO`.
2. Acrescentar ao `.nsi` um `RMDir /r "$LOCALAPPDATA\<NomeDaPasta>"` (o teste de texto tem de acusar).
3. Comparar versão do runtime como texto (`"10.0.9" > "10.0.14"`).
4. Trocar o nome do instalador no `.nsi` (o teste de coincidência tem de acusar).

## Versão
0.5.0 → **0.6.0** (`Directory.Build.props`) e seção `## [0.6.0] – 2026-12-01` no `CHANGELOG.md`, para quem usa o app: "Adicionado: instalador do OpusDom Desktop, com atualização sobre a versão anterior e desinstalação que preserva os dados; ícone próprio." O subagente **não** sobe a versão nem edita o CHANGELOG: quem integra faz isso.

## Sem prova (esperado)
O instalador não foi compilado nem executado aqui (sem `makensis`). Falta compilar e instalar no PC AMD: atualização no lugar, desinstalação, SmartScreen, ícone no Explorer, Windows real. Publicação no opusdom.app: não feita.

## Entrega do subagente
Commits na branch indicada (sem abrir PR, sem push se o ambiente barrar, sem force-push), números reais (`dotnet build` avisos e erros, `dotnet test` por projeto, `node --test`), as quatro sabotagens (teste vermelho com o nome, revertida com `cp`, `git diff` limpo), resultado do `--dry-run`, decisões fora do óbvio e o que ficou de fora.
