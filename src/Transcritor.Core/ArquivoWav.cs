using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace Transcritor.Core;

/// <summary>
/// WAV de 16 kHz, 16 bits, mono, que pode ser lido enquanto é gravado.
/// Serve de fila em disco: quem transcreve lê daqui, e o áudio nunca se acumula na RAM.
/// </summary>
public sealed class ArquivoWav : IDisposable
{
    public const int Taxa = 16000;
    private const int Cabecalho = 44;
    private readonly SafeFileHandle _arq;
    private readonly bool _gravavel;
    private long _amostras, _noCabecalho;

    private ArquivoWav(SafeFileHandle arq, bool gravavel, long amostras) =>
        (_arq, _gravavel, _amostras) = (arq, gravavel, amostras);

    public long Amostras => Volatile.Read(ref _amostras);

    public static ArquivoWav Criar(string caminho)
    {
        var wav = new ArquivoWav(File.OpenHandle(caminho, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.Read), true, 0);
        wav.GravarCabecalho();
        return wav;
    }

    /// <summary>Usa o tamanho real do arquivo, então abre também gravações interrompidas por queda.</summary>
    public static ArquivoWav Abrir(string caminho)
    {
        var arq = File.OpenHandle(caminho, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        return new ArquivoWav(arq, false, Math.Max(0, (RandomAccess.GetLength(arq) - Cabecalho) / 2));
    }

    public void Anexar(ReadOnlySpan<byte> pcm)
    {
        RandomAccess.Write(_arq, pcm, Cabecalho + _amostras * 2);
        Volatile.Write(ref _amostras, _amostras + pcm.Length / 2);
        if (_amostras - _noCabecalho >= 5 * Taxa) GravarCabecalho();
    }

    public void AnexarSilencio(long amostras)
    {
        // O NTFS devolve zeros na área estendida, sem precisar gravá-los.
        RandomAccess.SetLength(_arq, Cabecalho + (_amostras + amostras) * 2);
        Volatile.Write(ref _amostras, _amostras + amostras);
    }

    /// <summary>Lê amostras em [-1, 1]; o que passar do fim vira silêncio.</summary>
    public void Ler(long inicio, Span<float> destino)
    {
        var pcm = new short[destino.Length];
        var bytes = MemoryMarshal.AsBytes(pcm.AsSpan());
        int lidos = 0, n;
        while (lidos < bytes.Length && (n = RandomAccess.Read(_arq, bytes[lidos..], Cabecalho + inicio * 2 + lidos)) > 0) lidos += n;
        for (int i = 0; i < pcm.Length; i++) destino[i] = pcm[i] / 32768f;
    }

    private void GravarCabecalho()
    {
        var m = new MemoryStream(Cabecalho);
        using var w = new BinaryWriter(m, Encoding.ASCII);
        uint dados = (uint)(_amostras * 2);
        w.Write("RIFF"u8); w.Write(36 + dados); w.Write("WAVEfmt "u8); w.Write(16);
        w.Write((short)1); w.Write((short)1); w.Write(Taxa); w.Write(Taxa * 2); w.Write((short)2); w.Write((short)16);
        w.Write("data"u8); w.Write(dados);
        RandomAccess.Write(_arq, m.ToArray(), 0);
        _noCabecalho = _amostras;
    }

    public void Dispose()
    {
        if (_arq.IsClosed) return;
        if (_gravavel) GravarCabecalho();
        _arq.Dispose();
    }
}
