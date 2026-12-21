namespace Transcritor;

/// <summary>Aviso com botões no canto da tela. Não rouba o foco da reunião.</summary>
internal sealed class Pergunta : Form
{
    private readonly System.Windows.Forms.Timer _prazo = new();

    protected override bool ShowWithoutActivation => true;
    protected override CreateParams CreateParams
    {
        get { var p = base.CreateParams; p.ExStyle |= 0x08000000 | 0x80; return p; } // sem ativar, fora do Alt+Tab
    }

    /// <param name="aoVencer">Executada se ninguém responder no prazo.</param>
    public Pergunta(string texto, string sim, string nao, int segundos, Action aoSim, Action? aoVencer = null)
    {
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScaleDimensions = new SizeF(96, 96);
        Text = "Transcritor";
        Font = new Font("Segoe UI", 10);
        FormBorderStyle = FormBorderStyle.FixedToolWindow;
        StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = false;
        TopMost = true;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Padding = new Padding(12);

        var painel = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, Dock = DockStyle.Fill };
        var botoes = new FlowLayoutPanel { AutoSize = true, Margin = new Padding(0, 10, 0, 0) };
        botoes.Controls.Add(Botao(sim, aoSim));
        botoes.Controls.Add(Botao(nao, null));
        painel.Controls.Add(new Label { Text = texto, AutoSize = true, MaximumSize = new Size(340, 0) });
        painel.Controls.Add(botoes);
        Controls.Add(painel);

        _prazo.Interval = segundos * 1000;
        _prazo.Tick += (_, _) => { Close(); aoVencer?.Invoke(); };
        Shown += (_, _) => _prazo.Start();
        FormClosed += (_, _) => _prazo.Dispose();
    }

    private Button Botao(string texto, Action? acao)
    {
        var b = new Button { Text = texto, AutoSize = true, Padding = new Padding(6, 2, 6, 2) };
        b.Click += (_, _) => { Close(); acao?.Invoke(); };
        return b;
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        var area = Screen.PrimaryScreen!.WorkingArea;
        Location = new Point(area.Right - Width - 16, area.Bottom - Height - 16);
    }
}
