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
                    using (var comando = conexao.CreateCommand())
                    {
                        comando.Transaction = transacao;
                        comando.CommandText = migracao.Sql;
                        comando.ExecuteNonQuery();
                    }

                    using (var registro = conexao.CreateCommand())
                    {
                        registro.Transaction = transacao;
                        registro.CommandText = "INSERT INTO esquema_versao (versao, aplicada_em) VALUES ($versao, $em);";
                        registro.Parameters.AddWithValue("$versao", migracao.Versao);
                        registro.Parameters.AddWithValue("$em", DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture));
                        registro.ExecuteNonQuery();
                    }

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
    /// Apaga o banco inteiro (o <c>dados.db</c> e os arquivos <c>-wal</c> e <c>-shm</c>) e recria um vazio, só com o esquema. É o que "Sair" faz.
    /// </summary>
    public void Apagar()
    {
        lock (_trava)
        {
            // Solta as conexões guardadas no pool, senão o Windows não deixa apagar o arquivo.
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

        Abrir();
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
