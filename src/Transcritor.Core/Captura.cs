using System.Diagnostics;
using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;
using NAudio.Wave;

namespace Transcritor.Core;

/// <summary>Grava uma fonte na trilha e a reabre se cair (troca de fone, Teams reiniciado).</summary>
public sealed class Captura(string nome, ArquivoWav wav, long inicioQpc, Func<Task<Captura.Fonte?>> abrir, Action<string> avisar)
{
    public sealed record Fonte(WasapiRecorder Gravador, string Descricao, Func<bool> Ativa, bool EnviaSempre = false);

    private const long Qpc = 10_000_000; // unidades de 100 ns
    private readonly Lock _trava = new();
    private string? _ultimoAviso;
    private bool _temSinal;
    private long _ultimoPacote;
    private volatile bool _reabrir;
    public volatile bool Pausada;
    /// <summary>PC suspenso: nada é gravado, nem silêncio.</summary>
    public volatile bool Suspensa;

    public void Reabrir() => _reabrir = true;

    public static long AgoraQpc() => (long)(Stopwatch.GetTimestamp() * ((double)Qpc / Stopwatch.Frequency));

    public async Task Executar(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var fonte = await abrir();
                if (fonte is null) Avisar($"{nome}: aguardando o aplicativo abrir");
                else await Gravar(fonte, ct);
                await Task.Delay(1000, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
            catch (Exception e)
            {
                Avisar($"{nome}: {e.Message}");
                await Task.Delay(1000, CancellationToken.None);
            }
        }
    }

    private async Task Gravar(Fonte fonte, CancellationToken ct)
    {
        var fim = new TaskCompletionSource<Exception?>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var g = fonte.Gravador;
        g.DataAvailable += (dados, flags, _, qpc) =>
        {
            try { Receber(dados, flags.HasFlag(AudioClientBufferFlags.Silent), (long)qpc); }
            catch (Exception e) { fim.TrySetResult(e); }
        };
        g.RecordingStopped += (_, e) => fim.TrySetResult(e.Exception);
        long abertura = AgoraQpc();
        _temSinal = _reabrir = false;
        Volatile.Write(ref _ultimoPacote, abertura);
        g.StartRecording();
        Avisar($"{nome}: gravando ({fonte.Descricao})");
        try
        {
            while (!fim.Task.IsCompleted && !_reabrir && fonte.Ativa())
            {
                await await Task.WhenAny(fim.Task, Task.Delay(1000, ct));
                if (Suspensa) continue;
                Completar();
                if (fonte.EnviaSempre && AgoraQpc() - Volatile.Read(ref _ultimoPacote) > 5 * Qpc) break; // travou: reabre
                if (!_temSinal && !Pausada && AgoraQpc() - abertura > 60 * Qpc)
                    Avisar($"{nome}: nenhum som recebido há 1 minuto ({fonte.Descricao})");
            }
        }
        finally { g.StopRecording(); }
        if (fim.Task.IsCompleted && fim.Task.Result is { } erro) throw erro;
    }

    private void Receber(ReadOnlySpan<byte> dados, bool silencio, long qpc)
    {
        Volatile.Write(ref _ultimoPacote, AgoraQpc());
        if (Pausada || Suspensa) return;
        int n = dados.Length / 2;
        if (!_temSinal && !silencio)
            foreach (var a in MemoryMarshal.Cast<byte, short>(dados)) if (a is > 30 or < -30) { _temSinal = true; break; }
        long agora = AgoraQpc();
        if (Math.Abs(agora - qpc) > 5 * Qpc) qpc = agora - n * Qpc / ArquivoWav.Taxa; // fonte sem horário válido
        // Preenche pausas e quedas com silêncio, mantendo as duas trilhas no mesmo relógio.
        lock (_trava)
        {
            long falta = Falta(qpc);
            if (falta > ArquivoWav.Taxa / 5) wav.AnexarSilencio(falta);
            if (silencio) wav.AnexarSilencio(n); else wav.Anexar(dados);
        }
    }

    // A saída de som não envia nada quando está ociosa; sem isto, a última fala só seria transcrita no próximo som.
    private void Completar()
    {
        lock (_trava)
        {
            long falta = Falta(AgoraQpc() - Qpc * 3 / 2);
            if (falta > ArquivoWav.Taxa / 2) wav.AnexarSilencio(falta);
        }
    }

    private long Falta(long qpc) => (qpc - inicioQpc) * ArquivoWav.Taxa / Qpc - wav.Amostras;

    private void Avisar(string texto)
    {
        if (texto == _ultimoAviso) return;
        _ultimoAviso = texto;
        avisar(texto);
    }
}

public static class Fontes
{
    private static readonly WaveFormat Formato = new(ArquivoWav.Taxa, 16, 1);

    public static async Task<Captura.Fonte?> Microfone(Config config)
    {
        var (mic, mesmo) = Escolher(DataFlow.Capture, config.Aplicativos);
        var g = await new WasapiRecorderBuilder().WithDevice(mic).WithSharedMode()
            .WithFormat(Formato).WithBufferLength(500).BuildAsync();
        return new(g, mic.FriendlyName, mesmo, EnviaSempre: true);
    }

    public static async Task<Captura.Fonte?> Aplicativo(Config config)
    {
        var emReuniao = EmReuniao(config);
        foreach (var nome in config.Aplicativos.OrderByDescending(n => n == emReuniao))
        {
            if (nome == "*") // tudo, menos este programa
                return new(await PorProcesso(Environment.ProcessId, ProcessLoopbackMode.ExcludeTargetProcessTree), "todo o som do PC", () => true);

            // O processo mais antigo é a raiz; a captura inclui os filhos dele.
            var p = Process.GetProcessesByName(nome).OrderBy(x => x.StartTime).FirstOrDefault();
            if (p is null) continue;
            bool Ativa() => !p.HasExited && (EmReuniao(config) ?? nome) == nome;
            if (!config.AplicativosPelaSaidaDeSom.Contains(nome, StringComparer.OrdinalIgnoreCase))
                return new(await PorProcesso(p.Id, ProcessLoopbackMode.IncludeTargetProcessTree), nome, Ativa);

            var (saida, mesma) = Escolher(DataFlow.Render, [nome]);
            var g = await new WasapiRecorderBuilder().WithDevice(saida).WithLoopbackCapture().WithSharedMode()
                .WithFormat(Formato).WithBufferLength(500).BuildAsync();
            return new(g, $"{nome}, em {saida.FriendlyName}", () => Ativa() && mesma());
        }
        return null;
    }

    private static Task<WasapiRecorder> PorProcesso(int pid, ProcessLoopbackMode modo) =>
        new WasapiRecorderBuilder().WithProcessLoopback((uint)pid, modo).WithFormat(Formato).WithBufferLength(500).BuildAsync();

    /// <summary>O aplicativo da lista que está com o microfone aberto, sinal de que há reunião nele.</summary>
    public static string? EmReuniao(Config config) => QuemUsa(config, DataFlow.Capture);

    /// <summary>O mudo pode soltar o microfone; por isso o som do próprio aplicativo também conta como reunião em curso.</summary>
    public static bool TocandoSom(string nome)
    {
        using var en = new MMDeviceEnumerator();
        using var d = EmUso(en, DataFlow.Render, nome);
        return d is not null;
    }

    private static string? QuemUsa(Config config, DataFlow sentido)
    {
        using var en = new MMDeviceEnumerator();
        foreach (var nome in config.Aplicativos)
        {
            using var d = EmUso(en, sentido, nome);
            if (d is not null) return nome;
        }
        return null;
    }

    /// <summary>
    /// Dispositivo que a reunião usa ou, sem reunião, o padrão do Windows.
    /// A função devolvida diz se a escolha ainda vale: ao trocar de fone, ela dá falso e a captura reabre no novo.
    /// </summary>
    private static (MMDevice, Func<bool>) Escolher(DataFlow sentido, string[] nomes)
    {
        using var en = new MMDeviceEnumerator();
        var d = nomes.Select(n => EmUso(en, sentido, n)).FirstOrDefault(x => x is not null);
        bool padrao = d is null;
        d ??= en.GetDefaultAudioEndpoint(sentido, Role.Communications);
        string id = d.ID;
        return (d, () =>
        {
            using var e = new MMDeviceEnumerator();
            using var atual = nomes.Select(n => EmUso(e, sentido, n)).FirstOrDefault(x => x is not null)
                ?? (padrao ? e.GetDefaultAudioEndpoint(sentido, Role.Communications) : null);
            return atual is null || atual.ID == id;
        });
    }

    private static MMDevice? EmUso(MMDeviceEnumerator en, DataFlow sentido, string nome)
    {
        var pids = new HashSet<uint>();
        foreach (var p in Process.GetProcessesByName(nome)) using (p) pids.Add((uint)p.Id);
        if (pids.Count == 0) return null;
        foreach (var d in en.EnumerateAudioEndPoints(sentido, DeviceState.Active))
        {
            try
            {
                var sessoes = d.AudioSessionManager.Sessions;
                for (int i = 0; i < sessoes.Count; i++)
                    using (var s = sessoes[i])
                        if (s.State == AudioSessionState.AudioSessionStateActive && pids.Contains(s.GetProcessID)) return d;
            }
            catch (COMException) { } // dispositivo removido durante a consulta
            d.Dispose();
        }
        return null;
    }
}
