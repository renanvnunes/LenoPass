using System.Net.Http;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using LenoPass.Api;
using LenoPass.Services;

namespace LenoPass.Views;

public partial class LoginView : UserControl
{
    private readonly AppSettings _settings;

    public event Action<VaultSession>? Unlocked;

    public LoginView(AppSettings settings)
    {
        _settings = settings;
        InitializeComponent();
        ServerBox.Text = settings.ServerUrl;
        EmailBox.Text = settings.Email;
        ShowAccountSummary(
            !string.IsNullOrEmpty(settings.Email) && !string.IsNullOrEmpty(settings.ServerUrl)
        );
        AttachedToVisualTree += (_, _) =>
            (AccountSummary.IsVisible ? PasswordBox : ServerBox).Focus();
    }

    /// <summary>Conta já usada neste aparelho: esconde servidor e e-mail atrás de um resumo.</summary>
    private void ShowAccountSummary(bool show)
    {
        AccountSummary.IsVisible = show;
        AccountFields.IsVisible = !show;
        if (!show)
            return;
        AccountEmail.Text = _settings.Email;
        AccountServer.Text = _settings.ServerUrl.Replace("https://", "").Replace("http://", "");
        AccountInitial.Text = _settings.Email[..1].ToUpperInvariant();
    }

    private void OnChangeAccount(object? sender, RoutedEventArgs e)
    {
        ShowAccountSummary(false);
        ServerBox.Focus();
    }

    private void OnRevealChanged(object? sender, RoutedEventArgs e)
    {
        var reveal = RevealButton.IsChecked == true;
        PasswordBox.PasswordChar = reveal ? '\0' : '•';
        RevealIcon.Data = AppResources.Icon(reveal ? "IconEyeOff" : "IconEye");
    }

    private async void OnLogin(object? sender, RoutedEventArgs e)
    {
        if (!ReadForm())
            return;
        await Run(
            "Desbloqueando…",
            async () =>
            {
                try
                {
                    var session = await VaultSession.LoginAsync(
                        _settings,
                        PasswordBox.Text!,
                        NullIfEmpty(TotpBox.Text)
                    );
                    PasswordBox.Text = "";
                    Unlocked?.Invoke(session);
                }
                catch (TotpRequiredException)
                {
                    TotpPanel.IsVisible = true;
                    Subtitle.Text = "Confirme com o código do seu app autenticador";
                    TotpBox.Focus();
                }
            }
        );
    }

    private async void OnRegister(object? sender, RoutedEventArgs e)
    {
        if (AccountSummary.IsVisible)
        {
            ShowAccountSummary(false); // criar conta pede servidor e e-mail
            ServerBox.Focus();
            return;
        }
        if (!ReadForm())
            return;
        if (PasswordBox.Text!.Length < 8)
        {
            ShowStatus("A senha mestra precisa ter pelo menos 8 caracteres.");
            return;
        }
        await Run(
            "Criando conta…",
            async () =>
            {
                await VaultSession.CreateAccountAsync(
                    _settings.ServerUrl,
                    _settings.Email,
                    PasswordBox.Text!
                );
                Subtitle.Text = "Conta criada. Agora é só desbloquear.";
            }
        );
    }

    private bool ReadForm()
    {
        var server = ServerBox.Text?.Trim() ?? "";
        var email = EmailBox.Text?.Trim() ?? "";
        if (server == "" || email == "" || string.IsNullOrEmpty(PasswordBox.Text))
        {
            ShowStatus("Preencha servidor, e-mail e senha.");
            return false;
        }
        if (
            server != _settings.ServerUrl
            || !email.Equals(_settings.Email, StringComparison.OrdinalIgnoreCase)
        )
            _settings.DeviceToken = null; // o aparelho confiável vale só para aquela conta
        _settings.ServerUrl = server;
        _settings.Email = email;
        _settings.Save();
        return true;
    }

    /// <summary>Executa a ação com o formulário travado e mostra erros conhecidos em português.</summary>
    private async Task Run(string busyText, Func<Task> action)
    {
        var label = LoginLabel.Text;
        LoginButton.IsEnabled = RegisterButton.IsEnabled = false;
        LoginLabel.Text = busyText;
        StatusText.IsVisible = false;
        try
        {
            await action();
        }
        catch (ApiException ex)
        {
            ShowStatus(
                ex.Code switch
                {
                    ApiErrors.InvalidCredentials => "E-mail ou senha incorretos.",
                    ApiErrors.InvalidTotp => "Código inválido ou já usado.",
                    ApiErrors.RegistrationClosed => "O servidor não aceita novas contas.",
                    ApiErrors.EmailTaken => "Já existe uma conta com esse e-mail.",
                    _ when ex.Status == System.Net.HttpStatusCode.TooManyRequests =>
                        "Muitas tentativas. Aguarde um minuto.",
                    _ => $"Erro do servidor: {ex.Code}",
                }
            );
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            ShowStatus("Não foi possível conectar ao servidor.");
        }
        catch (Exception ex)
            when (ex is ArgumentException or UriFormatException or InvalidOperationException)
        {
            ShowStatus(ex.Message);
        }
        finally
        {
            LoginLabel.Text = label;
            LoginButton.IsEnabled = RegisterButton.IsEnabled = true;
        }
    }

    private void ShowStatus(string text)
    {
        StatusText.Text = text;
        StatusText.IsVisible = true;
    }

    private static string? NullIfEmpty(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}
