// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.IO;
using Xunit;

namespace KNE.Tests;

public sealed class TranslationSessionTests
{
    [Fact]
    public async Task SwitchAndRetryPreserveDraftAndRejectPartialImports()
    {
        using var fixture = new TempProject();
        var project = await fixture.LoadAsync();
        var session = new TranslationSession(project, default);
        await session.LoadAsync(new Dictionary<string,string>());
        var row = session.Rows.First();
        row.Draft.Text = "First";
        session.SelectLanguage("pt-BR");
        Assert.Empty(session.Rows[0].Draft.Text);
        Assert.Throws<InvalidDataException>(() => session.SelectLanguage("ru"));
        Assert.Equal("pt-br", session.Language);
        session.SelectLanguage("en");
        Assert.Same(row.Draft, session.Rows[0].Draft);
        var path = Path.Combine(fixture.Root, "bad.json");
        await File.WriteAllBytesAsync(path, PluginDialogues.Export(
            [new(row.Id, "", "Changed"), new("unknown", "", "Unknown")], ".json"));
        await Assert.ThrowsAsync<InvalidDataException>(() => session.ImportAsync(path));
        Assert.Equal("First", row.Draft.Text);
        Assert.Empty(ProjectTranslations.Load(project, "en").Values);
        await session.SaveAsync();
        Assert.Equal("First", ProjectTranslations.Load(project, "en").Values[row.Entry.Key]);
    }

    [Theory]
    [InlineData(".json")]
    [InlineData(".docx")]
    [InlineData(".pdf")]
    [InlineData(".txt")]
    [InlineData(".md")]
    public async Task ExportBothColumnsAndReadEditableFormats(string extension)
    {
        using var fixture = new TempProject();
        var session = new TranslationSession(await fixture.LoadAsync(), default);
        await session.LoadAsync(new Dictionary<string,string>());
        string path = Path.Combine(fixture.Root, "out" + extension);
        await session.ExportAsync(path, extension, false);
        Assert.True(new FileInfo(path).Length > 0);
        var draft = session.Rows[0].Draft;
        draft.Text = "«Кадр»";
        await session.ExportAsync(path, extension, true);
        if (extension is ".json" or ".docx")
        {
            draft.Text = "";
            await session.ImportAsync(path);
            Assert.Equal("«Кадр»", draft.Text);
        }
        else if (extension != ".pdf") Assert.Contains(draft.Text, File.ReadAllText(path));
    }
}
