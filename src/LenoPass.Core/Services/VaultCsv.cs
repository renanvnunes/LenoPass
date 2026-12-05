using System.Text;
using LenoPass.Models;

namespace LenoPass.Services;

/// <summary>Resultado de uma importação: entradas novas e quantas linhas foram ignoradas.</summary>
public sealed record CsvImport(List<VaultEntry> Entries, int Skipped);

/// <summary>
/// Exporta e importa o cofre em CSV. A exportação usa o formato do Chrome (name,url,username,password,note),
/// que Bitwarden, 1Password e KeePassXC também importam. A importação reconhece as colunas desses apps.
/// </summary>
public static class VaultCsv
{
    private static readonly string[] TitleColumns = ["name", "title", "item name", "account"];
    private static readonly string[] UrlColumns = ["url", "login_uri", "website", "web site", "uri", "login url"];
    private static readonly string[] UserColumns = ["username", "login_username", "user name", "login", "email", "user"];
    private static readonly string[] PasswordColumns = ["password", "login_password"];
    private static readonly string[] NotesColumns = ["note", "notes", "extra", "comments"];

    public static string Export(IEnumerable<VaultEntry> entries)
    {
        var sb = new StringBuilder("name,url,username,password,note\n");
        foreach (var e in entries)
            sb.AppendJoin(',', Quote(e.Title), Quote(e.Url), Quote(e.Username), Quote(e.Password), Quote(e.Notes)).Append('\n');
        return sb.ToString();
    }

    /// <exception cref="FormatException">O arquivo não tem colunas reconhecíveis.</exception>
    public static CsvImport Import(string text)
    {
        var rows = Parse(text);
        if (rows.Count == 0)
            throw new FormatException("Arquivo vazio.");

        var header = rows[0].Select(h => h.Trim().ToLowerInvariant()).ToList();
        int Col(string[] names) => names.Select(n => header.IndexOf(n)).FirstOrDefault(i => i >= 0, -1);
        int title = Col(TitleColumns), url = Col(UrlColumns), user = Col(UserColumns),
            pass = Col(PasswordColumns), notes = Col(NotesColumns);
        if (pass < 0)
            throw new FormatException("Não achei a coluna de senha. Use um CSV exportado do Chrome, Bitwarden, 1Password, KeePassXC ou LenoPass.");

        var entries = new List<VaultEntry>();
        var skipped = 0;
        foreach (var row in rows.Skip(1))
        {
            string Get(int i) => i >= 0 && i < row.Count ? row[i] : "";
            var entry = new VaultEntry
            {
                Title = Get(title).Trim(),
                Url = Get(url).Trim(),
                Username = Get(user),
                Password = Get(pass),
                Notes = Get(notes),
            };
            if (entry.Username == "" && entry.Password == "")
            {
                skipped++; // nota segura, cartão etc.: sem login para guardar
                continue;
            }
            if (entry.Title == "" && Uri.TryCreate(entry.Url, UriKind.Absolute, out var uri))
                entry.Title = uri.Host.StartsWith("www.") ? uri.Host[4..] : uri.Host;
            entries.Add(entry);
        }
        return new CsvImport(entries, skipped);
    }

    /// <summary>Identifica o mesmo login (título, site, usuário e senha) para não importar de novo.</summary>
    public static (string, string, string, string) LoginKey(VaultEntry e) => (e.Title, e.Url, e.Username, e.Password);

    private static string Quote(string value) =>
        value.IndexOfAny([',', '"', '\r', '\n']) >= 0 || value != value.Trim()
            ? $"\"{value.Replace("\"", "\"\"")}\""
            : value;

    /// <summary>CSV do RFC 4180: aspas, aspas duplicadas e quebras de linha dentro de campos.</summary>
    private static List<List<string>> Parse(string text)
    {
        var rows = new List<List<string>>();
        var row = new List<string>();
        var field = new StringBuilder();
        var quoted = false;
        var i = text.Length > 0 && text[0] == '﻿' ? 1 : 0;

        void EndField() { row.Add(field.ToString()); field.Clear(); }
        void EndRow()
        {
            EndField();
            if (row.Count > 1 || row[0] != "") rows.Add(row); // pula linhas em branco
            row = [];
        }

        for (; i < text.Length; i++)
        {
            var c = text[i];
            if (quoted)
            {
                if (c != '"') field.Append(c);
                else if (i + 1 < text.Length && text[i + 1] == '"') { field.Append('"'); i++; }
                else quoted = false;
            }
            else if (c == '"') quoted = true;
            else if (c == ',') EndField();
            else if (c == '\n') EndRow();
            else if (c != '\r') field.Append(c);
        }
        if (field.Length > 0 || row.Count > 0) EndRow();
        return rows;
    }
}
