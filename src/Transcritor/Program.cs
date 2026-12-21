using System.Diagnostics;
using Microsoft.Win32;
using Transcritor.Core;

namespace Transcritor;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        using var unico = new Mutex(true, @"Local\Transcritor", out bool primeiro);
        if (!primeiro) { MessageBox.Show("O Transcritor já está aberto, na bandeja do sistema.", "Transcritor"); return; }
        Process.GetCurrentProcess().PriorityClass = ProcessPriorityClass.BelowNormal; // o Teams tem preferência
        Application.EnableVisualStyles();
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.Run(new Bandeja());
    }
}

internal sealed class Bandeja : ApplicationContext
{
    private readonly NotifyIcon _icone = new() { Visible = true };
    private readonly ToolStripMenuItem _iniciar, _pausar, _parar, _abrir, _revisar, _cancelar, _sair;
    private readonly SynchronizationContext _ui;
    private readonly Icon _cinza = Circulo(Color.Gray), _vermelho = Circulo(Color.Firebrick),
        _amarelo = Circulo(Color.Goldenrod), _azul = Circulo(Color.RoyalBlue);
    private Sessao? _sessao;
    private CancellationTokenSource? _revisao;
    private Task _tarefa = Task.CompletedTask;
    private string? _ultima;
    private bool _ocupado;

    private readonly System.Windows.Forms.Timer _vigia = new() { Interval = 5000 };
    private Pergunta? _pergunta;
    private bool _consultando, _jaPerguntou;
    private string? _reuniaoEm; // último aplicativo visto com o microfone aberto
    private int _semReuniao;
    private DateTime _suspensoEm;

    public Bandeja()
    {
        var menu = new ContextMenuStrip();
        _ui = SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext();
        _iniciar = Item("Iniciar transcrição", () => _tarefa = Iniciar());
        _pausar = Item("Pausar", Pausar);
        _parar = Item("Parar", () => _tarefa = Parar());
        _abrir = Item("Abrir transcrição", () => Abrir(PastaSessao.Texto(_ultima!)));
        _revisar = new ToolStripMenuItem("Revisar com mais precisão");
        _cancelar = Item("Cancelar revisão", () => _revisao?.Cancel());
        _sair = Item("Sair", () => _ = Sair());
        menu.Items.AddRange([_iniciar, _pausar, _parar, new ToolStripSeparator(), _abrir,
            Item("Abrir pasta das transcrições", () =>
            {
                var p = Config.Carregar().PastaTranscricoes;
                Directory.CreateDirectory(p);
                Abrir(p);
            }),
            _revisar, _cancelar, new ToolStripSeparator(),
            Item("Configurações", () => { try { Config.Carregar().Gravar(); } catch (System.Text.Json.JsonException) { } Process.Start("notepad.exe", Config.Arquivo); }),
            ComWindows(), _sair,
            new ToolStripMenuItem($"Versão de {File.GetLastWriteTime(typeof(Config).Assembly.Location):dd/MM HH:mm}") { Enabled = false }]);
        menu.Opening += (_, _) => ListarRevisoes();
        _icone.ContextMenuStrip = menu;
        _icone.DoubleClick += (_, _) => { if (_ultima is not null) Abrir(PastaSessao.Texto(_ultima)); };
        SystemEvents.PowerModeChanged += Energia;
        _vigia.Tick += async (_, _) => await Vigiar();
        _vigia.Start();
        Atualizar("parado");
    }

    /// <summary>Oferece a transcrição quando uma reunião começa e a parada quando ela termina.</summary>
    private async Task Vigiar()
    {
        if (_consultando || _ocupado) return;
        _consultando = true;
        try
        {
            bool gravando = _sessao is not null;
            var anterior = _reuniaoEm;
            var (perguntar, app, ainda) = await Task.Run(() =>
            {
                var c = Config.Carregar();
                if (!c.PerguntarAoDetectarReuniao) return (false, null, true);
                var nome = Fontes.EmReuniao(c);
                return (true, nome, nome is not null || (anterior is not null && Fontes.TocandoSom(anterior)));
            });
            if (!perguntar || _ocupado || gravando != (_sessao is not null)) return;
            _semReuniao = ainda ? 0 : _semReuniao + 1;
            _reuniaoEm = app ?? _reuniaoEm;

            if (gravando)
            {
                if (_reuniaoEm is not null && _semReuniao == 12) // 1 minuto sem microfone nem som
                    Perguntar(new("A reunião parece ter terminado. A gravação vai parar sozinha em 2 minutos.", "Parar agora", "Continuar gravando", 120, PararAgora, PararAgora));
                else if (ainda && _pergunta is not null) { _pergunta.Close(); }
            }
            else if (app is null)
            {
                if (_semReuniao >= 2) { _jaPerguntou = false; _reuniaoEm = null; _pergunta?.Close(); }
            }
            else if (!_jaPerguntou)
            {
                _jaPerguntou = true;
                var onde = app switch { "ms-teams" => "Teams", "msedge" => "Edge", "chrome" => "Chrome", _ => app };
                Perguntar(new($"O {onde} está usando o microfone. Deseja transcrever?", "Transcrever", "Agora não", 60, () => { if (_iniciar.Enabled) _tarefa = Iniciar(); }));
            }
        }
        catch (Exception) { } // configuração inválida ou dispositivo em troca: tenta no próximo ciclo
        finally { _consultando = false; }
    }

    private void PararAgora() { if (!_ocupado) _tarefa = Parar(); }

    private void Perguntar(Pergunta nova)
    {
        _pergunta?.Close();
        _pergunta = nova;
        nova.FormClosed += (_, _) => { if (_pergunta == nova) _pergunta = null; };
        nova.Show();
    }

    private void Energia(object sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Suspend) { _suspensoEm = DateTime.Now; _sessao?.Suspender(); }
        else if (e.Mode == PowerModes.Resume) _ui.Post(_ =>
        {
            if (_sessao is null || _ocupado) return;
            if (DateTime.Now - _suspensoEm < TimeSpan.FromMinutes(10)) { _sessao.Retomar(); return; }
            Balao("O PC ficou suspenso por mais de 10 minutos. A gravação foi encerrada.");
            PararAgora();
        }, null);
    }

    private static ToolStripMenuItem Item(string texto, Action acao) => new(texto, null, (_, _) =>
    {
        try { acao(); } catch (Exception e) { Erro(e); }
    });

    private static ToolStripMenuItem ComWindows()
    {
        var item = new ToolStripMenuItem("Iniciar com o Windows") { Checked = Sistema.IniciaComWindows };
        item.Click += (_, _) => item.Checked = Sistema.IniciaComWindows = !item.Checked;
        return item;
    }

    private async Task Iniciar()
    {
        _ocupado = true;
        _pergunta?.Close();
        _jaPerguntou = true;
        Atualizar("carregando o modelo...");
        try
        {
            _sessao = await Task.Run(() => new Sessao(Config.Carregar(), Avisar));
            _ultima = _sessao.Pasta;
        }
        catch (Exception e) { Erro(e); }
        _ocupado = false;
        Atualizar(_sessao is null ? "parado" : "gravando");
    }

    private void Pausar()
    {
        if (_sessao is null) return;
        _sessao.Pausada = !_sessao.Pausada;
        Atualizar(_sessao.Pausada ? "pausado" : "gravando");
    }

    private async Task Parar()
    {
        if (_sessao is not { } s) return;
        _ocupado = true;
        _pergunta?.Close();
        Atualizar("transcrevendo o que falta...");
        try { await s.Parar(); Balao($"Transcrição salva em {s.Pasta}"); }
        catch (Exception e) { Erro(e); }
        _sessao = null;
        _ocupado = false;
        Atualizar("parado");
    }

    private void ListarRevisoes()
    {
        _revisar.DropDownItems.Clear();
        try
        {
            foreach (var pasta in PastaSessao.Recentes(Config.Carregar().PastaTranscricoes, 10))
            {
                if (pasta == _sessao?.Pasta) continue;
                var nome = Path.GetFileName(pasta) + (File.Exists(PastaSessao.Revisada(pasta)) ? "  (já revisada)" : "");
                _revisar.DropDownItems.Add(Item(nome, () => _tarefa = Revisar(pasta)));
            }
        }
        catch (Exception e) { Erro(e); }
        if (_revisar.DropDownItems.Count == 0)
            _revisar.DropDownItems.Add(new ToolStripMenuItem("Nenhuma gravação") { Enabled = false });
    }

    private async Task Revisar(string pasta)
    {
        if (_ocupado || _sessao is not null) return;
        _ocupado = true;
        _revisao = new();
        Atualizar("revisando...");
        var progresso = new Progress<double>(p => { if (_revisao is not null) Atualizar($"revisando, {p:P0}"); });
        try
        {
            var config = Config.Carregar();
            var ct = _revisao.Token;
            var saida = await Task.Run(() => Revisao.Executar(pasta, config, progresso, ct));
            Balao("Revisão concluída.");
            Abrir(saida);
        }
        catch (OperationCanceledException) { Balao("Revisão cancelada."); }
        catch (Exception e) { Erro(e); }
        _revisao = null;
        _ocupado = false;
        Atualizar("parado");
    }

    private async Task Sair()
    {
        _sair.Enabled = false;
        _vigia.Stop();
        _pergunta?.Close();
        SystemEvents.PowerModeChanged -= Energia;
        _revisao?.Cancel();
        await _tarefa;
        await Parar();
        _icone.Visible = false;
        ExitThread();
    }

    private void Atualizar(string estado)
    {
        _iniciar.Enabled = _revisar.Enabled = _sessao is null && !_ocupado;
        _pausar.Enabled = _parar.Enabled = _sessao is not null && !_ocupado;
        _pausar.Text = _sessao?.Pausada == true ? "Continuar" : "Pausar";
        _abrir.Enabled = _ultima is not null;
        _cancelar.Visible = _revisao is not null;
        _icone.Icon = _ocupado ? _azul : _sessao is null ? _cinza : _sessao.Pausada ? _amarelo : _vermelho;
        Sistema.ManterAcordado(_sessao is not null || _revisao is not null);
        _icone.Text = $"Transcritor: {estado}";
    }

    private void Avisar(string texto) => _ui.Post(_ => Balao(texto), null);
    private void Balao(string texto) => _icone.ShowBalloonTip(4000, "Transcritor", texto, ToolTipIcon.None);
    private static void Erro(Exception e) => MessageBox.Show(e.Message, "Transcritor", MessageBoxButtons.OK, MessageBoxIcon.Error);
    private static void Abrir(string caminho) => Process.Start(new ProcessStartInfo(caminho) { UseShellExecute = true });

    private static Icon Circulo(Color cor)
    {
        using var bmp = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using var pincel = new SolidBrush(cor);
            g.FillEllipse(pincel, 3, 3, 26, 26);
        }
        return Icon.FromHandle(bmp.GetHicon());
    }
}
