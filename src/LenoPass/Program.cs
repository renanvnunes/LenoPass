using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media;

namespace LenoPass;

internal static class Program
{
    [DllImport("libc", EntryPoint = "unsetenv")]
    private static extern int UnsetEnv(string name);

    [STAThread]
    public static int Main(string[] args)
    {
        if (OperatingSystem.IsLinux())
        {
            // Mesmo motivo do LenoShot: sem SESSION_MANAGER, o X11 não trava no autostart (ICE).
            try { UnsetEnv("SESSION_MANAGER"); } catch { /* sem libc: segue */ }
            // Sem core dump e sem ptrace de outros processos do usuário: a memória tem as chaves do cofre.
            LenoPass.Services.ProcessHardening.Enable();
        }

        // Aberto pelo navegador (extensão): só repassa mensagens para o app, sem janela
        if (LenoPass.Services.NativeHost.IsLaunch(args))
            return LenoPass.Services.NativeHost.Run();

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
