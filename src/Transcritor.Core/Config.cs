using System.Text.Json;

namespace Transcritor.Core;

/// <summary>Preferências, em %LOCALAPPDATA%\Transcritor\config.json.</summary>
public sealed class Config
{
    /// <summary>Processos a capturar, sem ".exe"; vale o que estiver usando o microfone ou, se nenhum, o primeiro aberto. "*" captura todo o som do PC.</summary>
    public string[] Aplicativos { get; set; } = ["ms-teams", "msedge", "chrome"];
    /// <summary>
    /// Aplicativos cuja captura por processo só devolve silêncio, como o Teams instalado
    /// (github.com/microsoft/Windows-classic-samples/issues/414). Grava-se a saída de som que eles usam,
    /// o que inclui os outros programas tocando nela.
    /// </summary>
    public string[] AplicativosPelaSaidaDeSom { get; set; } = ["ms-teams"];
    /// <summary>Pergunta se deve transcrever quando um dos aplicativos abre o microfone.</summary>
    public bool PerguntarAoDetectarReuniao { get; set; } = true;
    /// <summary>Nomes e termos que o modelo costuma errar.</summary>
    public string[] Termos { get; set; } = [];
    public string PastaTranscricoes { get; set; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Transcricoes");
    public int Threads { get; set; } = Math.Clamp(Environment.ProcessorCount / 2, 2, 6);
    public string ModeloAoVivo { get; set; } = "ggml-small-q8_0.bin";
    public string ModeloRevisao { get; set; } = "ggml-large-v3-turbo-q5_0.bin";

    public static string PastaDados { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Transcritor");
    public static string Arquivo => Path.Combine(PastaDados, "config.json");
    /// <summary>Procura ao lado do programa (pacote portátil) e depois na pasta de dados.</summary>
    public static string CaminhoModelo(string nome)
    {
        var junto = Path.Combine(AppContext.BaseDirectory, "models", nome);
        return File.Exists(junto) ? junto : Path.Combine(PastaDados, "models", nome);
    }

    private static readonly JsonSerializerOptions Opcoes = new()
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static Config Carregar()
    {
        if (File.Exists(Arquivo))
            return JsonSerializer.Deserialize<Config>(File.ReadAllText(Arquivo), Opcoes) ?? new Config();
        var nova = new Config();
        nova.Gravar();
        return nova;
    }

    public void Gravar()
    {
        Directory.CreateDirectory(PastaDados);
        File.WriteAllText(Arquivo, JsonSerializer.Serialize(this, Opcoes));
    }
}
