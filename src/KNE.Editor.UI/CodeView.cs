// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using KNE.Editing;
using Lidara.UI.Core;
using System.Globalization;
using System.Text;

namespace KNE.Editor.UI;

// The document owns its history. A view owns scroll, provisional IME text
// and layout. Neither a resize nor a tab change recreates the document.
internal sealed class CodeView : IUiTextViewport
{
    private sealed class Part : UiComponent<UiVisual>
    {
        protected override UiVisual Describe() => Parameters;
    }

    private readonly UiEditor editor;
    internal CodeBuffer Buffer { get; }
    internal UiEditor Query { get; } = new(singleLine:true);
    internal bool Searching { get; set; }
    internal string Status { get; set; } = "";
    internal bool Light { get; set; }
    internal bool Plain { get; init; }
    internal Func<int,bool>? IsBreakpoint { get; set; }
    internal Action<int>? ToggleBreakpoint { get; set; }
    internal int? Stopped { get; set; }
    internal int? Diagnostic { get; private set; }
    internal UiRect Bounds { get; private set; }
    internal int First { get; private set; }
    internal int Page { get; private set; } = 1;
    internal int Left { get; private set; }
    internal double Gutter { get; private set; }
    internal double LineHeight { get; private set; } = 18;
    internal double Cell { get; private set; } = 8;
    private double map;
    private int width=1;
    private int? goal;
    private bool reveal=true, draggingMap, draggingGutter;
    private string? composition;
    public string Value => Buffer.Text;
    public int Anchor => Buffer.Anchor;
    public int Caret => Buffer.Caret;
    public bool Composing => composition!=null;
    public bool ReadOnly => Buffer.ReadOnly;
    public UiRect? Cursor { get; private set; }
    internal bool Invalid { get; private set; }
    internal int Row => Buffer.Line(Caret);
    internal int Column => Buffer.Map(Row).Column(Buffer.Map(Row).At(Caret));

    internal CodeView(CodeBuffer buffer)
    {
        Buffer=buffer;
        editor=UiEditor.Virtual(this);
        buffer.Changed+=()=> { Diagnostic=null; Status=""; Reveal(); };
    }

    internal void Reveal() { goal=null; reveal=Invalid=true; }
    internal void Go(int line,int column=1,string? message=null)
    {
        int row=Math.Clamp(line-1,0,Buffer.Count-1);
        Buffer.Move(Buffer.Begin(row)+Math.Clamp(column-1,0,Buffer.Limit(row)-Buffer.Begin(row)));
        Diagnostic=message==null ? null : row;
        Status=message ?? "";
        Reveal();
    }
    internal void Find(bool reverse)
    {
        Status=Buffer.Find(Query.Value,reverse) ? "" : "Совпадений нет";
        Reveal();
    }
    internal void Scroll(int rows,int columns=0)
    {
        First=Math.Clamp(First+rows,0,Math.Max(0,Buffer.Count-Page));
        Left=Math.Max(0,Left+columns);
        reveal=false;
        Invalid=true;
    }

    public void Point(double x,double y,bool extend)
    {
        composition=null;
        if (!extend)
        {
            draggingMap=map>0 && x>=Bounds.Width-map;
            draggingGutter=x<Gutter;
        }
        if (draggingMap)
        {
            Scroll((int)(y/Math.Max(2,Math.Min(2d*Buffer.Count,2*Math.Floor(Bounds.Height/2)))*Buffer.Count)-Page/2-First);
            return;
        }
        int row=First+(int)Math.Floor(y/LineHeight);
        if (draggingGutter)
        {
            if (!extend && row>=0 && row<Buffer.Count) ToggleBreakpoint?.Invoke(row+1);
            Invalid=true;
            return;
        }
        row=Math.Clamp(row,0,Buffer.Count-1);
        Buffer.Move(Buffer.Map(row).Hit(Left+(x-Gutter)/Cell),extend);
        Reveal();
    }
    internal void BeginPress() => draggingMap=draggingGutter=false;

    public void Compose(string? text)
    {
        composition=string.IsNullOrEmpty(text) ? null : text;
        Reveal();
    }
    public void Replace(string text,bool all)
    {
        bool ime=Composing;
        composition=null;
        if (all || ime || Plain) Buffer.Replace(text,all);
        else Buffer.Type(text);
        Reveal();
    }

    public bool Key(UiKey key,bool extend,IUiClipboard? clipboard)
    {
        if (Composing) return false;
        int? target=null;
        switch (key)
        {
            case UiKey.Left: case UiKey.Right:
                bool left=key==UiKey.Left;
                Buffer.Move(!extend && Anchor!=Caret ? left ? Buffer.Start : Buffer.End : Buffer.Adjacent(left ? -1 : 1),extend);
                break;
            case UiKey.Home: Buffer.Move(Buffer.Begin(Row),extend); break;
            case UiKey.End: Buffer.Move(Buffer.Limit(Row),extend); break;
            case UiKey.PageUp: case UiKey.PageDown: case UiKey.Up: case UiKey.Down:
                int step=key is UiKey.PageUp or UiKey.PageDown ? Page : 1;
                target=goal ?? Column;
                int row=Math.Clamp(Row+(key is UiKey.Up or UiKey.PageUp ? -step : step),0,Buffer.Count-1);
                Buffer.Move(Buffer.Map(row).Hit(target.Value),extend);
                break;
            case UiKey.SelectAll: Buffer.Select(0,Value.Length); break;
            case UiKey.Copy: case UiKey.Cut:
                if (Anchor!=Caret && clipboard?.Write(Buffer.Selection)==true && key==UiKey.Cut && !ReadOnly) Buffer.Replace("");
                break;
            case UiKey.Paste when !ReadOnly:
                if (clipboard?.Read() is {} paste) Buffer.Replace(paste);
                break;
            case UiKey.Backspace: case UiKey.Delete: Buffer.Delete(key==UiKey.Backspace); break;
            case UiKey.Undo: case UiKey.Redo: Buffer.History(key==UiKey.Redo); break;
            case UiKey.Enter when !ReadOnly: Buffer.NewLine(); break;
            case UiKey.Tab when !ReadOnly: Buffer.Indent(extend); break;
            default: return false;
        }
        Reveal();
        goal=target;
        return true;
    }

    private static readonly uint[] DarkInk=[0xff569cd6,0xffc586c0,0xffdcdcaa,0xff9cdcfe,0xffb5cea8,0xffce9178,
        0xff6a9955,0xffffd700,0xffda70d6,0xff179fff,0xfff44747,0xffd4d4d4];
    private static readonly uint[] LightInk=[0xff0000a0,0xff8f008f,0xff795e26,0xff005a83,0xff096b52,0xffa31515,
        0xff008000,0xff886000,0xff8f008f,0xff005a83,0xffcc0000,0xff202733];

    private uint Ink(LuaToken? token) => (Light ? LightInk : DarkInk)[token?.Kind switch
    {
        LuaTokenKind.Keyword=>0,LuaTokenKind.Control=>1,LuaTokenKind.Function=>2,LuaTokenKind.Identifier=>3,
        LuaTokenKind.Number=>4,LuaTokenKind.String=>5,LuaTokenKind.Comment=>6,
        LuaTokenKind.Bracket=>7+token.Depth%3,LuaTokenKind.InvalidBracket=>10,_=>11
    }];

    internal UiElement Build(IUiTextMetrics metrics,string id,string name,UiRect area,bool focused,bool minimap,bool disabled)
    {
        var line=metrics.Monospace.Measure("M",14);
        LineHeight=Math.Ceiling(line.Height+1);
        Cell=Math.Max(1,line.Width);
        map=minimap ? 84 : 0;
        Gutter=Plain ? 0 : (Buffer.Count.ToString().Length+2)*Cell;
        if (Bounds.Width!=area.Width || Bounds.Height!=area.Height) reveal=true;
        Bounds=area;
        Page=Math.Max(1,(int)(area.Height/LineHeight));
        width=Math.Max(1,(int)((area.Width-map-Gutter-2)/Cell));
        int cursorRow=Composing ? Buffer.Line(Buffer.Start) : Row;
        int cursorCol=Column;
        if (composition!=null)
        {
            var start=Buffer.Map(cursorRow);
            cursorCol=start.Column(start.At(Buffer.Start))+new StringInfo(composition).LengthInTextElements;
        }
        First=Math.Min(First,Math.Max(0,Buffer.Count-Page));
        if (reveal)
        {
            First=Math.Clamp(First,Math.Max(0,cursorRow-Page+1),cursorRow);
            Left=Math.Clamp(Left,Math.Max(0,cursorCol-width+1),cursorCol);
        }
        reveal=Invalid=false;
        List<UiElement> parts=[];
        void Draw(string key,UiRect rect,uint color,string? text=null,uint? border=null,string? label=null)
        {
            if (rect.IsEmpty) return;
            UiVisual visual=new(new(Width:rect.Width,Height:rect.Height),new(rect.X,rect.Y),
                label==null ? default : new("text",label), Fill:text==null ? color : null,Outline:border,
                Text:text==null ? null : new UiText(text,14,color){Monospace=true});
            parts.Add(UiElement.Create<Part,UiVisual>(key,visual));
        }
        double X(int column)=>Gutter+(column-Left)*Cell;
        double right=area.Width-map;
        uint background=Light ? 0xffffffff : 0xff1e1e1e;
        uint muted=Light ? 0xff637083 : 0xff858585;
        uint selected=Light ? 0xffccdef9 : 0xff264f78;
        var tokens=Plain ? Array.Empty<LuaToken>() : Buffer.Tokens;
        int index=Plain ? 0 : Buffer.TokenIndex(Caret-1);
        LuaToken? match=index<tokens.Count && tokens[index].Partner!=null && tokens[index].Start<=Caret ? tokens[index] : null;
        for (int row=First;row<Math.Min(Buffer.Count,First+Page+1);row++)
        {
            double y=(row-First)*LineHeight;
            var cells=Buffer.Map(row);
            int start=Buffer.Begin(row);
            if (row==cursorRow || row==Diagnostic || Stopped==row+1)
                Draw("line/"+row,new(Gutter,y,right-Gutter,LineHeight),Light ? 0xfff0f3f7 : 0xff202020,
                    border:row==Diagnostic ? 0xffec5252 : Stopped==row+1 ? 0xffffb200 : Light ? 0xffd9e0eb : 0xff333333);
            if (!Plain)
            {
                string number=(row+1).ToString();
                bool point=IsBreakpoint?.Invoke(row+1)==true;
                Draw("number/"+row,new(Gutter-(number.Length+1)*Cell,y,Gutter,LineHeight),
                    point ? 0xffec5252 : muted,number,label:point ? "Точка останова, строка "+number : null);
            }
            if (Buffer.Start!=Buffer.End && Buffer.Start<=cells.End && Buffer.End>start)
            {
                double a=X(cells.Column(cells.At(Math.Max(Buffer.Start,start))));
                double b=Buffer.End>cells.End ? X(cells.Cells+1) : X(cells.Column(cells.At(Buffer.End)));
                if (b>Gutter && a<right) Draw("selection/"+row,new(Math.Max(Gutter,a),y,
                    Math.Min(right,b)-Math.Max(Gutter,a),LineHeight),selected);
            }
            int i=cells.Cell(Left);
            int token=Plain ? 0 : Buffer.TokenIndex(cells.Offset(i));
            // Never send the hidden tail of a long line to the font shaper.
            // Each run starts at a grapheme boundary, independent of lexer boundaries.
            while (cells.Offset(i)<cells.End && cells.Column(i)<Left+width)
            {
                int off=cells.Offset(i);
                while (token<tokens.Count && tokens[token].End<=off) token++;
                LuaToken? t=token<tokens.Count ? tokens[token] : null;
                int until=t==null ? cells.End : t.Start>off ? t.Start : t.End;
                if (Value[off]=='\t') { i++; continue; }
                int col=cells.Column(i);
                do { i++; } while (cells.Offset(i)<until && cells.Column(i)<Left+width && Value[cells.Offset(i)]!='\t');
                if (match!=null && (off==match.Start || off==match.Partner))
                    Draw("pair/"+off,new(X(col),y,Cell,LineHeight),selected,border:muted);
                Draw("run/"+off,new(X(col),y,right-X(col),LineHeight),Ink(t?.Start<=off ? t : null),Value[off..cells.Offset(i)]);
            }
        }
        Cursor=new(X(cursorCol),(cursorRow-First)*LineHeight,1,LineHeight);
        if (focused && cursorRow>=First && cursorRow<First+Page && cursorCol>=Left && cursorCol<Left+width)
        {
            var bar=Cursor.Value;
            if (composition!=null)
            {
                double left=Math.Max(Gutter,bar.X-new StringInfo(composition).LengthInTextElements*Cell);
                var rect=new UiRect(left,bar.Y,bar.X-left,LineHeight);
                Draw("ime-box",rect,selected);
                Draw("ime",rect,Ink(null),composition);
            }
            Draw("caret",bar,Ink(null));
        }
        if (minimap)
        {
            Draw("map",new(right,0,map,area.Height),background,label:"Миникарта кода");
            int samples=Math.Min(Buffer.Count,(int)(area.Height/2));
            for(int i=0;i<samples;i++)
            {
                int row=(int)((long)i*Buffer.Count/samples);
                int start=Buffer.Begin(row);
                int n=Buffer.TokenIndex(start);
                Draw("mini/"+row,new(right+2,i*2,Math.Min(80,Buffer.Limit(row)-start),1),Ink(n<tokens.Count ? tokens[n] : null));
            }
            double scale=2d*samples/Buffer.Count;
            Draw("range",new(right,First*scale,map,Math.Max(2,Math.Min(samples*2,Page*scale))),0x406e91b1);
        }
        var field=new UiVisual(new(Width:area.Width,Height:area.Height),new(area.X,area.Y),
            new("edit",name,Disabled:disabled,Action:"setValue"),HitTest:!disabled,Fill:background,
            FocusColor:0xfff49a47,Text:new("",14,Ink(null)),Editor:editor);
        return UiElement.Create<Part,UiVisual>(id,field,parts.ToArray());
    }
}
