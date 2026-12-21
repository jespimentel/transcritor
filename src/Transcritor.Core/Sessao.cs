using System.Globalization;
using System.Text;
using System.Threading.Channels;

namespace Transcritor.Core;

/// <summary>Uma pasta por reunião: transcricao.txt, eu.wav, outros.wav e, após revisão, transcricao-revisada.txt.</summary>
public static class PastaSessao
{
    private const string Formato = "yyyy-MM-dd_HH'h'mm'm'ss";

    public static string Nova(string raiz, DateTime inicio) =>
        Directory.CreateDirectory(Path.Combine(raiz, inicio.ToString(Formato, CultureInfo.InvariantCulture))).FullName;

    /// <summary>Se a pasta foi renomeada, os horários passam a contar do zero.</summary>
    public static DateTime Inicio(string pasta) =>
        DateTime.TryParseExact(Path.GetFileName(Path.TrimEndingDirectorySeparator(pasta)), Formato,
            CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : DateTime.MinValue;

    public static string Wav(string pasta, Canal c) => Path.Combine(pasta, c == Canal.Eu ? "eu.wav" : "outros.wav");
    public static string Texto(string pasta) => Path.Combine(pasta, "transcricao.txt");
    public static string Revisada(string pasta) => Path.Combine(pasta, "transcricao-revisada.txt");

    public static string Linha(DateTime inicio, Trecho t, string texto) =>
        $"[{inicio.AddSeconds((double)t.Inicio / ArquivoWav.Taxa):HH:mm:ss}] [{t.Canal}] {texto}";

    public static string[] Recentes(string raiz, int n) => !Directory.Exists(raiz) ? [] :
        Directory.GetDirectories(raiz).Where(p => File.Exists(Wav(p, Canal.Eu)) || File.Exists(Wav(p, Canal.Outros)))
            .OrderByDescending(Directory.GetCreationTime).Take(n).ToArray();
}

/// <summary>Captura e transcreve ao vivo.</summary>
public sealed class Sessao
{
    private readonly CancellationTokenSource _fim = new();
    private readonly Captura[] _capturas;
    private readonly ArquivoWav[] _wavs;
    private readonly Task _gravacao, _segmentacao, _transcricao;
    private readonly DateTime _inicio;
    private readonly Action<string> _avisar;

    public string Pasta { get; }
    /// <summary>Atraso da última linha gravada, da fala até o arquivo.</summary>
    public TimeSpan UltimoAtraso { get; private set; }

    /// <param name="gravar">Substitui a captura real nos testes.</param>
    public Sessao(Config config, Action<string> avisar, Func<Canal, ArquivoWav, CancellationToken, Task>? gravar = null)
    {
        _avisar = avisar;
        // Carrega os modelos antes de criar a pasta: se falharem, nada fica pela metade.
        var modelo = new Reconhecedor(config.ModeloAoVivo, config, margem: 300);
        IDetectorVoz[] detectores = [new DetectorSilero(), new DetectorSilero()];
        _inicio = DateTime.Now;
        long qpc = Captura.AgoraQpc();
        Pasta = PastaSessao.Nova(config.PastaTranscricoes, _inicio);
        _wavs = [ArquivoWav.Criar(PastaSessao.Wav(Pasta, Canal.Eu)), ArquivoWav.Criar(PastaSessao.Wav(Pasta, Canal.Outros))];
        File.WriteAllText(PastaSessao.Texto(Pasta), "", new UTF8Encoding(true));
        _capturas = gravar is not null ? [] :
        [
            new("Eu", _wavs[0], qpc, () => Fontes.Microfone(config), avisar),
            new("Outros", _wavs[1], qpc, () => Fontes.Aplicativo(config), avisar),
        ];
        var fila = Channel.CreateUnbounded<Trecho>();
        _gravacao = gravar is not null
            ? Task.WhenAll(_wavs.Select((w, i) => Task.Run(() => gravar((Canal)i, w, _fim.Token))))
            : Task.WhenAll(_capturas.Select(c => Task.Run(() => c.Executar(_fim.Token))));
        if (new DriveInfo(Path.GetPathRoot(Pasta)!).AvailableFreeSpace < 1L << 30) avisar("Menos de 1 GB livre no disco: a gravação pode ser interrompida.");
        _segmentacao = Task.Run(() => Segmentar(detectores, fila.Writer));
        _transcricao = Task.Run(() => Transcrever(modelo, fila.Reader));
    }

    public bool Pausada
    {
        get => _capturas.Any(c => c.Pausada);
        set { foreach (var c in _capturas) c.Pausada = value; }
    }

    public void Suspender() { foreach (var c in _capturas) c.Suspensa = true; }

    /// <summary>Volta da suspensão reabrindo os dispositivos; o intervalo vira silêncio.</summary>
    public void Retomar() { foreach (var c in _capturas) { c.Reabrir(); c.Suspensa = false; } }

    private async Task Segmentar(IDetectorVoz[] detectores, ChannelWriter<Trecho> fila)
    {
        try
        {
            var segs = _wavs.Select((w, i) => new Segmentador((Canal)i, w, detectores[i], t => fila.TryWrite(t))).ToArray();
            while (!_gravacao.IsCompleted)
            {
                foreach (var s in segs) s.Avancar();
                await Task.WhenAny(_gravacao, Task.Delay(200));
            }
            foreach (var s in segs) s.Avancar(final: true);
        }
        catch (Exception e) { AvisarParada(e); throw; }
        finally
        {
            fila.Complete();
            foreach (var d in detectores) d.Dispose();
        }
    }

    private async Task Transcrever(Reconhecedor modelo, ChannelReader<Trecho> fila)
    {
        using var _ = modelo;
        try
        {
            await foreach (var t in fila.ReadAllAsync())
            {
                string texto;
                try { texto = await modelo.Transcrever(_wavs[(int)t.Canal], t, default); }
                catch (Exception e) { _avisar($"Falha ao transcrever: {e.Message}"); texto = "(trecho não transcrito; o áudio foi guardado)"; }
                if (texto.Length == 0) continue;
                await GravarLinha(PastaSessao.Linha(_inicio, t, texto));
                UltimoAtraso = TimeSpan.FromSeconds((double)(_wavs[(int)t.Canal].Amostras - t.Fim) / ArquivoWav.Taxa);
            }
        }
        catch (Exception e) { AvisarParada(e); throw; }
    }

    private void AvisarParada(Exception e) =>
        _avisar($"A transcrição parou: {e.Message} O áudio continua sendo gravado; use a revisão depois.");

    // Outro programa pode estar com o .txt aberto; insiste antes de desistir.
    private async Task GravarLinha(string linha)
    {
        for (int i = 0; ; i++)
        {
            try { await File.AppendAllTextAsync(PastaSessao.Texto(Pasta), linha + Environment.NewLine); return; }
            catch (IOException e) when (i < 30)
            {
                if (i == 0) _avisar($"Não consegui gravar o texto: {e.Message}");
                await Task.Delay(1000);
            }
        }
    }

    /// <summary>Para a gravação e espera a transcrição do que falta.</summary>
    public async Task Parar()
    {
        _fim.Cancel();
        try { await Task.WhenAll(_gravacao, _segmentacao, _transcricao); }
        finally { foreach (var w in _wavs) w.Dispose(); }
    }
}

/// <summary>Refaz a transcrição de uma sessão gravada, com o modelo mais preciso.</summary>
public static class Revisao
{
    public static async Task<string> Executar(string pasta, Config config, IProgress<double>? progresso, CancellationToken ct)
    {
        var wavs = new Dictionary<Canal, ArquivoWav>();
        var parcial = PastaSessao.Revisada(pasta) + ".parcial";
        try
        {
            var trechos = new List<Trecho>();
            foreach (var c in Enum.GetValues<Canal>())
            {
                if (!File.Exists(PastaSessao.Wav(pasta, c))) continue;
                wavs[c] = ArquivoWav.Abrir(PastaSessao.Wav(pasta, c));
                using var detector = new DetectorSilero();
                new Segmentador(c, wavs[c], detector, trechos.Add).Avancar(final: true, ct);
            }
            trechos.Sort((a, b) => a.Inicio.CompareTo(b.Inicio));
            double total = Math.Max(1, trechos.Sum(t => t.Fim - t.Inicio)), feito = 0;
            var inicio = PastaSessao.Inicio(pasta);
            using var modelo = new Reconhecedor(config.ModeloRevisao, config, margem: 100);
            await using (var saida = new StreamWriter(parcial, false, new UTF8Encoding(true)))
            {
                foreach (var t in trechos)
                {
                    ct.ThrowIfCancellationRequested();
                    var texto = await modelo.Transcrever(wavs[t.Canal], t, ct);
                    if (texto.Length > 0) await saida.WriteLineAsync(PastaSessao.Linha(inicio, t, texto));
                    progresso?.Report((feito += t.Fim - t.Inicio) / total);
                }
            }
            File.Move(parcial, PastaSessao.Revisada(pasta), overwrite: true);
            return PastaSessao.Revisada(pasta);
        }
        finally
        {
            foreach (var w in wavs.Values) w.Dispose();
            File.Delete(parcial);
        }
    }
}
