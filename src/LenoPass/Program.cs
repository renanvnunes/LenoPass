using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media;

namespace LenoPass;

internal static class Program
{
    [DllImport("libc", EntryPoint = "unsetenv")]
    private static extern int UnsetEnv(string name);

    [DllImport("libc", EntryPoint = "prctl")]
    private static extern int Prctl(int option, ulong arg2, ulong arg3, ulong arg4, ulong arg5);

    private const int PR_SET_DUMPABLE = 4;

    [STAThread]
    public static int Main(string[] args)
    {
        if (OperatingSystem.IsLinux())
        {
            // Mesmo motivo do LenoShot: sem SESSION_MANAGER, o X11 não trava no autostart (ICE).
            try { UnsetEnv("SESSION_MANAGER"); } catch { /* sem libc: segue */ }
            // Sem core dump e sem ptrace de outros processos do usuário: a memória tem as chaves do cofre.
            try { Prctl(PR_SET_DUMPABLE, 0, 0, 0, 0); } catch { /* segue */ }
        }

        // Já aberto (talvez escondido na bandeja): só pede para mostrar a janela
        if (LenoPass.Services.SingleInstance.TrySendToRunningInstance("show"))
            return 0;

        return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .With(new FontManagerOptions { DefaultFamilyName = "fonts:Inter#Inter" })
            .LogToTrace();
}
