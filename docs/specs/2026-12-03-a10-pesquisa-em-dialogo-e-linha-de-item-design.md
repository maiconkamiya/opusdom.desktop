# A10: pesquisa em diálogo e linha de entrada de item

Issue: maiconkamiya/opusdom.desktop#23. Pedido do Maicon (03/12/2026): "dialog para pesquisar e selecionar cliente/transportadora/fornecedor" e, na aba Itens, "campo para digitar id do produto e, se digitar texto, abrir o dialog para pesquisar por produto, campo quantidade, desconto e valor unitario".

Base: `feat/a9-consultas` (0.10.0, PR #22, ainda não mergeado). Versão desta frente: 0.11.0.

## Decisões

1. **Diálogo de pesquisa de pessoa** (`JanelaDePesquisaDePessoa` + `PesquisaDePessoaViewModel`), um só para três modos: Cliente, Transportadora e Fornecedor. Título e textos mudam por modo ("Pesquisar cliente", "Pesquisar transportadora", "Pesquisar fornecedor"). Caixa de busca com a mesma busca em segundo plano e atraso das telas atuais (nome, documento ou código), lista com nome, documento, cidade e situação do cadastro, "Nenhum cadastro encontrado" quando vazio. Confirma com duplo clique, Enter na lista ou botão "Selecionar"; cancela com Esc ou "Cancelar". Só cadastros ativos. No modo Cliente aparece o botão "Cadastrar cliente" (o fluxo da 0.8.0, inclusive o offline, continua igual e o cliente criado volta já selecionado).
2. **Fornecedor no Core:** `CatalogoLocal.BuscarClientes` ganha `apenasFornecedores` (a flag `Fornecedor` já existe em `ClienteLocal`; conferir se está gravada no banco local e no resumo, e ajustar a migração só se faltar). O pedido de venda não tem campo de fornecedor: o modo existe, é testado, e nenhuma tela do pedido o usa hoje. Não inventar campo no pedido.
3. **Pedido:** os botões "Escolher" de Cliente e de Transportadora passam a abrir o diálogo; os painéis de busca dentro do formulário (cliente e transportadora) saem. Regras iguais: trava de empresa e cliente (`PodeTrocarEmpresaECliente`), aviso de cliente novo, remover transportadora, validações. A escolha chama o mesmo caminho que `ClienteEscolhido` e `TransportadoraEscolhida` já usam, sem duplicar regra.
4. **Linha de entrada de item** no topo da aba Itens, no lugar do botão "Adicionar item" e do painel de busca de produto: campos **ID do produto**, **Quantidade**, **Valor unitário (R$)**, **Desconto (R$)** e botão **Adicionar**, mais uma lupa ao lado do ID e a tecla F2 para abrir a pesquisa vazia.
   - ID só com dígitos: busca o produto pelo id (`ObterProduto`); achado e ativo, mostra nome e unidade abaixo do campo, preenche o valor unitário com o preço que o app já usaria ao incluir o produto (mesmo cálculo de `IncluirProdutoAsync`, preço da tabela da empresa e do cliente; sem preço fica em branco para digitar), quantidade 1 se vazia, e o foco vai para Quantidade. Não achado ou inativo: mensagem "Produto N não encontrado neste computador." e nada é adicionado.
   - Texto com letras (nome, SKU, EAN): Enter ou Tab abre o diálogo de pesquisa de produto já com o texto digitado e a busca feita. O diálogo de produto usa o mesmo componente visual do de pessoa (lista com nome, SKU, unidade e preço), devolve o produto, o ID passa a mostrar o id escolhido e o fluxo segue como no caso do ID.
   - Quantidade, valor unitário e desconto usam `LeitorDeNumero` (vírgula, ponto, milhar), com as mesmas regras e mensagens da tabela (quantidade maior que zero, preço não negativo, desconto não maior que o item). Valor unitário vazio usa o preço da tabela; desconto vazio é 0.
   - Enter no último campo ou clique em "Adicionar" lança a linha com os valores digitados (o valor unitário digitado vira o preço da linha, respeitando o preço mínimo como a tabela faz), limpa a linha de entrada e devolve o foco ao ID. Produto repetido entra em outra linha, como hoje.
   - A tabela de itens abaixo não muda (continua editável). A aba "Produto" (lista com preço) continua como está.
   - Desabilitada quando o pedido não é editável, como o botão atual.
5. **Serviço de diálogos:** `IServicoDeDialogos` ganha `PesquisarPessoaAsync(PesquisaDePessoaViewModel)` e `PesquisarProdutoAsync(PesquisaDeProdutoViewModel)`, devolvendo o escolhido ou `null`. Os testes usam o dublê existente.

## Fora de escopo

Servidor, API, campo de fornecedor no pedido, aba "Produto", tela "Clientes" e "Produtos" (a lista delas não muda), código de barras por leitor (o EAN digitado já entra pelo caminho de texto).

## Testes esperados

- Core: `BuscarClientes(apenasFornecedores)` só devolve fornecedor ativo; combinação com transportadora; texto por nome, documento e código.
- ViewModels (sem tela): diálogo por modo (títulos, busca, escolher, cancelar, vazio, inativos fora); pedido abre o diálogo de cliente e de transportadora e aplica a escolha, respeitando a trava; "Cadastrar cliente" dentro do diálogo devolve o cliente criado já escolhido (online e offline); linha de entrada: ID válido, ID inexistente, ID inativo, texto abre o diálogo com o texto e recebe o produto, quantidade/preço/desconto inválidos mostram a mensagem e não adicionam, vazios usam preço da tabela e desconto 0, valor unitário digitado vira o preço da linha, preço abaixo do mínimo segue a regra da tabela, adiciona e limpa, foco volta ao ID, produto repetido, pedido não editável.
- Interface (Avalonia.Headless): Enter e Tab no ID, F2, Esc e duplo clique nos diálogos, foco entre os campos.
- Capturas em `docs/capturas/a10-*.png` (dados fictícios: "Loja Demonstração", usuária "Ana Souza"): diálogo de cliente, de transportadora, de fornecedor, de produto, linha de entrada com produto achado, com erro e aba Itens com itens.
- Sabotagens mínimas (cada uma tem de deixar teste vermelho): trocar o filtro de fornecedor, ignorar a trava de cliente ao escolher pelo diálogo, deixar o texto com letras tratar como id, não limpar a linha depois de adicionar, ignorar o valor unitário digitado.

## Versão

0.11.0 em `Directory.Build.props` e seção em `CHANGELOG.md` (feita por quem integra, não pelo subagente). Sem mudança no servidor.

## Sem prova (a declarar no PR)

Foco, Tab e Enter no Windows real, DPI, fonte Open Sans, janela modal sobre a janela principal e desempenho com milhares de cadastros: só no Dell ou no AMD.
