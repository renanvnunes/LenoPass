using System.Security.Cryptography;
using LenoPass.Crypto;
using Microsoft.Data.Sqlite;

namespace LenoPass.Server;

public sealed record User(
    long Id, string Email, KdfParams Kdf, byte[] AuthHash,
    byte[]? TotpSecret, byte[]? TotpPending, long TotpLastStep);

public sealed record Device(long Id, string Name, long Created, long LastUsed);

/// <summary>Banco SQLite do servidor. Tokens e códigos de recuperação são guardados só como hash SHA-256.</summary>
public sealed class Database
{
    private readonly string _connectionString;

    public Database(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        _connectionString = new SqliteConnectionStringBuilder { DataSource = path, Pooling = true }.ToString();

        using var db = Open();
        Execute(db, """
            PRAGMA journal_mode = WAL;
            CREATE TABLE IF NOT EXISTS meta (key TEXT PRIMARY KEY, value BLOB NOT NULL);
            CREATE TABLE IF NOT EXISTS users (
                id INTEGER PRIMARY KEY,
                email TEXT NOT NULL UNIQUE,
                kdf_salt TEXT NOT NULL,
                kdf_memory INTEGER NOT NULL,
                kdf_iterations INTEGER NOT NULL,
                kdf_parallelism INTEGER NOT NULL,
                auth_hash BLOB NOT NULL,
                totp_secret BLOB,
                totp_pending BLOB,
                totp_last_step INTEGER NOT NULL DEFAULT 0);
            CREATE TABLE IF NOT EXISTS sessions (
                token_hash BLOB PRIMARY KEY,
                user_id INTEGER NOT NULL REFERENCES users(id),
                expires INTEGER NOT NULL);
            CREATE TABLE IF NOT EXISTS devices (
                token_hash BLOB PRIMARY KEY,
                user_id INTEGER NOT NULL REFERENCES users(id),
                created INTEGER NOT NULL);
            CREATE TABLE IF NOT EXISTS vaults (
                user_id INTEGER PRIMARY KEY REFERENCES users(id),
                revision INTEGER NOT NULL,
                data BLOB NOT NULL);
            CREATE TABLE IF NOT EXISTS recovery_codes (
                user_id INTEGER NOT NULL REFERENCES users(id),
                code_hash BLOB NOT NULL,
                PRIMARY KEY (user_id, code_hash));
            """);

        // Colunas adicionadas depois da primeira versão (bancos antigos ganham sem perder dados)
        AddColumn(db, "devices", "name", "TEXT NOT NULL DEFAULT ''");
        AddColumn(db, "devices", "last_used", "INTEGER NOT NULL DEFAULT 0");
        AddColumn(db, "sessions", "device_id", "INTEGER");
    }

    private static void AddColumn(SqliteConnection db, string table, string column, string definition)
    {
        using var cmd = Command(db, $"SELECT 1 FROM pragma_table_info('{table}') WHERE name = $c", ("$c", column));
        if (cmd.ExecuteScalar() is null)
            Execute(db, $"ALTER TABLE {table} ADD COLUMN {column} {definition}");
    }

    private SqliteConnection Open()
    {
        var db = new SqliteConnection(_connectionString);
        db.Open();
        return db;
    }

    private int Run(string sql, params (string Name, object? Value)[] args)
    {
        using var db = Open();
        return Execute(db, sql, args);
    }

    private static int Execute(SqliteConnection db, string sql, params (string Name, object? Value)[] args)
    {
        using var cmd = Command(db, sql, args);
        return cmd.ExecuteNonQuery();
    }

    private static SqliteCommand Command(SqliteConnection db, string sql, params (string Name, object? Value)[] args)
    {
        var cmd = db.CreateCommand();
        cmd.CommandText = sql;
        foreach (var (name, value) in args)
            cmd.Parameters.AddWithValue(name, value ?? DBNull.Value);
        return cmd;
    }

    private static long Now => DateTimeOffset.UtcNow.ToUnixTimeSeconds();

    /// <summary>Segredo aleatório do servidor, criado no primeiro uso.</summary>
    public byte[] GetOrCreateSecret(string key, int size)
    {
        using var db = Open();
        Execute(db, "INSERT OR IGNORE INTO meta (key, value) VALUES ($k, $v)",
            ("$k", key), ("$v", RandomNumberGenerator.GetBytes(size)));
        using var cmd = Command(db, "SELECT value FROM meta WHERE key = $k", ("$k", key));
        return (byte[])cmd.ExecuteScalar()!;
    }

    // ───────────── Usuários ─────────────

    public User? GetUser(string email)
    {
        using var db = Open();
        using var cmd = Command(db, """
            SELECT id, email, kdf_salt, kdf_memory, kdf_iterations, kdf_parallelism,
                   auth_hash, totp_secret, totp_pending, totp_last_step
            FROM users WHERE email = $e
            """, ("$e", email));
        using var r = cmd.ExecuteReader();
        if (!r.Read()) return null;
        return new User(
            r.GetInt64(0), r.GetString(1),
            new KdfParams(r.GetString(2), r.GetInt32(3), r.GetInt32(4), r.GetInt32(5)),
            (byte[])r[6],
            r.IsDBNull(7) ? null : (byte[])r[7],
            r.IsDBNull(8) ? null : (byte[])r[8],
            r.GetInt64(9));
    }

    public User? GetUser(long id)
    {
        using var db = Open();
        using var cmd = Command(db, "SELECT email FROM users WHERE id = $id", ("$id", id));
        return cmd.ExecuteScalar() is string email ? GetUser(email) : null;
    }

    /// <returns>false se o e-mail já existe.</returns>
    public bool CreateUser(string email, KdfParams kdf, byte[] authHash) =>
        Run("""
            INSERT OR IGNORE INTO users (email, kdf_salt, kdf_memory, kdf_iterations, kdf_parallelism, auth_hash)
            VALUES ($e, $s, $m, $i, $p, $h)
            """,
            ("$e", email), ("$s", kdf.Salt), ("$m", kdf.MemoryKiB), ("$i", kdf.Iterations),
            ("$p", kdf.Parallelism), ("$h", authHash)) == 1;

    /// <summary>
    /// Troca a senha mestra: novos parâmetros, novo hash de login e o cofre recifrado, tudo junto.
    /// Encerra as outras sessões, que ainda usam a chave antiga.
    /// </summary>
    /// <returns>A nova revisão do cofre, ou null se <paramref name="baseRevision"/> não é a atual.</returns>
    public long? ChangePassword(long userId, byte[] currentSessionHash, KdfParams kdf, byte[] authHash, long baseRevision, byte[] vault)
    {
        using var db = Open();
        using var tx = db.BeginTransaction();
        var changed = baseRevision == 0
            ? Execute(db, "INSERT OR IGNORE INTO vaults (user_id, revision, data) VALUES ($u, 1, $d)", ("$u", userId), ("$d", vault))
            : Execute(db, "UPDATE vaults SET revision = revision + 1, data = $d WHERE user_id = $u AND revision = $r",
                ("$u", userId), ("$d", vault), ("$r", baseRevision));
        if (changed != 1) return null;

        Execute(db, """
            UPDATE users SET kdf_salt = $s, kdf_memory = $m, kdf_iterations = $i, kdf_parallelism = $p, auth_hash = $h
            WHERE id = $u
            """, ("$s", kdf.Salt), ("$m", kdf.MemoryKiB), ("$i", kdf.Iterations), ("$p", kdf.Parallelism),
            ("$h", authHash), ("$u", userId));
        Execute(db, "DELETE FROM sessions WHERE user_id = $u AND token_hash <> $t", ("$u", userId), ("$t", currentSessionHash));
        tx.Commit();
        return baseRevision + 1;
    }

    // ───────────── 2FA ─────────────

    public void SetTotpPending(long userId, byte[] secret) =>
        Run("UPDATE users SET totp_pending = $s WHERE id = $id", ("$s", secret), ("$id", userId));

    /// <summary>Ativa o segredo pendente e troca os códigos de recuperação (os antigos deixam de valer).</summary>
    public void EnableTotp(long userId, long usedStep, IEnumerable<byte[]> recoveryCodeHashes)
    {
        using var db = Open();
        using var tx = db.BeginTransaction();
        Execute(db, """
            UPDATE users SET totp_secret = totp_pending, totp_pending = NULL, totp_last_step = $step
            WHERE id = $id
            """, ("$step", usedStep), ("$id", userId));
        Execute(db, "DELETE FROM recovery_codes WHERE user_id = $u", ("$u", userId));
        foreach (var hash in recoveryCodeHashes)
            Execute(db, "INSERT INTO recovery_codes (user_id, code_hash) VALUES ($u, $h)", ("$u", userId), ("$h", hash));
        tx.Commit();
    }

    /// <returns>false se outro login já usou esse passo (o mesmo código duas vezes).</returns>
    public bool ConsumeTotpStep(long userId, long step) =>
        Run("UPDATE users SET totp_last_step = $step WHERE id = $id AND totp_last_step < $step",
            ("$step", step), ("$id", userId)) == 1;

    /// <summary>Usa um código de recuperação; cada um vale uma vez só.</summary>
    public bool ConsumeRecoveryCode(long userId, byte[] codeHash) =>
        Run("DELETE FROM recovery_codes WHERE user_id = $u AND code_hash = $h", ("$u", userId), ("$h", codeHash)) == 1;

    public int CountRecoveryCodes(long userId)
    {
        using var db = Open();
        using var cmd = Command(db, "SELECT COUNT(*) FROM recovery_codes WHERE user_id = $u", ("$u", userId));
        return Convert.ToInt32(cmd.ExecuteScalar());
    }

    // ───────────── Sessões e aparelhos ─────────────

    public void AddSession(byte[] tokenHash, long userId, long deviceId, DateTimeOffset expires)
    {
        using var db = Open();
        Execute(db, "DELETE FROM sessions WHERE expires < $now", ("$now", Now));
        Execute(db, "INSERT INTO sessions (token_hash, user_id, device_id, expires) VALUES ($t, $u, $d, $e)",
            ("$t", tokenHash), ("$u", userId), ("$d", deviceId), ("$e", expires.ToUnixTimeSeconds()));
    }

    public (long UserId, long? DeviceId)? GetSession(byte[] tokenHash)
    {
        using var db = Open();
        using var cmd = Command(db, "SELECT user_id, device_id FROM sessions WHERE token_hash = $t AND expires > $now",
            ("$t", tokenHash), ("$now", Now));
        using var r = cmd.ExecuteReader();
        return r.Read() ? (r.GetInt64(0), r.IsDBNull(1) ? null : r.GetInt64(1)) : null;
    }

    public void DeleteSession(byte[] tokenHash) =>
        Run("DELETE FROM sessions WHERE token_hash = $t", ("$t", tokenHash));

    /// <returns>O id do novo aparelho.</returns>
    public long AddDevice(byte[] tokenHash, long userId, string name)
    {
        using var db = Open();
        using var cmd = Command(db, """
            INSERT INTO devices (token_hash, user_id, name, created, last_used) VALUES ($t, $u, $n, $now, $now)
            RETURNING rowid
            """, ("$t", tokenHash), ("$u", userId), ("$n", name), ("$now", Now));
        return (long)cmd.ExecuteScalar()!;
    }

    /// <returns>O id do aparelho, se o token é de um aparelho dessa conta.</returns>
    public long? UseDevice(byte[] tokenHash, long userId)
    {
        using var db = Open();
        using var cmd = Command(db, """
            UPDATE devices SET last_used = $now WHERE token_hash = $t AND user_id = $u RETURNING rowid
            """, ("$t", tokenHash), ("$u", userId), ("$now", Now));
        return cmd.ExecuteScalar() is long id ? id : null;
    }

    public List<Device> GetDevices(long userId)
    {
        using var db = Open();
        using var cmd = Command(db, """
            SELECT rowid, name, created, last_used FROM devices WHERE user_id = $u ORDER BY last_used DESC
            """, ("$u", userId));
        using var r = cmd.ExecuteReader();
        var list = new List<Device>();
        while (r.Read()) list.Add(new Device(r.GetInt64(0), r.GetString(1), r.GetInt64(2), r.GetInt64(3)));
        return list;
    }

    /// <summary>Remove o aparelho e encerra as sessões dele: o próximo login ali pede senha e 2FA de novo.</summary>
    public bool DeleteDevice(long userId, long deviceId)
    {
        using var db = Open();
        using var tx = db.BeginTransaction();
        var removed = Execute(db, "DELETE FROM devices WHERE rowid = $d AND user_id = $u", ("$d", deviceId), ("$u", userId));
        Execute(db, "DELETE FROM sessions WHERE device_id = $d AND user_id = $u", ("$d", deviceId), ("$u", userId));
        tx.Commit();
        return removed == 1;
    }

    // ───────────── Cofre ─────────────

    public (long Revision, byte[]? Data) GetVault(long userId)
    {
        using var db = Open();
        using var cmd = Command(db, "SELECT revision, data FROM vaults WHERE user_id = $u", ("$u", userId));
        using var r = cmd.ExecuteReader();
        return r.Read() ? (r.GetInt64(0), (byte[])r[1]) : (0, null);
    }

    /// <returns>A nova revisão, ou null se <paramref name="baseRevision"/> não é a atual (outro aparelho salvou antes).</returns>
    public long? UpdateVault(long userId, long baseRevision, byte[] data) =>
        (baseRevision == 0
            ? Run("INSERT OR IGNORE INTO vaults (user_id, revision, data) VALUES ($u, 1, $d)", ("$u", userId), ("$d", data))
            : Run("UPDATE vaults SET revision = revision + 1, data = $d WHERE user_id = $u AND revision = $r",
                ("$u", userId), ("$d", data), ("$r", baseRevision))) == 1
            ? baseRevision + 1
            : null;
}
