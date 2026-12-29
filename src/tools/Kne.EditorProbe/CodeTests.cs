// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later


using KNE.Editing;
using KNE.Editor.UI;
using Lidara.UI.Core;
using Lidara.UI.Skia;
using Xunit;

namespace Kne.EditorProbe;

public sealed class CodeTests
{
    [Fact]
    public void IndentAndUndoPreserveSelectionDirectionAndExcludeLastColumnZero()
    {
        const string text="first\r\n  second\r\nthird";
        var doc=new CodeBuffer(text);
        int start=text.IndexOf("third",StringComparison.Ordinal);
        doc.Select(start,0);
        doc.Indent(false);
        Assert.Equal("    first\r\n      second\r\nthird",doc.Text);
        Assert.Equal("first\r\n      second\r\n",doc.Selection);
        Assert.True(doc.Anchor>doc.Caret);
        doc.History(false);
        Assert.Equal((text,start,0),(doc.Text,doc.Anchor,doc.Caret));
        doc.History(true);
        doc.Indent(true);
        Assert.Equal(text,doc.Text);
        Assert.False(doc.CanRedo);
    }

    [Theory]
    [InlineData("function main()\n    end",23,"function main()\nend\n")]
    [InlineData("local data = {}\r\n",14,"local data = {\r\n    \r\n}\r\n")]
    [InlineData("local text = [=[\n    end\n]=]",24,"local text = [=[\n    end\n    \n]=]")]
    public void EnterUsesLuaSyntaxAndPreservesEol(string input,int caret,string expected)
    {
        var doc=new CodeBuffer(input);
        doc.Move(caret);
        doc.NewLine();
        Assert.Equal(expected,doc.Text);
        doc.History(false);
        Assert.Equal(input,doc.Text);
    }

    [Fact]
    public void PairCommentsAndFindInBothDirections()
    {
        var doc=new CodeBuffer("alpha alpha");
        Assert.True(doc.Find("ALPHA"));
        doc.Type("(");
        Assert.Equal("(alpha) alpha",doc.Text);
        doc.Move(doc.End);
        doc.Type(")");
        Assert.Equal(7,doc.Caret);
        Assert.True(doc.Find("Alpha",true));
        Assert.Equal(1,doc.Start);
        Assert.True(doc.Find("Alpha",true));
        Assert.Equal(8,doc.Start);
        doc.Replace("-- comment",true);
        doc.Type("{");
        Assert.Equal("-- comment{",doc.Text);
        doc.Replace("",true);
        doc.Type("\"");
        doc.Type("Привет");
        doc.Type("\"");
        Assert.Equal("\"Привет\"",doc.Text);
        // As in AvalonEdit, the closing quote still belongs to the string token.
        doc.Type(" ");
        doc.Type("(");
        Assert.EndsWith("()",doc.Text);
        doc.Delete(true);
        Assert.Equal("\"Привет\" ",doc.Text);
    }

    [Fact]
    public void Utf16CoordinatesSkipWholeGraphemesAndCrLf()
    {
        var doc=new CodeBuffer("\tе\u0301👨‍👩‍👦\r\n計\n");
        var row=doc.Map(0);
        Assert.Equal(6,row.Cells);
        Assert.Equal(1,row.Hit(4));
        Assert.Equal(3,row.Hit(5));
        doc.Move(doc.Begin(1));
        doc.Delete(true);
        Assert.Equal("\tе\u0301👨‍👩‍👦計\n",doc.Text);
        doc.Delete(true);
        Assert.Equal("\tе\u0301計\n",doc.Text);
        doc.Delete(true);
        Assert.Equal("\t計\n",doc.Text);
        doc.History(false);
        Assert.Equal(3,doc.Caret);
    }

    private sealed class Clipboard : IUiClipboard
    {
        public string Value="";
        public bool Accept;
        public string Read()=>Value;
        public bool Write(string text) { Value=text; return Accept; }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ClipboardCutRequiresSuccessAndAnEditableDocument(bool readOnly)
    {
        var view=new CodeView(new("код",readOnly));
        var clip=new Clipboard();
        view.Key(UiKey.SelectAll,false,null);
        view.Key(UiKey.Cut,false,clip);
        Assert.Equal("код",clip.Value);
        Assert.Equal("код",view.Value);
        clip.Accept=true;
        view.Key(UiKey.Cut,false,clip);
        Assert.Equal(readOnly ? "код" : "",view.Value);
        clip.Value="(";
        view.Key(UiKey.Paste,false,clip);
        Assert.Equal(readOnly ? "код" : "(",view.Value);
    }

    [Fact]
    public void VisibleRunsStayBoundedAtTheEndOfALargeFile()
    {
        using var metrics=new SkiaReceiver(()=>null);
        var panel=new BrowserPanel(new(),metrics,_=>{});
        panel.Resize(new(1100,700,96));
        panel.Mount(new(false,"Проект",[],[new("doc","main.krl")]));
        string text=string.Concat(Enumerable.Repeat("-- 123\r\n",50000))+new string('x',100000);
        var view=new CodeView(new(text));
        view.Buffer.Select(0,text.Length);
        panel.PresentCode(new("doc","main.krl",view,false,true));
        Assert.Equal(50000,view.Row);
        Assert.True(view.First>49000);
        Assert.True(view.Left>99000);
        Assert.Equal(text,view.Buffer.Selection);
        Assert.True(panel.Frame.Nodes.Count<1000);
        Assert.Single(panel.Frame.Nodes,n=>n.Key=="map" && n.Bounds.Width==84);
        Assert.Contains(panel.Frame.Nodes,n=>n.Key=="caret" && !n.Visible.IsEmpty);
        view.Point(view.Bounds.Width-2,0,false);
        Assert.Equal(0,view.First);
        view.Go(4,2,"Диагностика");
        panel.UpdateCode();
        Assert.Equal(3,view.Diagnostic);
        Assert.Equal(1,view.Column);
        Assert.True(panel.Root.Input.Compose("文"));
        Assert.Equal(text,view.Value);
        panel.Key(UiKey.Escape);
        Assert.False(view.Composing);
        Assert.Equal(text,view.Value);
    }
}
