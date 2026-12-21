// Teste de viabilidade. Uso:
//   medir   <modelo> <threads> <ctx|0> <ref.tsv>   velocidade, RAM e taxa de erro de palavras
//   captura <pid> <segundos> <saida.wav>            grava só o áudio do processo e seus filhos
//   mic     <segundos>                              mede o nível do microfone (não salva nada)
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using Whisper.net;

Console.OutputEncoding = Encoding.UTF8;
CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;

switch (args.FirstOrDefault())
{
    case "medir": await Medir(args[1], int.Parse(args[2]), int.Parse(args[3]), args[4]); break;
    case "captura": await Capturar(uint.Parse(args[1]), int.Parse(args[2]), args[3]); break;
    case "mic": await Microfone(int.Parse(args[1])); break;
    default: Console.WriteLine("medir | captura | mic"); return 1;
}
return 0;

// margem > 0: limita o contexto do encoder à duração do trecho + margem (50 posições = 1 s).
// margem = 0: usa os 30 s completos, como o Whisper faz por padrão.
static async Task Medir(string modelo, int threads, int margem, string tsv)
{
    Process.GetCurrentProcess().PriorityClass = ProcessPriorityClass.BelowNormal;
    using var fabrica = WhisperFactory.FromPath(modelo);
    double audio = 0, tempo = 0, pior = 0;
    int erros = 0, palavras = 0;
    foreach (var linha in File.ReadAllLines(tsv))
    {
        var partes = linha.Split('\t');
        var amostras = LerWav(partes[0]);
        double dur = amostras.Length / 16000.0;
        var b = fabrica.CreateBuilder().WithLanguage("pt").WithThreads(threads).WithNoContext();
        if (margem > 0) b.WithAudioContextSize(Math.Min(1500, (int)Math.Ceiling(dur * 50) + margem));
        await using var proc = b.Build();
        var texto = new StringBuilder();
        var rel = Stopwatch.StartNew();
        await foreach (var s in proc.ProcessAsync(amostras)) texto.Append(s.Text);
        double t = rel.Elapsed.TotalSeconds;
        var (e, n) = Erros(partes[1], texto.ToString());
        audio += dur; tempo += t; erros += e; palavras += n; pior = Math.Max(pior, t);
        Console.WriteLine($"  {dur,5:F1}s em {t,5:F1}s  erros {e}/{n}  {texto.ToString().Trim()}");
    }
    var p = Process.GetCurrentProcess();
    Console.WriteLine($"RESUMO {Path.GetFileName(modelo)} threads={threads} margem={margem}: fator={tempo / audio:F2} pior={pior:F1}s WER={100.0 * erros / palavras:F1}% RAM pico={p.PeakWorkingSet64 / 1048576} MB");
}

static (int erros, int total) Erros(string referencia, string obtido)
{
    static string[] N(string s) => Regex.Replace(s.ToLowerInvariant(), @"[^\p{L}\p{N}]+", " ").Split(' ', StringSplitOptions.RemoveEmptyEntries);
    string[] r = N(referencia), h = N(obtido);
    var d = new int[r.Length + 1, h.Length + 1];
    for (int i = 0; i <= r.Length; i++) d[i, 0] = i;
    for (int j = 0; j <= h.Length; j++) d[0, j] = j;
    for (int i = 1; i <= r.Length; i++)
        for (int j = 1; j <= h.Length; j++)
            d[i, j] = Math.Min(Math.Min(d[i - 1, j], d[i, j - 1]) + 1, d[i - 1, j - 1] + (r[i - 1] == h[j - 1] ? 0 : 1));
    return (d[r.Length, h.Length], r.Length);
}

static float[] LerWav(string caminho)
{
    using var leitor = new WaveFileReader(caminho);
    if (leitor.WaveFormat.SampleRate != 16000 || leitor.WaveFormat.Channels != 1)
        throw new InvalidDataException($"Esperado 16 kHz mono: {caminho}");
    var lista = new List<float>();
    while (leitor.ReadNextSampleFrame() is { } q) lista.Add(q[0]);
    return lista.ToArray();
}

static async Task Capturar(uint pid, int segundos, string saida)
{
    var formato = new WaveFormat(16000, 16, 1);
    await using var gravador = await new WasapiRecorderBuilder()
        .WithProcessLoopback(pid, ProcessLoopbackMode.IncludeTargetProcessTree)
        .WithFormat(formato).BuildAsync();
    using var arquivo = new WaveFileWriter(saida, formato);
    await Gravar(gravador, segundos, b => arquivo.Write(b));
}

static async Task Microfone(int segundos)
{
    await using var gravador = await new WasapiRecorderBuilder().WithSharedMode()
        .WithFormat(new WaveFormat(16000, 16, 1)).BuildAsync();
    Console.WriteLine($"Microfone: {gravador.DeviceFriendlyName}");
    await Gravar(gravador, segundos, _ => { });
}

static async Task Gravar(WasapiRecorder gravador, int segundos, Destino destino)
{
    long bytes = 0; int pico = 0; Exception? falha = null;
    gravador.DataAvailable += (buffer, _, _, _) =>
    {
        bytes += buffer.Length;
        foreach (var s in MemoryMarshal.Cast<byte, short>(buffer)) pico = Math.Max(pico, Math.Abs((int)s));
        destino(buffer);
    };
    gravador.RecordingStopped += (_, e) => falha = e.Exception;
    gravador.StartRecording();
    await Task.Delay(TimeSpan.FromSeconds(segundos));
    gravador.StopRecording();
    await Task.Delay(300);
    Console.WriteLine($"{bytes / 32000.0:F1}s recebidos, pico {100.0 * pico / 32768:F1}%, erro: {falha?.Message ?? "nenhum"}");
}

delegate void Destino(ReadOnlySpan<byte> dados);
