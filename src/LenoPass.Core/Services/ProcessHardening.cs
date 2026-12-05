using System.Runtime.InteropServices;

namespace LenoPass.Services;

/// <summary>
/// No Linux, marca o processo como "não dumpable": sem core dump e sem outros processos do usuário lendo a
/// memória (que tem as chaves do cofre). Efeito colateral: o /proc do processo passa a ser do root e o portal
/// de arquivos (xdg-desktop-portal) recusa abrir o seletor. Por isso a proteção é suspensa só enquanto um
/// seletor de arquivo está aberto (<see cref="SuspendForPortal"/>).
/// </summary>
public static class ProcessHardening
{
    private const int PR_SET_DUMPABLE = 4;
    private static bool _enabled;

    [DllImport("libc", EntryPoint = "prctl")]
    private static extern int Prctl(int option, ulong arg2, ulong arg3, ulong arg4, ulong arg5);

    public static void Enable()
    {
        if (!OperatingSystem.IsLinux()) return;
        _enabled = SetDumpable(false);
    }

    /// <summary>Libera o portal até o Dispose (use em volta do seletor de arquivo).</summary>
    public static IDisposable SuspendForPortal()
    {
        if (!_enabled) return Restore.None;
        SetDumpable(true);
        return new Restore();
    }

    private static bool SetDumpable(bool dumpable)
    {
        try { return Prctl(PR_SET_DUMPABLE, dumpable ? 1UL : 0UL, 0, 0, 0) == 0; }
        catch { return false; } // sem libc: segue sem a proteção
    }

    private sealed class Restore : IDisposable
    {
        public static readonly IDisposable None = new NoOp();
        private bool _done;

        public void Dispose()
        {
            if (_done) return;
            _done = true;
            SetDumpable(false);
        }

        private sealed class NoOp : IDisposable { public void Dispose() { } }
    }
}
