using System.Text;
using System.Text.RegularExpressions;
using Whisper.net;

namespace Transcritor.Core;

/// <summary>Mantém um único modelo Whisper na memória; descartar libera a RAM.</summary>
public sealed class Reconhecedor : IDisposable
{
    private readonly WhisperFactory _fabrica;
    private readonly int _threads, _margem;
    private readonly string? _dica;

    public Reconhecedor(string modelo, Config config, int margem)
    {
        var caminho = Config.CaminhoModelo(modelo);
        if (!File.Exists(caminho)) throw new FileNotFoundException($"Modelo não encontrado: {caminho}");
        _fabrica = WhisperFactory.FromPath(caminho);
        (_threads, _margem) = (config.Threads, margem);
        _dica = config.Termos.Length > 0 ? string.Join(", ", config.Termos) + "." : null;
    }

    public async Task<string> Transcrever(ArquivoWav wav, Trecho t, CancellationToken ct)
    {
        int n = (int)(t.Fim - t.Inicio);
        var amostras = new float[Math.Max(n, ArquivoWav.Taxa * 5 / 4)]; // o Whisper ignora áudio curto demais
        wav.Ler(t.Inicio, amostras.AsSpan(0, n));
        // Limitar o contexto à duração do trecho evita processar sempre 30 s (50 posições = 1 s).
        int contexto = Math.Min(1500, amostras.Length * 50 / ArquivoWav.Taxa + _margem);
        var b = _fabrica.CreateBuilder().WithLanguage("pt").WithThreads(_threads).WithNoContext().WithAudioContextSize(contexto);
        if (_dica is not null) b.WithPrompt(_dica);
        await using var proc = b.Build();
        var texto = new StringBuilder();
        await foreach (var s in proc.ProcessAsync(amostras, ct)) texto.Append(s.Text);
        return Limpeza.Limpar(texto.ToString());
    }

    public void Dispose() => _fabrica.Dispose();
}

/// <summary>Remove textos que o Whisper inventa em ruído ou silêncio.</summary>
public static partial class Limpeza
{
    [GeneratedRegex(@"\[[^\]]*\]|\*[^*]*\*|[♪♫]+")] private static partial Regex Marcacoes();
    [GeneratedRegex(@"^\([^)]*\)$")] private static partial Regex SoParenteses();
    [GeneratedRegex(@"^(legendas?\b.*(amara\.org|zanotto|comunidade).*|(muito )?obrigad[oa] por assistir\W*)$", RegexOptions.IgnoreCase)]
    private static partial Regex Inventadas();
    // A mesma sequência seis ou mais vezes seguidas é laço do modelo.
    [GeneratedRegex(@"\b(\w.{0,60}?)(?:[\s,.!?]+\1\b){5,}", RegexOptions.IgnoreCase)] private static partial Regex Lacos();
    [GeneratedRegex(@"\s+")] private static partial Regex Espacos();

    public static string Limpar(string texto)
    {
        texto = Espacos().Replace(Marcacoes().Replace(texto, " "), " ").Trim();
        if (SoParenteses().IsMatch(texto) || Inventadas().IsMatch(texto) || !texto.Any(char.IsLetterOrDigit)) return "";
        return Lacos().Replace(texto, "$1");
    }
}
