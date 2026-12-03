# A11: campo ID do cliente no pedido

Issue: maiconkamiya/opusdom.desktop#24. Pedido do Maicon (03/12/2026): "campo id para informar o cliente e, ao digitar cpf/cnpj/razão, abrir o dialog já com o dado informado como condição de pesquisa, na mesma forma do id do produto".

Base: `origin/claude/project-thread-if0798` (0.11.0, janelas de pesquisa e linha de entrada de item, A10). Versão desta frente: 0.12.0.

## Decisões

1. **Campo "ID do cliente"** no cartão "Cliente e condições" da aba Cabeçalho, ao lado do botão "Escolher" (que continua abrindo a pesquisa vazia, e a lupa/F2 como na linha de item, para ficar igual). Mesmo desenho e mesmos nomes de campo do "ID do produto" da A10 (reaproveitar o estilo, o roteamento de teclas e o padrão de foco, sem copiar a lógica se der para compartilhar).
2. **Como o texto é lido** (Enter ou Tab no campo):
   - Só dígitos com até 9 caracteres: é o **ID do cliente**. Busca no catálogo local (`ObterCliente`), cadastro ativo; achado, faz dele o cliente do pedido pelo mesmo caminho de `AplicarClienteAsync` (trava de empresa e cliente, avisos, endereço, padrões), mostra nome e documento abaixo do campo e leva o foco ao próximo campo do cabeçalho. Não achado ou inativo: mensagem "Cliente N não encontrado neste computador." e o cliente atual não muda.
   - **CPF ou CNPJ**: texto só com dígitos de 11 ou 14 caracteres, ou com pontuação de documento (`.`, `-`, `/`) mesmo incompleto. Abre o diálogo "Pesquisar cliente" já com o texto digitado na caixa de busca e a busca feita (a busca existente já encontra por documento, com ou sem pontuação; conferir e ajustar `BuscarClientes` se a pontuação atrapalhar). Se a busca devolver exatamente um cliente ativo, o diálogo continua aberto para o usuário confirmar (não escolher sozinho).
   - **Qualquer outro texto** (razão social, fantasia, parte do nome): abre o diálogo com o texto como condição de pesquisa.
   - Dígitos entre 10 e 13 ou com mais de 14: tratados como texto de pesquisa (abre o diálogo).
3. O diálogo escolhido devolve o cliente, o campo passa a mostrar o ID escolhido e o fluxo segue como no caso do ID. Cancelar o diálogo mantém o cliente atual e deixa o texto digitado no campo.
4. O campo fica desabilitado quando `PodeTrocarEmpresaECliente` é falso (mesma trava do botão "Escolher") e mostra o texto da trava que já existe. Com um cliente já escolhido, o campo mostra o ID dele.
5. **Cadastrar cliente:** o botão do diálogo continua igual; se a pesquisa vinda do campo não achar nada, o diálogo mostra o "Nenhum cadastro encontrado" e o botão "Cadastrar cliente" como hoje (o texto digitado já pode vir como ponto de partida do cadastro se o fluxo atual já faz isso com o texto da busca; não criar regra nova).
6. `PesquisaDePessoaViewModel` ganha o texto inicial (parâmetro opcional), usado pelo campo. O serviço de diálogos não muda de assinatura além do necessário.

## Fora de escopo

Campo de ID para transportadora (o botão Escolher dela continua), servidor, outras telas, "Clientes".

## Testes esperados

- ViewModel: ID válido aplica o cliente (trava, endereço, padrões), ID inexistente, ID inativo, 11 e 14 dígitos abrem o diálogo com o texto, pontuação abre o diálogo, razão social abre o diálogo, dígitos 10 a 13 e mais de 14 abrem o diálogo, cancelar mantém o cliente e o texto, campo desabilitado com a trava, diálogo devolve cliente criado por "Cadastrar cliente" (online e offline) já escolhido, uma só resposta no caso de um resultado (não escolhe sozinho).
- Interface (Headless): Enter e Tab no campo, F2, foco depois da escolha.
- Capturas em `docs/capturas/a11-*.png` (dados fictícios): campo com cliente achado, campo com erro, diálogo aberto por CPF, por CNPJ e por razão social.
- Sabotagens mínimas: tratar 11 dígitos como ID, escolher sozinho quando há um resultado, ignorar a trava, não passar o texto ao diálogo, aceitar cliente inativo pelo ID.

## Versão

0.12.0 em `Directory.Build.props` e seção `[0.12.0]` no CHANGELOG (feitas por quem integra).

## Sem prova

Foco, Tab e Enter no Windows real, DPI, fonte Open Sans: só headless.
