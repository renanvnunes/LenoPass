using LenoPass.Models;
using LenoPass.Services;
using Xunit;

namespace LenoPass.Tests;

public class VaultCsvTests
{
    [Fact]
    public void ExportThenImportKeepsEverything()
    {
        var entries = new List<VaultEntry>
        {
            new() { Title = "Banco, \"conta\"", Url = "https://banco.com", Username = " ana ", Password = "a,b\"c", Notes = "linha 1\nlinha 2" },
            new() { Title = "Mail", Url = "", Username = "ana@x.com", Password = "=1+2", Notes = "" },
        };
        var back = VaultCsv.Import(VaultCsv.Export(entries));
        Assert.Equal(0, back.Skipped);
        Assert.Equal(entries.Select(VaultCsv.LoginKey), back.Entries.Select(VaultCsv.LoginKey));
        Assert.Equal("linha 1\nlinha 2", back.Entries[0].Notes);
    }

    [Fact]
    public void ImportsBitwardenColumnsAndSkipsNotes()
    {
        const string csv = "﻿folder,favorite,type,name,notes,fields,reprompt,login_uri,login_username,login_password,login_totp\r\n" +
                           ",,login,GitHub,obs,,0,https://github.com,renan,s3nh4,\r\n" +
                           ",,note,Nota,segredo,,0,,,,\r\n";
        var result = VaultCsv.Import(csv);
        var e = Assert.Single(result.Entries);
        Assert.Equal(("GitHub", "https://github.com", "renan", "s3nh4"), VaultCsv.LoginKey(e));
        Assert.Equal("obs", e.Notes);
        Assert.Equal(1, result.Skipped);
    }

    [Fact]
    public void ImportsKeePassXcAndFillsTitleFromUrl()
    {
        const string csv = "\"Group\",\"Title\",\"Username\",\"Password\",\"URL\",\"Notes\"\n" +
                           "\"Root\",\"\",\"bob\",\"pw\",\"https://www.exemplo.com/login\",\"\"\n";
        var e = Assert.Single(VaultCsv.Import(csv).Entries);
        Assert.Equal("exemplo.com", e.Title);
    }

    [Fact]
    public void RejectsFileWithoutPasswordColumn() =>
        Assert.Throws<FormatException>(() => VaultCsv.Import("a,b\n1,2\n"));
}
