using System.Runtime.InteropServices;
using Transcritor.Core;

public sealed class Testes : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("transcritor").FullName;
    public void Dispose() => Directory.Delete(_dir, true);

    private sealed class PorNivel : IDetectorVoz
    {
        public int Chamadas;
        public double Voz(float[] b) { Chamadas++; return b.Count(a => Math.Abs(a) > 0.1f) / 16000.0; }
        public void Dispose() { }
    }

    private static byte[] Tom(double s) =>
        MemoryMarshal.AsBytes(Enumerable.Repeat((short)8000, (int)(s * 16000)).ToArray().AsSpan()).ToArray();

    private (List<Trecho>, PorNivel) Segmentar(params (double fala, double pausa)[] partes)
    {
        using var wav = ArquivoWav.Criar(Path.Combine(_dir, Guid.NewGuid() + ".wav"));
        var lista = new List<Trecho>();
        var det = new PorNivel();
        var seg = new Segmentador(Canal.Eu, wav, det, lista.Add);
        foreach (var (f, p) in partes)
        {
            wav.Anexar(Tom(f)); seg.Avancar();
            wav.AnexarSilencio((long)(p * 16000)); seg.Avancar();
        }
        seg.Avancar(final: true);
        return (lista, det);
    }

    private static double S(long n) => n / 16000.0;

    [Fact]
    public void Separa_falas_nas_pausas()
    {
        var (t, _) = Segmentar((2, 2), (3, 2));
        Assert.Equal(2, t.Count);
        Assert.InRange(S(t[0].Fim), 2, 2.6);
        Assert.InRange(S(t[1].Inicio), 3.4, 4);
        Assert.InRange(S(t[1].Fim), 7, 7.6);
    }

    [Fact]
    public void Fala_continua_e_cortada_sem_perder_audio()
    {
        var (t, _) = Segmentar((50, 0));
        Assert.True(t.Count >= 3);
        Assert.Equal(0, t[0].Inicio);
        for (int i = 1; i < t.Count; i++) Assert.Equal(t[i - 1].Fim, t[i].Inicio);
        Assert.Equal(50 * 16000, t[^1].Fim);
        Assert.All(t, x => Assert.InRange(S(x.Fim - x.Inicio), 0, 20.5));
    }

    [Fact]
    public void Estalo_curto_e_ignorado() => Assert.Empty(Segmentar((0.1, 2)).Item1);

    [Fact]
    public void Silencio_nao_aciona_o_detector()
    {
        var (t, d) = Segmentar((0, 60));
        Assert.Empty(t);
        Assert.Equal(0, d.Chamadas);
    }

    [Fact]
    public void Fala_no_fim_da_gravacao_nao_se_perde()
    {
        var (t, _) = Segmentar((0, 1), (1.1, 0));
        Assert.Equal(16000 + 17600, Assert.Single(t).Fim);
    }

    [Fact]
    public void Wav_sem_fechar_pode_ser_lido()
    {
        var c = Path.Combine(_dir, "a.wav");
        using var g = ArquivoWav.Criar(c);
        g.AnexarSilencio(1000);
        g.Anexar(Tom(1));
        using var l = ArquivoWav.Abrir(c);
        Assert.Equal(17000, l.Amostras);
        var x = new float[2];
        l.Ler(999, x);
        Assert.Equal(0, x[0]);
        Assert.InRange(x[1], 0.24f, 0.25f);
    }

    [Theory]
    [InlineData(" Bom dia. [Som de futebol]", "Bom dia.")]
    [InlineData("(música)", "")]
    [InlineData("Legendas pela comunidade Amara.org", "")]
    [InlineData(" ... ", "")]
    [InlineData("Não, não, não, eu discordo.", "Não, não, não, eu discordo.")]
    [InlineData("o prazo (dez dias) acabou", "o prazo (dez dias) acabou")]
    [InlineData("é isso é isso é isso é isso é isso é isso é isso", "é isso")]
    public void Limpa_invencoes_do_modelo(string entrada, string esperado) => Assert.Equal(esperado, Limpeza.Limpar(entrada));

    [Fact]
    public void Horario_da_linha_vem_do_nome_da_pasta()
    {
        var p = PastaSessao.Nova(_dir, new DateTime(2026, 12, 21, 14, 30, 5));
        Assert.Equal("[14:30:07] [Outros] oi", PastaSessao.Linha(PastaSessao.Inicio(p), new(Canal.Outros, 32000, 48000), "oi"));
    }
}
