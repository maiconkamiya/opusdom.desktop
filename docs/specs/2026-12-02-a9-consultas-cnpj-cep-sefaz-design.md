# A9: consultas de CNPJ, CEP e SEFAZ no cadastro de cliente

Issue opusdom.desktop #21. Servidor: opusdom.app #1864 (rotas `GET /api/mobile/v1/consultas/...`, spec `docs/superpowers/specs/2026-12-02-api-consultas-cnpj-cep-sefaz-design.md` no repositório do servidor, worktree `/home/user/wt-api-consultas`, leia o contrato de lá). Versão alvo: **0.10.0**. Base: `origin/main` (0.9.0).

Pedido do Maicon: "No app Windows, implementa a funcionalidade de consulta CNPJ, Sintegra e CEP." "Sintegra" é o botão do web ao lado da IE: **Consultar cadastro na SEFAZ** (NfeConsultaCadastro). Complemento: "valores padrão conforme definido em configurações": Região, Tipo de cobrança e Plano de pagamento já abrem com os padrões de Parâmetros Gerais (A7, `GET /clientes/padroes`); as consultas **nunca** mexem nesses três campos.

Referência (web): `opusdom.app/resources/js/pages/Tenant/Clientes/FormDialog.vue` (funções `aoEncontrarCnpj`, `aoEncontrarCep`, `consultarSefaz`, `preencherComOcorrenciaSefaz`, diálogo de ocorrências) e os composables `useCnpjLookup.ts`, `useCepLookup.ts`, `useCadastroSefaz.ts`. Eles estão no `origin/main` do repositório `/home/user/opusdom.app` (`git show origin/main:<caminho>`).

## Fluxo no formulário "Cadastrar cliente" (`Views/JanelaDeCadastroDeCliente.axaml`, `ViewModels/CadastroDoClienteViewModel.cs`; vale também para editar um cliente pendente)

1. **CNPJ**: com tipo PJ e documento de 14 posições válidas, o botão **Buscar** (ao lado do CNPJ) chama `consultas/cnpj/{cnpj}` e preenche nome (razão social), nome fantasia, e-mail, telefone, CEP, logradouro, número, complemento, bairro, cidade e UF. **Regra de preenchimento** (decisão desta spec, mais segura que o web): só sobrescreve campo com valor **não vazio** vindo da consulta; campo vazio na resposta não apaga o que o vendedor digitou. Mostra "Situação na Receita: ATIVA" (texto simples; vermelho/aviso se diferente de ATIVA, no padrão do web `AvisoSituacaoCnpj`: leia o componente para o texto) e o regime (Simples, MEI, outros) quando vier. A situação é só exibida; **não** é gravada nem enviada ao servidor.
2. **Cadeia silenciosa** (como o web): ao achar o CNPJ e havendo UF, o app encadeia a consulta SEFAZ em modo silencioso: só preenche IE e contribuinte quando vier **uma** ocorrência clara; qualquer outro desfecho (várias, não encontrada, erro, sem empresa) não interrompe nem avisa.
3. **CEP**: o botão **Buscar** ao lado do CEP (8 dígitos) chama `consultas/cep/{cep}` e preenche logradouro, complemento (se vier), bairro, cidade e UF; mesma regra de não sobrescrever com vazio. Enter no campo CEP também busca.
4. **SEFAZ ("Sintegra")**: o botão ao lado da IE ("Consultar SEFAZ-UF") chama `consultas/cadastro-sefaz?uf=&documento=&empresa_id=` (documento CPF ou CNPJ normalizado, UF do endereço). Uma ocorrência preenche IE, contribuinte (`habilitado` e IE preenchida), nome e endereço (só valores não vazios) e mostra "Situação na SEFAZ-UF: Habilitado · regime"; se não habilitado, em vermelho "NF-e para este destinatário pode ser denegada". Várias ocorrências abrem uma **lista para escolher** (IE, situação, município); nenhuma: "Nenhuma ocorrência encontrada para este documento nesta UF."
5. **Empresa da consulta SEFAZ**: o web usa o certificado de uma empresa. O app usa a empresa do pedido que está sendo montado (quando o formulário abre pela pesquisa de cliente do pedido); aberto pela tela "Clientes", usa a primeira empresa do catálogo local do usuário. Erro `empresa_invalida` do servidor vira a mensagem do servidor (ele diz que a empresa não tem certificado/permissão).
6. **Só online**: os três botões ficam desativados sem internet (use o estado do `MonitorDeConexao`) com a dica "Sem internet. A consulta precisa de conexão." O formulário continua totalmente utilizável offline (digitando tudo à mão), como na A7.
7. Erros (por `codigo` do servidor): `invalido` e `nao_encontrado` e `limite_atingido` e `empresa_invalida` e `erro_servico` mostram a `message` do servidor em pt-BR dentro do formulário, **sem diálogo modal** nas consultas silenciosas e com o texto no rodapé do campo nas explícitas. **Resposta sem `codigo` (404/405 de rota inexistente: servidor antigo)**: "Esta consulta ainda não está disponível no seu servidor." 401 segue o fluxo de sessão vencida já existente. Falha de rede: "Sem conexão com o servidor. Tente de novo." Nunca exibir exceção crua, URL nem token.
8. Cada consulta tem estado "Consultando..." que desativa o botão; consultas repetidas enquanto uma corre são ignoradas; fechar o formulário cancela a consulta em andamento (sem preencher campos de um formulário fechado).
9. A consulta que preenche campos **não** valida nem grava sozinha: o vendedor revisa e usa "Cadastrar" normalmente. Mudar o documento depois de consultar apaga o texto da situação (ela vale para o documento consultado).

## Core (`src/Opusdom.Desktop.Core/Cadastros/` ou pasta nova `Consultas/`, sem UI)

Siga o estilo do `ClienteApi` (leia `Api/ClienteApi.cs`, como `BuscarPadroesDoClienteNovoAsync`/similar é feito, e `Api/ResultadoApi.cs`, `ErroDaApi.cs`):
- Métodos novos no `ClienteApi` (ou numa classe `ConsultasApi` que o use): `ConsultarCnpjAsync`, `ConsultarCepAsync`, `ConsultarCadastroSefazAsync`, devolvendo um resultado tipado com o `codigo` e a `message` do servidor (modelos `ConsultaDeCnpj`, `ConsultaDeCep`, `OcorrenciaDoCadastroSefaz` etc., só os campos usados). Desserialização tolerante a campos novos; `municipio_id` e demais ignorados.
- Um serviço `ServicoDeConsultas` (injetável, testável com API simulada) com as três operações, a normalização de CPF/CNPJ/CEP (o CNPJ alfanumérico vale: maiúsculas sem pontuação), a validação mínima antes de chamar (CNPJ de 14 posições com formato válido, CEP de 8 dígitos, UF de 2 letras), e a **aplicação** dos resultados ao `ClienteNovo`/campos do formulário numa função pura (`AplicarConsultaDeCnpj(ClienteNovo, ConsultaDeCnpj) -> ClienteNovo` etc.) com as regras do item 1, 3 e 4. Sem segredo em log nem em mensagem.

## App

Botões, estados, lista de ocorrências, texto de situação e a ligação ao `MonitorDeConexao` no `CadastroDoClienteViewModel` e na janela do formulário. Identidade: #142D4E, #F5F7FA, #536174, borda #D8E0EA, Open Sans, sem gradiente e sem sombra; ícone novo de lupa em `StreamGeometry` de traço único no padrão de `Tema/Icones.axaml`; botões com `AutomationProperties.Name`; Tab/Enter coerentes com o formulário atual. Sem travessão nos textos.

## Testes (xunit; Core sem rede/tela, App em Avalonia.Headless; API simulada nos dois)

Core: normalização (CNPJ alfanumérico, CEP com máscara); validação antes de chamar (não chama a API com CNPJ de 13 posições); cada `codigo` de erro vira a mensagem certa; resposta sem `codigo` vira "ainda não está disponível no seu servidor"; falha de rede; funções puras de aplicação (vazio não apaga; Região/Tipo/Plano nunca mudam; contribuinte = habilitado e IE; várias ocorrências não preenchem sozinhas).
App: botões desativados offline (com a dica) e ativados online; "Buscar" CNPJ preenche e mostra a situação; cadeia silenciosa preenche IE só com uma ocorrência; lista para várias ocorrências e escolha; nenhuma ocorrência; erro mostrado sem modal; fechar o formulário cancela; capturas `docs/capturas/a9-cnpj.png`, `a9-cep.png`, `a9-sefaz.png`, `a9-ocorrencias.png`, `a9-offline.png` (dados fictícios: "Loja Demonstração", usuária "Ana Souza", CNPJ de teste válido, sem nome real), conferidas visualmente (nada cortado, sem sombra).

## Sabotagens mínimas (cada uma vermelha e restaurada com `cp`, nunca `git checkout`)
1. Aplicar campo vazio da consulta sobre o que o vendedor digitou.
2. Deixar a consulta mexer em Região, Tipo de cobrança ou Plano.
3. Chamar a API com CNPJ inválido (tirar a validação prévia).
4. Mostrar "ainda não está disponível" também quando o servidor responde 404 com `codigo: nao_encontrado`.
5. Habilitar os botões offline.

## Fora de escopo
Gravar/enviar a situação cadastral; consulta de CNPJ para fornecedor/transportadora; editar clientes já cadastrados no servidor; mudar o servidor (é a #1864, outro subagente); pacotes NuGet novos; o instalador; versão e CHANGELOG (quem integra sobe para 0.10.0).

## Validação e entrega
`dotnet build -c Release`, `dotnet test -c Release`, `node --test tools/*.test.mjs` (dotnet 10 já instalado). Antes: `git -C /home/user/wt-a9 rev-parse --show-toplevel` = `/home/user/wt-a9`, a branch `feat/a9-consultas` contém o commit desta spec sobre o 0.9.0. Trabalhe só nesse worktree (caminhos absolutos). Devolva commits (sem push, sem PR), números reais (avisos/erros, testes por projeto, node), as cinco sabotagens, decisões fora do óbvio e o que ficou de fora.

## Sem prova (esperado)
ReceitaWS, ViaCEP e SEFAZ reais (a nuvem não alcança) e o servidor ainda sem as rotas em produção; Windows real (DPI, Open Sans); capturas headless usam a fonte de fallback.
