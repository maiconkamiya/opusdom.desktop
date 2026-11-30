# OpusDom Desktop (opusdom.desktop)

Aplicativo desktop Windows do OpusDom, hoje só com o módulo **Pedido de venda**, que funciona **offline**: o vendedor monta pedidos sem
internet e o app os envia ao opusdom.app quando a conexão volta. C#/.NET 10, Avalonia 12. Cliente da API do app mobile do opusdom.app
(`/api/mobile/v1`), sem núcleo fiscal: imposto, crédito e estoque são decididos pelo servidor no envio.

## Idioma
Responda e dialogue em português (pt-BR). Código, comentários e nomes de domínio em português, como nos demais repositórios OpusDom.

## Marca
#142D4E (primária), #F5F7FA (superfície), #536174 (texto secundário), borda #D8E0EA, Open Sans, sem gradiente e sem sombra. O slogan
"Clareza para gerir." só aparece no fim de vídeos. Ícones desenhados por nós em `StreamGeometry`, traço único. Mesmo desenho do Laser Studio
(`maiconkamiya/laser-studio.app`, pasta `src/LaserStudio.App/Tema`): copie o padrão, não invente outro.

## Estrutura
- `src/Opusdom.Desktop.Core`: modelo, banco local (SQLite), cliente da API, sessão, fila de envio. Sem dependência de UI.
- `src/Opusdom.Desktop.App`: Avalonia (janela, telas, tema).
- `tests/*`: xunit. O Core roda sem tela e sem rede (API simulada). A interface usa Avalonia.Headless.
- `docs/specs/AAAA-MM-DD-<assunto>-design.md`: uma spec por frente, escrita antes do código.

## Módulos
Hoje só existe o módulo Pedido de venda (decisão do dono, 30/11/2026), mas outros módulos virão. Código compartilhado (sessão, banco local e migrações, cliente da API, sincronização, conexão, tema, janela com navegação lateral) não deve conhecer regras de um módulo; cada módulo novo entra com sua pasta no Core e no App, suas migrações e suas telas. O opusdom.mobile implementa o mesmo pedido offline sobre a mesma API; mudança de contrato com o servidor passa pelo coordenador.

## Contrato com o servidor
A API é a do app mobile (`/api/mobile/v1`) do opusdom.app. O contrato desta frente está nas specs de `opusdom.app`
(`docs/superpowers/specs/2026-11-30-pedido-venda-app-desktop-api-design.md`) e na issue maiconkamiya/opusdom.app#1827. O servidor decide;
o app nunca recalcula imposto nem duplica regra fiscal.

## Validação (roda localmente, sem GitHub Actions)
```
dotnet build -c Release
dotnet test -c Release
```
Relate números reais (testes, falhas, pulados). "Passou" sem número não vale. O que não rodou vai para "Sem prova" no PR. Não dispare nem
espere workflows do GitHub Actions. Nuvem: .NET 10 por `apt-get install dotnet-sdk-10.0`.

## Versão e CHANGELOG
Fonte única: `<Version>` em `Directory.Build.props` (SemVer, `X.Y.Z`). PR que muda código (fora teste/doc) sobe a versão (correção = patch,
funcionalidade = minor; enquanto `0.x`, quebra sobe o minor) e adiciona a seção `## [X.Y.Z] – AAAA-MM-DD` em `CHANGELOG.md`, em pt-BR,
formato Keep a Changelog, escrita para quem usa o app.

## Dependências
Só os pacotes de `Directory.Packages.props` (os mesmos aprovados para o PDV Desktop e o Laser Studio). Pacote novo exige OK do dono antes.

## Segurança
Token e qualquer segredo só no cofre do Windows (DPAPI), nunca em arquivo, log, argumento de linha de comando nem mensagem de erro. Sair da
conta apaga o banco local e o cofre. Dados fictícios em testes e capturas ("Loja Demonstração", usuária "Ana Souza").

## Fluxo
Toda tarefa tem issue. Nada de commit direto na `main`: branch, PR com `Closes #N` e seção "Sem prova". Merge exige autorização do dono.
Tags e GitHub Releases são do dono. Programação feita por subagentes Sonnet 5 com spec; a sessão principal analisa, planeja e revisa
(sabotagem própria, testes de novo no checkout principal).

## Publicação do instalador
Só depois de compilar, com testes verdes e versão na fonte, e **somente com o "pode publicar" do dono**. Método: API de publicação do
opusdom.app (`POST https://opusdom.app/api/publicacao/v1/aplicativos`, aplicativo `desktop`, depende de ajuste no servidor). Credencial
`opr_...` nunca em repositório, log, argumento ou chat. Build e instalador no PC AMD.

## Material do produto e vídeos
Tela ou função nova pede artigo na Base de Conhecimento e vitrine em /solucoes do opusdom.app, e vídeo explicativo (30 s) e tutorial, em
issue de continuação vinculada (`Refs #N`); os vídeos não seguram PR nem merge.
