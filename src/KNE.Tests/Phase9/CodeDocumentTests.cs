// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later


using System.IO;
using System.Text;
using KNE.Editing;
using Xunit;

namespace KNE.Tests.Phase9;

public sealed class CodeDocumentTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(65001)]
    [InlineData(1200)]
    [InlineData(1201)]
    [InlineData(12000)]
    [InlineData(12001)]
    public async Task EditReopenAndConvertPreserveOriginalBytes(int codePage)
    {
        using var storage=new TempProject();
        var encoding=codePage==0 ? new UTF8Encoding(false) : Encoding.GetEncoding(codePage);
        const string input="-- Текст 🎮\r\nlocal x = 1\nreturn x\r\n";
        foreach (string extension in new[]{".lua",".krl"})
        {
            string path=storage.Write("game/scripts/test"+extension,"");
            await File.WriteAllTextAsync(path,input,encoding);
            var document=await ScriptDocument.OpenAsync(storage.ProjectPath,path);
            var draft=new CodeBuffer(document.Code);
            Assert.True(draft.Find("1"));
            draft.Replace("2");
            document.Code=draft.Text;
            await document.SaveAsync();
            var reopened=await ScriptDocument.OpenAsync(storage.ProjectPath,path);
            Assert.Equal(input.Replace("1","2"),reopened.Code);
            var expected=encoding.GetPreamble().Concat(encoding.GetBytes(draft.Text)).ToArray();
            Assert.Equal(expected,await File.ReadAllBytesAsync(path));
            if (extension==".lua")
            {
                var graph=await ScriptDocument.OpenAsync(storage.ProjectPath,await reopened.ConvertLuaAsync());
                var generated=new CodeBuffer(graph.Graph!.Compile(),readOnly:true);
                generated.Type("discard");
                Assert.Equal(draft.Text,generated.Text);
                Assert.Equal(path,await graph.ConvertLuaAsync());
                Assert.Equal(expected,await File.ReadAllBytesAsync(path));
            }
        }
    }

    [Fact]
    public async Task MalformedInputCannotBeRewrittenWithReplacementCharacters()
    {
        using var storage=new TempProject();
        string path=storage.Write("game/scripts/source.lua","");
        byte[] source=[0xff,0xfe,0x21];
        await File.WriteAllBytesAsync(path,source);
        await Assert.ThrowsAsync<DecoderFallbackException>(()=>ScriptDocument.OpenAsync(storage.ProjectPath,path));
        Assert.Equal(source,await File.ReadAllBytesAsync(path));
    }

    [Fact]
    public async Task ChangingOnlyTheBomStillConflicts()
    {
        using var storage=new TempProject();
        string path=storage.Write("game/scenes/main.krl","-- исходник");
        var document=await ScriptDocument.OpenAsync(storage.ProjectPath,path);
        await File.WriteAllTextAsync(path,document.Code,new UTF8Encoding(true));
        var external=await File.ReadAllBytesAsync(path);
        document.Code+="!";
        await Assert.ThrowsAsync<IOException>(()=>document.SaveAsync());
        Assert.True(document.IsDirty);
        Assert.Equal(external,await File.ReadAllBytesAsync(path));
    }
}
