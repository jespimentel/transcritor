// Prova do núcleo sem interface:
//   sessao  <processo> <segundos> <pasta> [pausar-de pausar-ate | --processo]
//   revisar <pasta-da-sessao>
//   longa   <wav> <minutos> <velocidade> <pasta>  reunião simulada, sem som nem microfone
//   detectar <vezes>  confere se a detecção de reunião não acumula memória
//   vad     <wav> <vezes>  confere se o detector de voz é estável
//   audio   [processo]  lista por onde sai o som; com processo, compara as formas de captura
using System.Diagnostics;
using System.Text;
using Transcritor.Core;

Console.OutputEncoding = Encoding.UTF8;
var proc = Process.GetCurrentProcess();
proc.PriorityClass = ProcessPriorityClass.BelowNormal;
var rel = Stopwatch.StartNew();
if (args[0] == "audio") { if (args.Length > 1) await Diagnostico.Comparar(args[1]); else Diagnostico.Sessoes(); return; }
if (args[0] == "longa") { await Longa.Executar(args[1], int.Parse(args[2]), int.Parse(args[3]), args[4]); return; }
if (args[0] == "detectar") { Longa.Detectar(int.Parse(args[1])); return; }
if (args[0] == "vad") { ProvaVad.Executar(args[1], int.Parse(args[2])); return; }
if (args[0] == "sessao")
{
    var s = new Sessao(new Config { Aplicativos = args[1].Split(','), AplicativosPelaSaidaDeSom = args.Contains("--processo") ? [] : args[1].Contains(',') ? ["ms-teams"] : [args[1]], PastaTranscricoes = args[3] },
        a => Console.WriteLine($"{rel.Elapsed.TotalSeconds,5:F1}s aviso: {a}"));
    Console.WriteLine($"{rel.Elapsed.TotalSeconds,5:F1}s pronto: {s.Pasta}");
    TimeSpan visto = default;
    for (int i = 0; i < int.Parse(args[2]); i++)
    {
        if (args.Length > 5 && !args[4].StartsWith("--")) s.Pausada = i >= int.Parse(args[4]) && i < int.Parse(args[5]);
        await Task.Delay(1000);
        if (args.Contains("--suspender") && i == 14) { Console.WriteLine($"{rel.Elapsed.TotalSeconds,5:F1}s simula suspensão"); s.Suspender(); }
        if (args.Contains("--suspender") && i == 19) { Console.WriteLine($"{rel.Elapsed.TotalSeconds,5:F1}s simula retorno"); s.Retomar(); }
        if (s.UltimoAtraso != visto)
            Console.WriteLine($"{rel.Elapsed.TotalSeconds,5:F1}s linha gravada, atraso {(visto = s.UltimoAtraso).TotalSeconds:F1}s");
    }
    await s.Parar();
    foreach (var f in Directory.GetFiles(s.Pasta)) Console.WriteLine($"{Path.GetFileName(f)} {new FileInfo(f).Length} bytes");
    Console.WriteLine(File.ReadAllText(PastaSessao.Texto(s.Pasta)));
}
else Console.WriteLine(File.ReadAllText(await Revisao.Executar(args[1], new Config(), null, default)));
proc.Refresh();
Console.WriteLine($"total {rel.Elapsed.TotalSeconds:F1}s, CPU {proc.TotalProcessorTime.TotalSeconds:F1}s, RAM pico {proc.PeakWorkingSet64 >> 20} MB");
