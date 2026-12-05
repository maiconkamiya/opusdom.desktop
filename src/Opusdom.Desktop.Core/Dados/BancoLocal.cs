using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

using Microsoft.Data.Sqlite;

namespace Opusdom.Desktop.Core.Dados;

/// <summary>
/// O banco local (SQLite) deste computador: <c>dados.db</c> numa pasta de dados. Cada operação abre a sua própria conexão (o pool do SQLite cuida do
/// custo), então a classe pode ser usada de várias threads. O esquema evolui por <see cref="Migracao"/>s numeradas, idempotentes, uma transação por
/// passo. O banco nunca guarda segredo: o token vive só no cofre.
/// </summary>
public sealed class BancoLocal
{
    /// <summary>O nome do arquivo do banco.</summary>
    public const string NomeDoArquivo = "dados.db";

    private readonly string _pasta;
    private readonly IReadOnlyList<Migracao> _migracoes;
    private readonly object _trava = new();
    private readonly string _textoDeConexao;

    /// <summary>Cria o banco com os passos de esquema do app.</summary>
    /// <param name="pasta">A pasta onde fica o <c>dados.db</c> (criada se não existir). No app: <see cref="PastasDoApp.PastaDeDados"/>.</param>
    public BancoLocal(string pasta)
        : this(pasta, Migracoes.Todas)
    {
    }

    /// <summary>Cria o banco com uma lista própria de passos (os testes usam isto).</summary>
    /// <param name="pasta">A pasta onde fica o <c>dados.db</c>.</param>
    /// <param name="migracoes">Os passos de esquema, em ordem crescente e sem buracos a partir de 1.</param>
    public BancoLocal(string pasta, IReadOnlyList<Migracao> migracoes)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pasta);
        ArgumentNullException.ThrowIfNull(migracoes);

        for (var indice = 0; indice < migracoes.Count; indice++)
        {
            if (migracoes[indice].Versao != indice + 1)
            {
                throw new ArgumentException("Os passos de esquema têm de ser numerados 1, 2, 3... sem buracos.", nameof(migracoes));
            }
        }

        _pasta = pasta;
        _migracoes = migracoes;
        CaminhoDoArquivo = Path.Combine(pasta, NomeDoArquivo);
        _textoDeConexao = new SqliteConnectionStringBuilder { DataSource = CaminhoDoArquivo, Mode = SqliteOpenMode.ReadWriteCreate }.ToString();
    }

    /// <summary>O caminho do <c>dados.db</c>.</summary>
    public string CaminhoDoArquivo { get; }

    /// <summary>A pasta de dados deste computador (a do <c>dados.db</c>): o cache de fotos dos produtos mora dentro dela e sai junto no <see cref="Apagar"/>.</summary>
    public string PastaDeDados => _pasta;

    /// <summary>A maior versão de esquema que este banco conhece.</summary>
    public int VersaoConhecida => _migracoes.Count;

    /// <summary>
    /// Cria a pasta e o arquivo se faltarem e aplica os passos de esquema que ainda não rodaram. Chamar duas vezes não muda nada.
    /// </summary>
    /// <exception cref="EsquemaMaisNovoException">O arquivo foi criado por uma versão mais nova do app.</exception>
    public void Abrir()
    {
        lock (_trava)
        {
            Directory.CreateDirectory(_pasta);

            using var conexao = CriarConexao();
            Executar(conexao, "CREATE TABLE IF NOT EXISTS esquema_versao (versao INTEGER NOT NULL PRIMARY KEY, aplicada_em TEXT NOT NULL);");

            var atual = LerVersaoDoEsquema(conexao);
            if (atual > VersaoConhecida)
            {
                throw new EsquemaMaisNovoException(atual, VersaoConhecida);
            }

            foreach (var migracao in _migracoes.Where(m => m.Versao > atual))
            {
                using var transacao = conexao.BeginTransaction();
                try
                {
                    AplicarMigracao(conexao, transacao, migracao);
                    transacao.Commit();
                }
                catch
                {
                    transacao.Rollback();
                    throw;
                }
            }
        }
    }

    /// <summary>A versão do esquema gravada no arquivo (0 se ainda não há nenhum passo aplicado).</summary>
    /// <returns>A versão.</returns>
    public int VersaoDoEsquema()
    {
        lock (_trava)
        {
            using var conexao = CriarConexao();

            return LerVersaoDoEsquema(conexao);
        }
    }

    /// <summary>Abre uma conexão nova, já com <c>foreign_keys=ON</c> e o diário em WAL. Quem pede fecha (<c>using</c>).</summary>
    /// <returns>A conexão aberta.</returns>
    public SqliteConnection CriarConexao()
    {
        Directory.CreateDirectory(_pasta);
        var conexao = new SqliteConnection(_textoDeConexao);
        conexao.Open();
        try
        {
            Executar(conexao, "PRAGMA journal_mode=WAL;");
            Executar(conexao, "PRAGMA foreign_keys=ON;");
        }
        catch
        {
            conexao.Dispose();
            throw;
        }

        return conexao;
    }

    /// <summary>Lê uma configuração.</summary>
    /// <param name="chave">O nome da configuração.</param>
    /// <returns>O valor, ou <c>null</c> se nunca foi gravada.</returns>
    public string? LerConfiguracao(string chave)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(chave);

        using var conexao = CriarConexao();
        using var comando = conexao.CreateCommand();
        comando.CommandText = "SELECT valor FROM configuracao WHERE chave = $chave;";
        comando.Parameters.AddWithValue("$chave", chave);

        return comando.ExecuteScalar() as string;
    }

    /// <summary>Grava (ou troca) uma configuração.</summary>
    /// <param name="chave">O nome da configuração.</param>
    /// <param name="valor">O valor. Nunca um segredo.</param>
    public void GravarConfiguracao(string chave, string valor)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(chave);
        ArgumentNullException.ThrowIfNull(valor);

        using var conexao = CriarConexao();
        using var comando = conexao.CreateCommand();
        comando.CommandText = "INSERT INTO configuracao (chave, valor) VALUES ($chave, $valor) ON CONFLICT(chave) DO UPDATE SET valor = excluded.valor;";
        comando.Parameters.AddWithValue("$chave", chave);
        comando.Parameters.AddWithValue("$valor", valor);
        comando.ExecuteNonQuery();
    }

    /// <summary>
    /// Apaga todos os dados do banco e deixa só o esquema vazio. É o que "Sair" faz. Tudo (apagar as tabelas e recriar o esquema) acontece numa única
    /// transação, com o arquivo no lugar: quem abre uma conexão no meio, de qualquer thread (uma tela relendo o estado, um ciclo que ainda não parou),
    /// vê o banco de antes ou o vazio já com o esquema, nunca um arquivo sem tabelas nem um arquivo novo reanimado pelo diário (<c>-wal</c>) velho.
    /// Apagar o arquivo e recriá-lo, em dois passos, não tem essa garantia (e no Windows nem apaga com uma conexão aberta). O que sobrou nas páginas
    /// livres e no diário é zerado em seguida (<c>secure_delete</c>, <c>VACUUM</c>, <c>wal_checkpoint</c>). A pasta das fotos dos produtos
    /// (<see cref="Cadastros.CacheDeImagensDoProduto.NomeDaPasta"/>) também sai: nada da conta anterior fica neste computador.
    /// </summary>
    public void Apagar()
    {
        lock (_trava)
        {
            ApagarAPastaDeImagens();
            try
            {
                LimparEmUmaTransacao();
            }
            catch (SqliteException excecao) when (excecao.SqliteErrorCode is SqliteCorrompido or SqliteNaoEUmBanco)
            {
                // Arquivo danificado: não há o que limpar por dentro, e sair da conta não pode ficar preso nele. Só aqui se apaga o arquivo.
                ApagarOsArquivos();
                Abrir();
            }
        }
    }

    private void ApagarAPastaDeImagens()
    {
        try
        {
            var pasta = Path.Combine(_pasta, Cadastros.CacheDeImagensDoProduto.NomeDaPasta);
            if (Directory.Exists(pasta))
            {
                Directory.Delete(pasta, recursive: true);
            }
        }
        catch (Exception excecao) when (excecao is IOException or UnauthorizedAccessException)
        {
            // Uma foto em uso (o Windows não apaga arquivo aberto) não impede sair da conta; o que sobrar é só foto de produto, sem dado da conta.
        }
    }

    private const int SqliteCorrompido = 11;
    private const int SqliteNaoEUmBanco = 26;

    private void LimparEmUmaTransacao()
    {
        Directory.CreateDirectory(_pasta);

        using var conexao = CriarConexao();
        Executar(conexao, "PRAGMA secure_delete=ON;");
        Executar(conexao, "PRAGMA foreign_keys=OFF;");

        using (var transacao = conexao.BeginTransaction(deferred: false))
        {
            try
            {
                foreach (var (tipo, nome) in ListarObjetos(conexao, transacao))
                {
                    using var comando = conexao.CreateCommand();
                    comando.Transaction = transacao;
                    comando.CommandText = $"DROP {tipo} IF EXISTS \"{nome.Replace("\"", "\"\"", StringComparison.Ordinal)}\";";
                    comando.ExecuteNonQuery();
                }

                CriarTabelaDeVersao(conexao, transacao);
                foreach (var migracao in _migracoes)
                {
                    AplicarMigracao(conexao, transacao, migracao);
                }

                transacao.Commit();
            }
            catch
            {
                transacao.Rollback();
                throw;
            }
        }

        try
        {
            Executar(conexao, "VACUUM;");
            Executar(conexao, "PRAGMA wal_checkpoint(TRUNCATE);");
        }
        catch (SqliteException excecao) when (excecao.SqliteErrorCode is SqliteOcupado or SqliteBloqueado)
        {
            // Outra conexão está no meio de uma operação: a limpeza já valeu (os dados saíram e as páginas livres foram zeradas); o encolhimento
            // do arquivo e do diário fica para o próximo checkpoint do SQLite.
        }
    }

    private const int SqliteOcupado = 5;
    private const int SqliteBloqueado = 6;

    private void ApagarOsArquivos()
    {
        SqliteConnection.ClearAllPools();

        foreach (var sufixo in new[] { string.Empty, "-wal", "-shm", "-journal" })
        {
            var arquivo = CaminhoDoArquivo + sufixo;
            if (File.Exists(arquivo))
            {
                File.Delete(arquivo);
            }
        }
    }

    private static List<(string Tipo, string Nome)> ListarObjetos(SqliteConnection conexao, SqliteTransaction transacao)
    {
        // Índices e gatilhos caem junto com a tabela deles; as tabelas internas do SQLite (sqlite_sequence...) não são nossas.
        using var comando = conexao.CreateCommand();
        comando.Transaction = transacao;
        comando.CommandText = "SELECT type, name FROM sqlite_master WHERE type IN ('table', 'view') AND name NOT LIKE 'sqlite_%';";
        using var leitor = comando.ExecuteReader();
        var objetos = new List<(string, string)>();
        while (leitor.Read())
        {
            objetos.Add((leitor.GetString(0).ToUpperInvariant(), leitor.GetString(1)));
        }

        return objetos;
    }

    private static void CriarTabelaDeVersao(SqliteConnection conexao, SqliteTransaction? transacao)
    {
        using var comando = conexao.CreateCommand();
        comando.Transaction = transacao;
        comando.CommandText = "CREATE TABLE IF NOT EXISTS esquema_versao (versao INTEGER NOT NULL PRIMARY KEY, aplicada_em TEXT NOT NULL);";
        comando.ExecuteNonQuery();
    }

    private static void AplicarMigracao(SqliteConnection conexao, SqliteTransaction transacao, Migracao migracao)
    {
        using (var comando = conexao.CreateCommand())
        {
            comando.Transaction = transacao;
            comando.CommandText = migracao.Sql;
            comando.ExecuteNonQuery();
        }

        using var registro = conexao.CreateCommand();
        registro.Transaction = transacao;
        registro.CommandText = "INSERT INTO esquema_versao (versao, aplicada_em) VALUES ($versao, $em);";
        registro.Parameters.AddWithValue("$versao", migracao.Versao);
        registro.Parameters.AddWithValue("$em", DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture));
        registro.ExecuteNonQuery();
    }

    private static int LerVersaoDoEsquema(SqliteConnection conexao)
    {
        using var comando = conexao.CreateCommand();
        comando.CommandText = "SELECT COALESCE(MAX(versao), 0) FROM esquema_versao;";

        return Convert.ToInt32(comando.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    private static void Executar(SqliteConnection conexao, string sql)
    {
        using var comando = conexao.CreateCommand();
        comando.CommandText = sql;
        comando.ExecuteNonQuery();
    }
}
