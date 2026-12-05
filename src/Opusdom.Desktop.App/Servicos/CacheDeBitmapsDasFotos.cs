using System;
using System.Collections.Generic;
using System.IO;

using Avalonia.Media.Imaging;

namespace Opusdom.Desktop.App.Servicos;

/// <summary>
/// Os bitmaps das fotos já decodificados, no máximo <see cref="Capacidade"/> na memória (o que ficou mais tempo sem uso sai primeiro). A foto é decodificada já na
/// largura em que aparece (96 px nas listas, 480 px na janela de informações), então uma lista com centenas de produtos não guarda centenas de fotos grandes.
/// Os bitmaps que saem do cache não são descartados à força: uma tela que ainda os mostra continua desenhando, e o coletor de lixo cuida do resto.
/// </summary>
internal static class CacheDeBitmapsDasFotos
{
    /// <summary>Quantos bitmaps ficam na memória ao mesmo tempo.</summary>
    public const int Capacidade = 200;

    private static readonly object Trava = new();
    private static readonly Dictionary<(string Caminho, int Largura), LinkedListNode<(string Caminho, int Largura, Bitmap Bitmap)>> Indice = [];
    private static readonly LinkedList<(string Caminho, int Largura, Bitmap Bitmap)> PorUso = new();

    /// <summary>Quantos bitmaps estão na memória agora.</summary>
    public static int Quantidade
    {
        get
        {
            lock (Trava)
            {
                return Indice.Count;
            }
        }
    }

    /// <summary>Devolve o bitmap do arquivo na largura pedida, decodificando-o se ainda não está na memória.</summary>
    /// <param name="caminho">O arquivo da foto.</param>
    /// <param name="largura">A largura de decodificação, em pixels.</param>
    /// <returns>O bitmap, ou <c>null</c> se o arquivo não existe ou não é uma imagem que o Avalonia decodifica.</returns>
    public static Bitmap? Obter(string caminho, int largura)
    {
        lock (Trava)
        {
            if (Indice.TryGetValue((caminho, largura), out var no))
            {
                PorUso.Remove(no);
                PorUso.AddFirst(no);

                return no.Value.Bitmap;
            }
        }

        Bitmap bitmap;
        try
        {
            using var fluxo = File.OpenRead(caminho);
            bitmap = Bitmap.DecodeToWidth(fluxo, largura, BitmapInterpolationMode.MediumQuality);
        }
        catch (Exception excecao) when (excecao is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or InvalidOperationException or InvalidDataException)
        {
            return null;
        }

        lock (Trava)
        {
            if (Indice.TryGetValue((caminho, largura), out var existente))
            {
                return existente.Value.Bitmap;
            }

            var novo = PorUso.AddFirst((caminho, largura, bitmap));
            Indice[(caminho, largura)] = novo;
            while (Indice.Count > Capacidade && PorUso.Last is { } ultimo)
            {
                PorUso.RemoveLast();
                Indice.Remove((ultimo.Value.Caminho, ultimo.Value.Largura));
            }

            return bitmap;
        }
    }

    /// <summary>Esquece todos os bitmaps (os testes usam).</summary>
    public static void Limpar()
    {
        lock (Trava)
        {
            Indice.Clear();
            PorUso.Clear();
        }
    }
}
