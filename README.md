# OpusDom Desktop

Aplicativo desktop Windows do OpusDom (C#/.NET 10, Avalonia 12). Hoje faz login no opusdom.app, guarda a sessão com segurança e abre sem internet;
o módulo Pedido de venda offline chega nas próximas fases. As regras do repositório estão em `CLAUDE.md` e as specs em `docs/specs/`.

## Compilar e testar

Precisa do .NET 10 SDK (na nuvem: `apt-get install -y dotnet-sdk-10.0`).

```
dotnet build -c Release
dotnet test -c Release
```

Para gerar o instalador do Windows (precisa do .NET 10 SDK e do NSIS 3 no PC que compila; `--dry-run` só mostra o comando):

```
node tools/empacotar.mjs --exigir-limpa
node --test tools/*.test.mjs
```

Para gerar as capturas de tela da interface (headless, sem display):

```
OPUSDOM_DESKTOP_CAPTURAS_DIR=$PWD/docs/capturas dotnet test tests/Opusdom.Desktop.App.Testes -c Release --filter CapturaDaJanelaTestes
```

## Estrutura

- `src/Opusdom.Desktop.Core`: banco local (SQLite), cliente da API, sessão, cofre e monitor de conexão. Sem dependência de UI.
- `src/Opusdom.Desktop.App`: Avalonia (janela, telas, tema). O executável é `OpusDomDesktop.exe`.
- `tests/*`: xunit. O Core roda sem tela e sem rede; a interface usa Avalonia.Headless.

Dados locais em `%LOCALAPPDATA%\OpusDomDesktop`. A versão vem de `<Version>` em `Directory.Build.props`.
