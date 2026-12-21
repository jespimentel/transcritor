using System.Diagnostics;
using System.Runtime.InteropServices;
using Transcritor.Core;

static class Longa
{
    /// <summary>Os dois lados falam alternadamente (fala de um, pausa, fala do outro), em velocidade acelerada.</summary>
    public static async Task Executar(string arquivo, int minutos, int velocidade, string pasta)
    {
        using var origem = ArquivoWav.Abrir(arquivo);
        var fala = new float[origem.Amostras]; origem.Ler(0, fala);
        var pcm = fala.Select(a => (short)(a * 32767)).ToArray();
        long total = minutos * 60L * ArquivoWav.Taxa, turno = pcm.Length + 15 * ArquivoWav.Taxa;
        var rel = Stopwatch.StartNew();
        async Task Gravar(Canal c, ArquivoWav wav, CancellationToken ct)
        {
            var bloco = new short[1600];
            while (wav.Amostras < total && !ct.IsCancellationRequested)
            {
                while (wav.Amostras < Math.Min(total, (long)(rel.Elapsed.TotalSeconds * velocidade * ArquivoWav.Taxa)))
                {
                    for (int i = 0; i < bloco.Length; i++)
                    {
                        long p = wav.Amostras + i, q = p % turno;
                        bloco[i] = p / turno % 2 == (int)c && q < pcm.Length ? pcm[q] : (short)0;
                    }
                    wav.Anexar(MemoryMarshal.AsBytes(bloco.AsSpan()));
                }
                await Task.Delay(50, CancellationToken.None);
            }
        }
        var s = new Sessao(new Config { PastaTranscricoes = pasta }, Console.WriteLine, Gravar);
        for (int m = 5; m <= minutos; m += 5)
        {
            while (rel.Elapsed.TotalMinutes * velocidade < m) await Task.Delay(500);
            using var p = Process.GetCurrentProcess();
            Console.WriteLine($"min {m}: RAM {p.WorkingSet64 >> 20} MB, privada {p.PrivateMemorySize64 >> 20} MB, handles {p.HandleCount}, fila {s.UltimoAtraso.TotalSeconds:F0}s de áudio, linhas {File.ReadLines(PastaSessao.Texto(s.Pasta)).Count()}");
        }
        await s.Parar();
        Console.WriteLine($"fim em {rel.Elapsed.TotalMinutes:F1} min, linhas {File.ReadLines(PastaSessao.Texto(s.Pasta)).Count()}, {s.Pasta}");
    }

    public static void Detectar(int vezes)
    {
        var c = new Config();
        for (int i = 0; i <= vezes; i++)
        {
            var r = Fontes.EmReuniao(c);
            if (i % (vezes / 4) != 0) continue;
            using var p = Process.GetCurrentProcess();
            Console.WriteLine($"{i}: reunião={r ?? "nenhuma"} RAM privada {p.PrivateMemorySize64 >> 20} MB, handles {p.HandleCount}, CPU {p.TotalProcessorTime.TotalSeconds:F1}s");
        }
    }
}
