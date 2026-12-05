using System.Security.Cryptography;
using System.Text;
using System.Threading.RateLimiting;
using LenoPass.Api;
using LenoPass.Crypto;
using LenoPass.Server;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.HttpOverrides;

// Configuração por variáveis de ambiente (ou appsettings.json):
//   LENOPASS_DataDir=/var/lib/lenopass   pasta do banco (padrão: ./data)
//   LENOPASS_AllowRegister=true          libera criar contas; desligue depois de criar a sua
//   LENOPASS_TrustProxy=true             confia no X-Forwarded-For de qualquer proxy (container)
//   LENOPASS_AuthRateLimit=10            tentativas de login/cadastro por minuto e por IP
//   ASPNETCORE_URLS=http://127.0.0.1:5080 escuta só local; o HTTPS fica no proxy (Caddy/nginx)
var builder = WebApplication.CreateSlimBuilder(args);
builder.Configuration.AddEnvironmentVariables("LENOPASS_");
builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.TypeInfoResolverChain.Insert(0, ApiJsonContext.Default));

// IP real do cliente vindo do proxy local (Caddy/nginx); sem isso o rate limit veria só 127.0.0.1
// Em container (Easypanel/Docker) o proxy vem de outro IP da rede interna: LENOPASS_TrustProxy=true
// aceita o cabeçalho de qualquer origem. Só use quando a porta do app não está exposta na internet.
var trustProxy = builder.Configuration.GetValue<bool>("TrustProxy");
builder.Services.Configure<ForwardedHeadersOptions>(o =>
{
    o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    if (trustProxy)
    {
        o.KnownIPNetworks.Clear();
        o.KnownProxies.Clear();
    }
});

// Limita tentativas de login/cadastro por IP (contra força bruta)
var authRateLimit = builder.Configuration.GetValue("AuthRateLimit", 10);
builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    o.AddPolicy("auth", ctx => RateLimitPartition.GetFixedWindowLimiter(
        ctx.Connection.RemoteIpAddress?.ToString() ?? "?",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = authRateLimit, Window = TimeSpan.FromMinutes(1) }));
});

var db = new Database(Path.Combine(builder.Configuration["DataDir"] ?? "data", "lenopass.db"));
var allowRegister = builder.Configuration.GetValue<bool>("AllowRegister");
var fakeSaltKey = db.GetOrCreateSecret("fake_salt_key", 32);
var sessionLifetime = TimeSpan.FromHours(12);
const int RecoveryCodeCount = 8;

var app = builder.Build();
app.UseForwardedHeaders();
app.UseRateLimiter();

var api = app.MapGroup("/api");
var auth = api.MapGroup("").RequireRateLimiting("auth");

api.MapGet("/health", () => "ok");

// Parâmetros do Argon2id da conta, pedidos antes do login. Para e-mails inexistentes devolve
// parâmetros falsos, mas sempre os mesmos, para não revelar quais contas existem.
auth.MapPost("/prelogin", (PreloginRequest req) =>
{
    var email = NormalizeEmail(req.Email);
    if (db.GetUser(email) is { } user) return user.Kdf;
    var salt = HMACSHA256.HashData(fakeSaltKey, Encoding.UTF8.GetBytes(email))[..16];
    return KdfParams.CreateDefault() with { Salt = Convert.ToBase64String(salt) };
});

auth.MapPost("/register", Results<Ok, BadRequest<ErrorResponse>, Conflict<ErrorResponse>, JsonHttpResult<ErrorResponse>> (RegisterRequest req) =>
{
    if (!allowRegister)
        return Error(ApiErrors.RegistrationClosed, 403);
    var email = NormalizeEmail(req.Email);
    if (!email.Contains('@') || !req.Kdf.IsStrongEnough || FromBase64(req.AuthKey) is not { Length: 32 } authKey)
        return TypedResults.BadRequest(new ErrorResponse(ApiErrors.InvalidRequest));

    return db.CreateUser(email, req.Kdf, SHA256.HashData(authKey))
        ? TypedResults.Ok()
        : TypedResults.Conflict(new ErrorResponse(ApiErrors.EmailTaken));
});

auth.MapPost("/login", Results<Ok<LoginResponse>, JsonHttpResult<ErrorResponse>> (LoginRequest req) =>
{
    var user = db.GetUser(NormalizeEmail(req.Email));
    if (user is null || !CheckAuthKey(user, req.AuthKey))
        return Error(ApiErrors.InvalidCredentials, 401);

    // Aparelho já conhecido: não pede o 2FA de novo
    long? deviceId = FromBase64(req.DeviceToken) is { } device ? db.UseDevice(SHA256.HashData(device), user.Id) : null;

    if (user.TotpSecret is not null && deviceId is null)
    {
        var code = req.TotpCode?.Trim() ?? "";
        if (code == "")
            return Error(ApiErrors.TotpRequired, 401);

        var ok = code.Replace(" ", "").Length == 6
            ? Totp.Verify(user.TotpSecret, code, user.TotpLastStep, DateTimeOffset.UtcNow, out var step) && db.ConsumeTotpStep(user.Id, step)
            : db.ConsumeRecoveryCode(user.Id, HashRecoveryCode(code));
        if (!ok)
            return Error(ApiErrors.InvalidTotp, 401);
    }

    string? newDeviceToken = null;
    if (deviceId is null)
    {
        var token = RandomNumberGenerator.GetBytes(32);
        var name = string.IsNullOrWhiteSpace(req.DeviceName) ? "Aparelho" : req.DeviceName.Trim();
        deviceId = db.AddDevice(SHA256.HashData(token), user.Id, name[..Math.Min(name.Length, 64)]);
        newDeviceToken = Convert.ToBase64String(token);
    }

    var sessionToken = RandomNumberGenerator.GetBytes(32);
    db.AddSession(SHA256.HashData(sessionToken), user.Id, deviceId.Value, DateTimeOffset.UtcNow + sessionLifetime);
    return TypedResults.Ok(new LoginResponse(Convert.ToBase64String(sessionToken), newDeviceToken, user.TotpSecret is not null));
});

// ───────────── Rotas que exigem login (Authorization: Bearer <token>) ─────────────

var secured = api.MapGroup("").AddEndpointFilter(async (ctx, next) =>
{
    var header = ctx.HttpContext.Request.Headers.Authorization.ToString();
    var token = header.StartsWith("Bearer ", StringComparison.Ordinal) ? FromBase64(header[7..]) : null;
    var hash = token is null ? null : SHA256.HashData(token);
    if (hash is null || db.GetSession(hash) is not { } session)
        return TypedResults.Unauthorized();
    ctx.HttpContext.Items["session"] = new SessionInfo(session.UserId, session.DeviceId, hash);
    return await next(ctx);
});

secured.MapGet("/account", (HttpContext http) =>
{
    var user = db.GetUser(Session(http).UserId)!;
    return new AccountResponse(user.Email, user.TotpSecret is not null, db.CountRecoveryCodes(user.Id));
});

secured.MapPost("/logout", (HttpContext http) =>
{
    db.DeleteSession(Session(http).TokenHash);
    return TypedResults.Ok();
});

// Troca a senha mestra; o cliente manda o cofre já recifrado com a chave nova
secured.MapPost("/account/password", Results<Ok<VaultUpdateResponse>, BadRequest<ErrorResponse>, Conflict<ErrorResponse>, JsonHttpResult<ErrorResponse>> (ChangePasswordRequest req, HttpContext http) =>
{
    var session = Session(http);
    var user = db.GetUser(session.UserId)!;
    if (!CheckAuthKey(user, req.CurrentAuthKey))
        return Error(ApiErrors.InvalidCredentials, 401);
    if (!req.NewKdf.IsStrongEnough || FromBase64(req.NewAuthKey) is not { Length: 32 } newAuthKey ||
        FromBase64(req.Data) is not { Length: > 0 } data)
        return TypedResults.BadRequest(new ErrorResponse(ApiErrors.InvalidRequest));

    return db.ChangePassword(user.Id, session.TokenHash, req.NewKdf, SHA256.HashData(newAuthKey), req.BaseRevision, data) is { } revision
        ? TypedResults.Ok(new VaultUpdateResponse(revision))
        : TypedResults.Conflict(new ErrorResponse(ApiErrors.Conflict));
});

// Gera o segredo do 2FA; só passa a valer depois de confirmado em /2fa/enable.
// Também serve para trocar de celular: o segredo antigo vale até a confirmação.
secured.MapPost("/2fa/setup", (HttpContext http) =>
{
    var user = db.GetUser(Session(http).UserId)!;
    var secret = Totp.GenerateSecret();
    db.SetTotpPending(user.Id, secret);
    return new TotpSetupResponse(Totp.ToBase32(secret), Totp.BuildUri("LenoPass", user.Email, secret));
});

secured.MapPost("/2fa/enable", Results<Ok<TotpEnableResponse>, JsonHttpResult<ErrorResponse>> (TotpCodeRequest req, HttpContext http) =>
{
    var user = db.GetUser(Session(http).UserId)!;
    if (user.TotpPending is null ||
        !Totp.Verify(user.TotpPending, req.Code, 0, DateTimeOffset.UtcNow, out var step))
        return Error(ApiErrors.InvalidTotp, 400);

    var codes = Enumerable.Range(0, RecoveryCodeCount).Select(_ => NewRecoveryCode()).ToArray();
    db.EnableTotp(user.Id, step, codes.Select(HashRecoveryCode));
    return TypedResults.Ok(new TotpEnableResponse(codes));
});

secured.MapGet("/devices", (HttpContext http) =>
{
    var session = Session(http);
    return db.GetDevices(session.UserId)
        .Select(d => new DeviceInfo(d.Id, d.Name, d.Created, d.LastUsed, d.Id == session.DeviceId))
        .ToList();
});

secured.MapDelete("/devices/{id:long}", Results<Ok, NotFound<ErrorResponse>> (long id, HttpContext http) =>
    db.DeleteDevice(Session(http).UserId, id)
        ? TypedResults.Ok()
        : TypedResults.NotFound(new ErrorResponse(ApiErrors.NotFound)));

secured.MapGet("/vault", (HttpContext http) =>
{
    var (revision, data) = db.GetVault(Session(http).UserId);
    return new VaultResponse(revision, data is null ? null : Convert.ToBase64String(data));
});

secured.MapPut("/vault", Results<Ok<VaultUpdateResponse>, BadRequest<ErrorResponse>, Conflict<ErrorResponse>> (VaultUpdateRequest req, HttpContext http) =>
{
    if (FromBase64(req.Data) is not { Length: > 0 and <= 20 * 1024 * 1024 } data)
        return TypedResults.BadRequest(new ErrorResponse(ApiErrors.InvalidRequest));
    return db.UpdateVault(Session(http).UserId, req.BaseRevision, data) is { } revision
        ? TypedResults.Ok(new VaultUpdateResponse(revision))
        : TypedResults.Conflict(new ErrorResponse(ApiErrors.Conflict));
});

app.Run();

static string NormalizeEmail(string email) => email.Trim().ToLowerInvariant();

static SessionInfo Session(HttpContext http) => (SessionInfo)http.Items["session"]!;

static bool CheckAuthKey(User user, string? authKey) =>
    FromBase64(authKey) is { } key && CryptographicOperations.FixedTimeEquals(SHA256.HashData(key), user.AuthHash);

static byte[]? FromBase64(string? value)
{
    if (string.IsNullOrEmpty(value)) return null;
    try { return Convert.FromBase64String(value); }
    catch (FormatException) { return null; }
}

// Formato XXXXX-XXXXX, sem letras ambíguas (0/O, 1/I/L)
static string NewRecoveryCode()
{
    var raw = RandomNumberGenerator.GetString("ABCDEFGHJKMNPQRSTUVWXYZ23456789", 10);
    return $"{raw[..5]}-{raw[5..]}";
}

static byte[] HashRecoveryCode(string code) =>
    SHA256.HashData(Encoding.ASCII.GetBytes(code.Replace("-", "").Replace(" ", "").ToUpperInvariant()));

static JsonHttpResult<ErrorResponse> Error(string code, int status) =>
    TypedResults.Json(new ErrorResponse(code), ApiJsonContext.Default.ErrorResponse, statusCode: status);

internal sealed record SessionInfo(long UserId, long? DeviceId, byte[] TokenHash);
