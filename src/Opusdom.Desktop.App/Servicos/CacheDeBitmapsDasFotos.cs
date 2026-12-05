using System;
using System.Collections.Generic;
using System.IO;

using Avalonia.Media.Imaging;

namespace Opusdom.Desktop.App.Servicos;

/// <summary>
/// Os bitmaps das fotos já decodificados, no máximo <see cref="Capacidade"/> na memória (o que ficou mais tempo sem uso sai primeiro). A foto é decodificada já na
/// medida em que aparece (o <b>maior lado</b> com 96 px nas listas e 480 px na janela de informações: a foto larga ou alta mantém a proporção e fica nítida
/// inteira no quadro), então uma lista com centenas de produtos não guarda centenas de fotos grandes.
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

    /// <summary>Devolve o bitmap do arquivo com o maior lado na medida pedida, decodificando-o se ainda não está na memória.</summary>
    /// <param name="caminho">O arquivo da foto.</param>
    /// <param name="largura">A medida do maior lado (largura da foto larga ou quadrada, altura da foto alta), em pixels.</param>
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
            bitmap = Decodificar(caminho, largura);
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

    /// <summary>
    /// Decodifica pelo maior lado: primeiro pela largura (a foto larga ou quadrada já sai com o lado maior na medida pedida) e, se a foto é mais alta que larga,
    /// de novo pela altura. Decodificar a foto alta só pela largura a deixaria com poucos pixels de altura e borrada no quadro.
    /// </summary>
    private static Bitmap Decodificar(string caminho, int lado)
    {
        var porLargura = Abrir(caminho, lado, pelaAltura: false);
        if (porLargura.PixelSize.Height <= porLargura.PixelSize.Width)
        {
            return porLargura;
        }

        porLargura.Dispose();

        return Abrir(caminho, lado, pelaAltura: true);
    }

    private static Bitmap Abrir(string caminho, int lado, bool pelaAltura)
    {
        using var fluxo = File.OpenRead(caminho);

        return pelaAltura
            ? Bitmap.DecodeToHeight(fluxo, lado, BitmapInterpolationMode.MediumQuality)
            : Bitmap.DecodeToWidth(fluxo, lado, BitmapInterpolationMode.MediumQuality);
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
