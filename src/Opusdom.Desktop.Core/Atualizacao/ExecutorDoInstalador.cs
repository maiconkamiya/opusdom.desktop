using System;
using System.Diagnostics;
using System.IO;

namespace Opusdom.Desktop.Core.Atualizacao;

/// <summary>Abre o instalador conferido. É uma interface para os testes usarem um falso (o real pede permissão de administrador ao Windows).</summary>
public interface IExecutorDoInstalador
{
    /// <summary>Abre o instalador. Volta assim que ele é aberto (não espera o fim).</summary>
    /// <param name="caminhoDoInstalador">O caminho do <c>.exe</c> já conferido.</param>
    /// <exception cref="System.ComponentModel.Win32Exception">O Windows não abriu o programa; com <c>NativeErrorCode</c> 1223 o usuário recusou o pedido de permissão (UAC).</exception>
    void Executar(string caminhoDoInstalador);
}

/// <summary>
/// O executor real: <c>Process.Start</c> com <c>UseShellExecute</c> e o verbo <c>runas</c> (o instalador pede administrador), nos argumentos <c>/S</c>
/// (instalação silenciosa) e <c>/REABRIR</c> (o instalador abre o app de novo, sem privilégio de administrador, ao terminar).
/// </summary>
public sealed class ExecutorDoInstalador : IExecutorDoInstalador
{
    /// <summary>Os argumentos do instalador.</summary>
    public const string Argumentos = "/S /REABRIR";

    /// <summary>O código do Windows para "operação cancelada pelo usuário" (UAC recusado).</summary>
    public const int CodigoDePermissaoRecusada = 1223;

    /// <inheritdoc />
    public void Executar(string caminhoDoInstalador)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(caminhoDoInstalador);

        var inicio = new ProcessStartInfo(caminhoDoInstalador, Argumentos)
        {
            UseShellExecute = true,
            Verb = "runas",
            WorkingDirectory = Path.GetDirectoryName(caminhoDoInstalador) ?? string.Empty,
        };

        using var processo = Process.Start(inicio);
    }

    /// <inheritdoc />
    public override string ToString() => nameof(ExecutorDoInstalador);
}
