# A17: foto e informações do produto no pedido (app Windows)

Pedido do Maicon (05/12/2026): "No app windows exiba a foto do produto em itens e na listagem de produtos, e opção de visualizar mais informações do produto no pedido para ajudar na dúvida do cliente e do vendedor."

## Regra

1. **Foto**: aparece (a) na tabela de itens do pedido (aba Itens), (b) na lista de resultados da aba Produto e (c) no diálogo de pesquisa de produto. Sem foto ou sem internet para baixá-la: quadrado com a inicial do produto (cores da marca, sem gradiente nem sombra).
2. **Informações do produto**: botão "Informações" (ícone próprio, traço único) na linha do item, na lista da aba Produto e no diálogo do item; também por atalho **F3** com a linha selecionada. Abre uma janela com a foto grande, nome, ID, SKU, EAN, unidade, seção, descrição completa (rolável) e preço de tabela da empresa/região do pedido. Estoque disponível: só online, via `GET /api/mobile/v1/produtos/{id}?empresa_id=`; 403, 404, erro ou offline mostram "Disponível apenas online" (nunca erro na tela).
3. **Preço mínimo NÃO aparece** nesta janela. Um parâmetro novo no servidor (thread própria) decidirá a exibição em todas as plataformas; o desktop o adota depois, em outra frente.
4. **Offline**: a foto e as informações vêm do banco local e do cache de imagens. Nada trava a digitação do pedido esperando imagem.

## Contrato com o servidor (sincronização `produtos`)

Hoje o payload traz `id, sku, nome, ean, unidade_medida, ativo`. Pedido ao servidor (thread do coordenador): acrescentar `descricao` (texto ou null), `imagem_url` (URL absoluta https ou null) e `secao_nome` (texto ou null). O desktop tolera a ausência de qualquer um (servidor antigo: placeholder e "Sem descrição cadastrada").
Como produto já sincronizado não muda de `updated_at`, o desktop **zera a marca local de `produtos`** na migração do banco local (nova versão de esquema), forçando uma carga completa uma única vez.

## Implementação

### Core (`Opusdom.Desktop.Core`, sem UI)
- Migração nova: `ALTER TABLE produtos ADD COLUMN descricao TEXT NULL, imagem_url TEXT NULL, secao_nome TEXT NULL` (uma coluna por comando) e `UPDATE sincronizacao_entidade SET marca_local = NULL, situacao = 'nunca' WHERE entidade = 'produtos'`.
- `GravarProdutos` grava os três campos (`ItemJson.Texto`, tolerante a ausente). `ProdutoLocal` e `CatalogoLocal` (busca e `ObterProduto`) devolvem os campos; a busca por texto não muda.
- `CacheDeImagensDoProduto` (Core): baixa `imagem_url` com um `HttpClient` **sem** cabeçalho de autorização (o token nunca vai ao CDN), só `https`, exige `Content-Type` `image/*`, no máximo 2 MB, timeout 15 s, no máximo 4 downloads em paralelo, nunca duas vezes a mesma URL ao mesmo tempo. Guarda em `<pasta de dados>/imagens/{produtoId}-{hash da URL}.img`; URL mudou = baixa de novo e apaga o arquivo velho. Falha: não grava nada, tenta de novo só depois de 10 min (sem laço). API: `ObterCaminhoOuBaixarAsync(produtoId, url, ct)` devolvendo `string?`.
- Sair da conta apaga a pasta `imagens/` junto com o banco local (regra de segurança do projeto).

### App (`Opusdom.Desktop.App`)
- `FotoDoProdutoViewModel` (ou convertedor equivalente): carrega em segundo plano, decodifica com `Bitmap.DecodeToWidth` (96 px nas listas, 480 px na janela), mantém no máximo 200 bitmaps em memória (LRU) e atualiza a interface no thread de UI. Falha de decodificação = placeholder.
- Tabela de itens (`ListBox` `TabelaDeItensDoPedido`, colunas `28,60,*,88,104,80,108,32`): nova coluna de foto (40 px nas densidades padrão e ampla, 28 px na compacta) e coluna do botão "Informações". Reajustar cabeçalhos e a largura do resto; **nenhum texto pode ficar cortado** (regra A13: a verificação vale na janela real).
- Lista da aba Produto e diálogo de pesquisa de produto: foto de 48 px à esquerda, mantendo as dicas (tooltips) e o foco/teclado do A14.1 (setas, Enter, duplo clique abrem o diálogo do item).
- Item dialog (A14.1): foto de 64 px no cabeçalho e o botão "Informações".
- `JanelaInformacoesDoProduto` + `InformacoesDoProdutoViewModel`: abre pelo `IServicoDeDialogos` (novo `MostrarInformacoesDoProdutoAsync`, com dublê `DialogosFalsos`). Esc fecha. Tab percorre: Informações da foto, descrição, Fechar. Responsiva (mín. 480x360, corpo rola se faltar altura).
- Acessibilidade: `AutomationProperties.Name` na foto ("Foto de <nome>" ou "Sem foto") e no botão.
- Textos em pt-BR, sem travessão. Nada de gradiente nem sombra.

## Fora de escopo
Preço mínimo, galeria com várias fotos, zoom, edição de produto, estoque offline, qualquer mudança no servidor.

## Testes esperados (xunit; Core sem tela, App com Avalonia.Headless)
- Migração: banco antigo ganha as colunas, `marca_local` de `produtos` volta a NULL, demais entidades intactas; migração idempotente.
- Sincronização: payload completo grava os três campos; payload sem eles grava NULL e não falha; produto sem foto na busca.
- `CacheDeImagensDoProduto` com `HttpMessageHandler` falso: baixa e reutiliza; `http://` recusado; sem `image/*` recusado; maior que 2 MB recusado; **sem cabeçalho Authorization**; URL nova substitui o arquivo; falha respeita os 10 min; dois pedidos simultâneos = um download; sair da conta apaga a pasta.
- App: placeholder com inicial quando sem foto; foto aparece depois do download (dublê); coluna/botão "Informações" na tabela nas 3 densidades sem texto cortado (estender `TextoCortadoNoEditorTestes`/`TabelaDeItensNaJanelaTestes`); F3 abre a janela; janela mostra descrição, preço de tabela e NÃO mostra preço mínimo; estoque offline mostra "Disponível apenas online"; Tab/Esc.
- Sabotagens mínimas (cada uma deve deixar um teste vermelho, depois restaurada): enviar Authorization no download; aceitar `http://`; não zerar a marca na migração; mostrar `preco_minimo` na janela; não limitar o tamanho.

## Versão
`0.17.0` (funcionalidade) em `Directory.Build.props` e seção `## [0.17.0] – 2026-12-05` no `CHANGELOG.md`, escrita para quem usa o app. Quem integra faz isso, não o subagente.

## Sem prova (a registrar no PR)
Janela real no Windows (AMD, 100/125/150%), download de foto real do CDN do servidor (precisa do servidor devolvendo `imagem_url`), tempo da carga completa de `produtos` num catálogo grande.
