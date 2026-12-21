using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace Transcritor;

internal static partial class Sistema
{
    private const string Run = @"Software\Microsoft\Windows\CurrentVersion\Run", Nome = "Transcritor";

    [LibraryImport("kernel32.dll")] private static partial uint SetThreadExecutionState(uint estado);

    /// <summary>Impede o PC de dormir por inatividade; a tela ainda pode apagar. Chamar sempre da mesma thread.</summary>
    public static void ManterAcordado(bool sim) => SetThreadExecutionState(sim ? 0x80000001 : 0x80000000);

    /// <summary>Início com o Windows só para este usuário, sem administrador.</summary>
    public static bool IniciaComWindows
    {
        get
        {
            using var k = Registry.CurrentUser.OpenSubKey(Run);
            return k?.GetValue(Nome) as string == Comando;
        }
        set
        {
            using var k = Registry.CurrentUser.CreateSubKey(Run);
            if (value) k.SetValue(Nome, Comando); else k.DeleteValue(Nome, false);
        }
    }

    private static string Comando => $"\"{Environment.ProcessPath}\"";
}
