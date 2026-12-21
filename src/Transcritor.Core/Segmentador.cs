using Whisper.net;

namespace Transcritor.Core;

public enum Canal { Eu, Outros }

public readonly record struct Trecho(Canal Canal, long Inicio, long Fim);

public interface IDetectorVoz : IDisposable
{
    /// <summary>Segundos de voz no bloco.</summary>
    double Voz(float[] bloco);
}

/// <summary>Silero VAD em fluxo: o estado da rede é mantido entre blocos.</summary>
public sealed class DetectorSilero : IDetectorVoz
{
    private readonly WhisperVadFactory _fabrica;
    private readonly WhisperVadProcessor _proc;

    public DetectorSilero()
    {
        _fabrica = WhisperVadFactory.FromPath(Config.CaminhoModelo("ggml-silero-v6.2.0.bin"));
        _proc = _fabrica.CreateBuilder().WithThreads(1).WithThreshold(0.5f)
            .WithMinSpeechDuration(TimeSpan.Zero).WithMinSilenceDuration(TimeSpan.Zero)
            .WithSpeechPadding(TimeSpan.Zero).Build();
        // Sem isto o estado da rede começa com lixo de memória e, às vezes, nenhuma fala é detectada.
        _proc.ResetState();
    }

    public double Voz(float[] bloco)
    {
        double total = 0;
        foreach (var s in _proc.DetectSpeechNoReset(bloco)) total += (s.End - s.Start).TotalSeconds;
        return total;
    }

    public void Dispose() { _proc.Dispose(); _fabrica.Dispose(); }
}

/// <summary>Divide uma trilha em trechos de fala, cortando nas pausas.</summary>
public sealed class Segmentador(Canal canal, ArquivoWav wav, IDetectorVoz detector, Action<Trecho> emitir)
{
    public const int Bloco = 4096; // 256 ms
    private const int BlocosDePausa = 3;
    private const long CorteSuave = 12 * ArquivoWav.Taxa, CorteForcado = 20 * ArquivoWav.Taxa;
    private const double VozMinima = 0.2;

    private readonly float[] _bloco = new float[Bloco];
    private readonly Queue<(long pos, float energia)> _recentes = new();
    private long _pos, _inicio = -1, _fimVoz, _fimAnterior;
    private int _silencios;
    private double _voz;

    /// <summary>Consome o que já foi gravado. Com <paramref name="final"/>, fecha também o último trecho.</summary>
    public void Avancar(bool final = false, CancellationToken ct = default)
    {
        while (wav.Amostras - _pos >= Bloco || (final && _pos < wav.Amostras))
        {
            ct.ThrowIfCancellationRequested();
            wav.Ler(_pos, _bloco);
            Processar();
            _pos += Bloco;
        }
        if (final && _inicio >= 0) Emitir(Math.Min(wav.Amostras, _fimVoz + Bloco));
    }

    private void Processar()
    {
        float pico = 0, energia = 0;
        foreach (var a in _bloco) { pico = Math.Max(pico, Math.Abs(a)); energia += a * a; }
        double voz = pico < 0.0015f ? 0 : detector.Voz(_bloco); // silêncio não gasta CPU
        long fimBloco = _pos + Bloco;

        if (voz >= 0.06)
        {
            if (_inicio < 0) { _inicio = Math.Max(_fimAnterior, _pos - Bloco); _voz = 0; _recentes.Clear(); }
            _fimVoz = fimBloco; _voz += voz; _silencios = 0;
        }
        else _silencios++;

        if (_inicio < 0) return;
        _recentes.Enqueue((_pos, energia));
        if (_recentes.Count > 12) _recentes.Dequeue();
        long duracao = fimBloco - _inicio;

        if (_silencios >= BlocosDePausa) Emitir(_fimVoz + Bloco);
        else if (duracao >= CorteSuave && _silencios >= 1) Emitir(fimBloco);
        else if (duracao >= CorteForcado)
        {
            // Fala contínua: corta no ponto mais silencioso dos últimos 3 s.
            long corte = _recentes.MinBy(r => r.energia).pos + Bloco / 2;
            Emitir(corte);
            _inicio = corte; _voz = VozMinima;
        }
    }

    private void Emitir(long fim)
    {
        if (_voz >= VozMinima) emitir(new Trecho(canal, _inicio, fim));
        _fimAnterior = fim; _inicio = -1; _recentes.Clear();
    }
}
