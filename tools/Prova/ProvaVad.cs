using Transcritor.Core;
using Whisper.net;

/// <summary>Recria o detector várias vezes sobre o mesmo áudio; o total de voz tem de ser sempre igual.</summary>
static class ProvaVad
{
    public static void Executar(string arquivo, int vezes)
    {
        using var wav = ArquivoWav.Abrir(arquivo);
        var blocos = new List<float[]>();
        for (long p = 0; p + Segmentador.Bloco <= Math.Min(wav.Amostras, 40 * ArquivoWav.Taxa); p += Segmentador.Bloco)
        { var b = new float[Segmentador.Bloco]; wav.Ler(p, b); blocos.Add(b); }
        var reais = Enumerable.Range(0, vezes).Select(_ => { using var d = new DetectorSilero(); return blocos.Sum(d.Voz).ToString("F1"); });
        Console.WriteLine($"DetectorSilero: {string.Join(" ", reais.Distinct())}s");
        foreach (bool zerar in new[] { false, true })
        {
            var totais = new List<string>();
            for (int i = 0; i < vezes; i++)
            {
                using var f = WhisperVadFactory.FromPath(Config.CaminhoModelo("ggml-silero-v6.2.0.bin"));
                using var p = f.CreateBuilder().WithThreads(1).WithThreshold(0.5f).WithMinSpeechDuration(TimeSpan.Zero)
                    .WithMinSilenceDuration(TimeSpan.Zero).WithSpeechPadding(TimeSpan.Zero).Build();
                if (zerar) p.ResetState();
                double t = 0;
                foreach (var b in blocos) foreach (var s in p.DetectSpeechNoReset(b)) t += (s.End - s.Start).TotalSeconds;
                totais.Add(t.ToString("F1"));
            }
            Console.WriteLine($"zerar={zerar}: {string.Join(" ", totais.GroupBy(x => x).Select(g => $"{g.Key}s x{g.Count()}"))}");
        }
    }
}
