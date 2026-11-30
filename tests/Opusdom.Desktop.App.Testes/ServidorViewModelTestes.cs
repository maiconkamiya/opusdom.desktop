using Opusdom.Desktop.App.ViewModels;
using Opusdom.Desktop.Core.Configuracao;
using Opusdom.Desktop.Core.Dados;
using Opusdom.Desktop.Core.Testes;

using Xunit;

namespace Opusdom.Desktop.App.Testes;

public sealed class ServidorViewModelTestes
{
    private static (PastaTemporaria Pasta, ConfiguracaoDoServidor Configuracao) Criar()
    {
        var pasta = new PastaTemporaria();
        var banco = new BancoLocal(pasta.Caminho);
        banco.Abrir();

        return (pasta, new ConfiguracaoDoServidor(banco));
    }

    [Fact]
    public void Comeca_com_o_endereco_em_uso()
    {
        var (pasta, configuracao) = Criar();
        using (pasta)
        {
            Assert.Equal("https://opusdom.app", new ServidorViewModel(configuracao).Url);
        }
    }

    [Fact]
    public void Endereco_invalido_mostra_mensagem_em_portugues_e_nao_grava()
    {
        var (pasta, configuracao) = Criar();
        using (pasta)
        {
            var viewModel = new ServidorViewModel(configuracao) { Url = "ftp://opusdom.app" };

            Assert.False(viewModel.Salvar());

            Assert.True(viewModel.TemMensagemDeErro);
            Assert.StartsWith("Endereço inválido", viewModel.MensagemDeErro, System.StringComparison.Ordinal);
            Assert.Equal("https://opusdom.app", configuracao.UrlBase);
        }
    }

    [Fact]
    public void Endereco_valido_grava_normalizado_e_limpa_o_erro()
    {
        var (pasta, configuracao) = Criar();
        using (pasta)
        {
            var viewModel = new ServidorViewModel(configuracao) { Url = "ftp://x" };
            viewModel.Salvar();

            viewModel.Url = "http://192.168.0.10:8000/";

            Assert.True(viewModel.Salvar());
            Assert.False(viewModel.TemMensagemDeErro);
            Assert.Equal("http://192.168.0.10:8000", configuracao.UrlBase);
        }
    }

    [Fact]
    public void Usar_o_padrao_volta_o_campo_sem_gravar()
    {
        var (pasta, configuracao) = Criar();
        using (pasta)
        {
            configuracao.TentarAlterar("http://localhost:8000", out _);
            var viewModel = new ServidorViewModel(configuracao);

            viewModel.UsarPadraoCommand.Execute(null);

            Assert.Equal("https://opusdom.app", viewModel.Url);
            Assert.Equal("http://localhost:8000", configuracao.UrlBase);
        }
    }
}
