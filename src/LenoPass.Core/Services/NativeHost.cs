using System.Buffers.Binary;
using System.Diagnostics;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace LenoPass.Services;

/// <summary>
/// Modo "native messaging": o navegador abre o próprio executável do LenoPass (com a origem da extensão como
/// argumento) e conversa por stdin/stdout, em mensagens JSON com 4 bytes de tamanho na frente. Este processo
/// não abre janela nem tem cofre: só repassa cada mensagem para o app aberto pelo socket do BrowserBridge.
/// </summary>
public static class NativeHost
{
    public const string Name = "com.renan.lenopass";
    private const int MaxMessageBytes = 64 * 1024;

    /// <summary>O navegador passa a origem da extensão como argumento.</summary>
    public static bool IsLaunch(string[] args) =>
        args.Any(a => a.StartsWith("chrome-extension://", StringComparison.Ordinal));

    public static int Run()
    {
        using var stdin = Console.OpenStandardInput();
        using var stdout = Console.OpenStandardOutput();
        while (ReadMessage(stdin) is { } message)
        {
            var reply = Forward(message);
            if (reply is null && TypeOf(message) == "show" && LaunchApp())
                reply = Forward(message);
            WriteMessage(stdout, reply ?? """{"error":"not_running"}""");
        }
        return 0;
    }

    private static string? ReadMessage(Stream input)
    {
        Span<byte> header = stackalloc byte[4];
        if (!ReadExactly(input, header)) return null;
        var length = BinaryPrimitives.ReadInt32LittleEndian(header);
        if (length is <= 0 or > MaxMessageBytes) return null;
        var body = new byte[length];
        return ReadExactly(input, body) ? Encoding.UTF8.GetString(body) : null;
    }

    private static bool ReadExactly(Stream input, Span<byte> buffer)
    {
        var total = 0;
        while (total < buffer.Length)
        {
            var read = input.Read(buffer[total..]);
            if (read == 0) return false;
            total += read;
        }
        return true;
    }

    private static void WriteMessage(Stream output, string json)
    {
        var body = Encoding.UTF8.GetBytes(json);
        Span<byte> header = stackalloc byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(header, body.Length);
        output.Write(header);
        output.Write(body);
        output.Flush();
    }

    /// <returns>A resposta do app, ou null se ele não está aberto.</returns>
    private static string? Forward(string message)
    {
        try
        {
            using var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
            socket.Connect(new UnixDomainSocketEndPoint(BrowserBridge.SocketPath));
            // O pareamento espera o usuário confirmar no app
            socket.ReceiveTimeout = (int)TimeSpan.FromMinutes(3).TotalMilliseconds;
            // Uma linha por mensagem: o JSON compacto não tem quebras de linha
            socket.Send(Encoding.UTF8.GetBytes(message.Replace('\n', ' ') + "\n"));

            using var data = new MemoryStream();
            var buffer = new byte[8192];
            int read;
            while ((read = socket.Receive(buffer)) > 0)
            {
                var newline = Array.IndexOf(buffer, (byte)'\n', 0, read);
                data.Write(buffer, 0, newline >= 0 ? newline : read);
                if (newline >= 0 || data.Length > 1024 * 1024) break;
            }
            return data.Length == 0 ? """{"error":"not_running"}""" : Encoding.UTF8.GetString(data.ToArray());
        }
        catch (SocketException)
        {
            return null;
        }
    }

    private static string? TypeOf(string message)
    {
        try
        {
            using var doc = JsonDocument.Parse(message);
            return doc.RootElement.TryGetProperty("type", out var t) ? t.GetString() : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>Abre o app (pedido "Abrir LenoPass" da extensão) e espera ele começar a ouvir.</summary>
    private static bool LaunchApp()
    {
        if (Environment.ProcessPath is not { } exe) return false;
        try
        {
            // setsid: o app não morre quando o navegador encerra este processo
            var start = OperatingSystem.IsLinux() && File.Exists("/usr/bin/setsid")
                ? new ProcessStartInfo("/usr/bin/setsid") { ArgumentList = { "-f", exe } }
                : new ProcessStartInfo(exe);
            start.UseShellExecute = false;
            start.RedirectStandardInput = start.RedirectStandardOutput = false;
            using var _ = Process.Start(start);
        }
        catch
        {
            return false;
        }

        for (var i = 0; i < 50; i++) // até 10 s
        {
            Thread.Sleep(200);
            if (File.Exists(BrowserBridge.SocketPath)) return true;
        }
        return false;
    }
}
