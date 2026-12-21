using System.Diagnostics;
using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;
using NAudio.Wave;

/// <summary>Mostra por onde sai o som e o que cada forma de captura recebe. Só mede níveis; não salva áudio.</summary>
static class Diagnostico
{
    public static void Sessoes()
    {
        using var en = new MMDeviceEnumerator();
        foreach (var papel in new[] { Role.Console, Role.Multimedia, Role.Communications })
            Console.WriteLine($"padrão {papel}: {en.GetDefaultAudioEndpoint(DataFlow.Render, papel).FriendlyName}");
        foreach (var d in en.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
        {
            Console.WriteLine($"-- {d.FriendlyName} nível={d.AudioMeterInformation.MasterPeakValue:F3} volume={d.AudioEndpointVolume.MasterVolumeLevelScalar:P0} mudo={d.AudioEndpointVolume.Mute}");
            var ss = d.AudioSessionManager.Sessions;
            for (int i = 0; i < ss.Count; i++)
            {
                var s = ss[i]; string nome;
                try { nome = Process.GetProcessById((int)s.GetProcessID).ProcessName; } catch { nome = "?"; }
                Console.WriteLine($"   pid={s.GetProcessID} {nome} {s.State} nível={s.AudioMeterInformation.MasterPeakValue:F3} volume={s.SimpleAudioVolume.Volume:P0} mudo={s.SimpleAudioVolume.Mute}");
            }
        }
    }

    public static async Task Comparar(string nome)
    {
        var f = new WaveFormat(16000, 16, 1);
        using var en = new MMDeviceEnumerator();
        var saida = en.GetDefaultAudioEndpoint(DataFlow.Render, Role.Communications);
        var testes = Process.GetProcessesByName(nome).Select(p => Medir($"processo {p.Id}",
            new WasapiRecorderBuilder().WithProcessLoopback((uint)p.Id, ProcessLoopbackMode.IncludeTargetProcessTree).WithFormat(f), 5)).ToList();
        testes.Add(Medir("tudo menos eu", new WasapiRecorderBuilder().WithProcessLoopback((uint)Environment.ProcessId, ProcessLoopbackMode.ExcludeTargetProcessTree).WithFormat(f), 5));
        testes.Add(Medir("saída de som", new WasapiRecorderBuilder().WithDevice(saida).WithLoopbackCapture().WithSharedMode().WithFormat(f), 5));
        await Task.Delay(2500);
        Sessoes();
        await Task.WhenAll(testes);
    }

    public static async Task Medir(string nome, WasapiRecorderBuilder b, int segundos)
    {
        try
        {
            await using var g = await b.BuildAsync();
            int pico = 0; long n = 0;
            g.DataAvailable += (dados, _, _, _) =>
            {
                n += dados.Length / 2;
                foreach (var a in MemoryMarshal.Cast<byte, short>(dados)) pico = Math.Max(pico, Math.Abs((int)a));
            };
            g.StartRecording(); await Task.Delay(segundos * 1000); g.StopRecording();
            Console.WriteLine($"captura {nome}: {n} amostras, pico {pico}");
        }
        catch (Exception e) { Console.WriteLine($"captura {nome}: {e.Message}"); }
    }
}
