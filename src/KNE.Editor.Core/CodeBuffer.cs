// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Globalization;
using System.Text;

namespace KNE.Editing;

/// <summary>One draft per document. Offsets are UTF-16, rows and display columns are zero-based.</summary>
public sealed partial class CodeBuffer
{
    private sealed record Edit(int Offset,string Before,string After,int Anchor,int Caret,int NextAnchor,int NextCaret);
    private readonly List<Edit> undo = [], redo = [];
    private readonly List<int> starts = [];
    private readonly Dictionary<int,Row> rows = [];
    private IReadOnlyList<LuaToken>? tokens;
    private long historySize;
    public string Text { get; private set; }
    public bool ReadOnly { get; }
    public int Anchor { get; private set; }
    public int Caret { get; private set; }
    public int Start => Math.Min(Anchor,Caret);
    public int End => Math.Max(Anchor,Caret);
    public string Selection => Text[Start..End];
    public int Count => starts.Count;
    public long Revision { get; private set; }
    public bool CanUndo => undo.Count != 0;
    public bool CanRedo => redo.Count != 0;
    public IReadOnlyList<LuaToken> Tokens => tokens ??= LuaSyntax.Parse(Text);
    public event Action? Changed;

    public CodeBuffer(string text,bool readOnly=false)
    {
        Text = text;
        ReadOnly = readOnly;
        Index();
    }

    private void Index()
    {
        starts.Clear();
        starts.Add(0);
        // Keep the original mixed line endings. There is no insertion point
        // inside CRLF or in the middle of a Unicode text element.
        for (int i=0;i<Text.Length;i++)
        {
            if (Text[i] is not ('\r' or '\n')) continue;
            if (Text[i]=='\r' && i+1<Text.Length && Text[i+1]=='\n') i++;
            starts.Add(i+1);
        }
        rows.Clear();
        tokens = null;
    }

    public int Line(int offset)
    {
        int i = starts.BinarySearch(Math.Clamp(offset,0,Text.Length));
        return i>=0 ? i : ~i-1;
    }

    public int Begin(int row) => starts[row];
    public int Limit(int row)
    {
        if (row+1==Count) return Text.Length;
        int end = starts[row+1]-1;
        return end>starts[row] && Text[end-1]=='\r' ? end-1 : end;
    }

    public sealed class Row
    {
        private readonly int[] offsets,columns;
        internal Row(string text,int start,int length)
        {
            offsets = StringInfo.ParseCombiningCharacters(text.Substring(start,length));
            columns = new int[offsets.Length+1];
            for (int i=0;i<offsets.Length;i++)
            {
                offsets[i]+=start;
                columns[i+1]=columns[i]+(text[offsets[i]]=='\t' ? 4-columns[i]%4 : 1);
            }
            End = start+length;
        }
        public int End { get; }
        public int Cells => columns[^1];
        public int Offset(int index) => index>=offsets.Length ? End : offsets[index];
        public int Column(int index) => columns[index];
        public int At(int offset)
        {
            int i=Array.BinarySearch(offsets,offset);
            return i<0 ? ~i : i;
        }
        public int Cell(int column)
        {
            int i=Array.BinarySearch(columns,Math.Clamp(column,0,Cells));
            return i<0 ? ~i-1 : i;
        }
        public int Hit(double column)
        {
            int i=Cell((int)column);
            if (i<offsets.Length && column>=(columns[i]+columns[i+1])/2d) i++;
            return Offset(i);
        }
    }

    public Row Map(int row)
    {
        if (!rows.TryGetValue(row,out var value))
        {
            // Bound cached text-element maps even when dragging the minimap.
            if (rows.Count>=256) rows.Clear();
            value=rows[row]=new(Text,Begin(row),Limit(row)-Begin(row));
        }
        return value;
    }

    private int Snap(int offset)
    {
        offset=Math.Clamp(offset,0,Text.Length);
        int row=Line(offset);
        if (offset>Limit(row)) return Begin(row+1);
        var map=Map(row);
        return map.Offset(map.At(offset));
    }

    public void Select(int anchor,int caret)
    {
        Anchor=Snap(anchor);
        Caret=Snap(caret);
    }
    public void Move(int offset,bool extend=false) => Select(extend ? Anchor : offset,offset);

    public int Adjacent(int direction)
    {
        int row=Line(Caret);
        var map=Map(row);
        if (direction<0 && Caret==Begin(row)) return row==0 ? 0 : Limit(row-1);
        if (direction>0 && Caret==map.End) return row+1==Count ? Text.Length : Begin(row+1);
        return map.Offset(map.At(Caret)+direction);
    }

    private void Commit(int start,int end,string insertion,int anchor,int caret)
    {
        if (ReadOnly) return;
        string removed=Text[start..end];
        if (removed==insertion) { Select(anchor,caret); return; }
        var edit=new Edit(start,removed,insertion,Anchor,Caret,anchor,caret);
        redo.Clear();
        undo.Add(edit);
        historySize+=removed.Length+insertion.Length;
        // Keep deltas rather than retaining a complete large string per keystroke.
        while (undo.Count>1 && (undo.Count>512 || historySize>8*1024*1024))
        {
            historySize-=undo[0].Before.Length+undo[0].After.Length;
            undo.RemoveAt(0);
        }
        Apply(start,end-start,insertion,anchor,caret);
    }

    private void Apply(int offset,int length,string insertion,int anchor,int caret)
    {
        Text=string.Concat(Text.AsSpan(0,offset),insertion,Text.AsSpan(offset+length));
        Index();
        Select(anchor,caret);
        Revision++;
        Changed?.Invoke();
    }

    public void History(bool forward)
    {
        var stack=forward ? redo : undo;
        if (ReadOnly || stack.Count==0) return;
        var edit=stack[^1];
        stack.RemoveAt(stack.Count-1);
        (forward ? undo : redo).Add(edit);
        historySize+=(forward ? 1 : -1)*(edit.Before.Length+edit.After.Length);
        if (forward) Apply(edit.Offset,edit.Before.Length,edit.After,edit.NextAnchor,edit.NextCaret);
        else Apply(edit.Offset,edit.After.Length,edit.Before,edit.Anchor,edit.Caret);
    }

    public void Replace(string text,bool all=false)
    {
        int start=all ? 0 : Start;
        Commit(start,all ? Text.Length : End,text,start+text.Length,start+text.Length);
    }

    public bool Find(string needle,bool reverse=false)
    {
        if (needle.Length==0 || needle.Length>Text.Length) return false;
        const StringComparison comparison=StringComparison.OrdinalIgnoreCase;
        int match=reverse ? (Start==0 ? -1 : Text.LastIndexOf(needle,Start-1,comparison)) :
            Text.IndexOf(needle,End,comparison);
        if (match<0) match=reverse ? Text.LastIndexOf(needle,comparison) : Text.IndexOf(needle,comparison);
        if (match<0) return false;
        Select(match,match+needle.Length);
        return true;
    }

    public int TokenIndex(int offset)
    {
        int lo=0,hi=Tokens.Count;
        while (lo<hi)
        {
            int mid=(lo+hi)/2;
            if (Tokens[mid].End<=offset) lo=mid+1; else hi=mid;
        }
        return lo;
    }

    private LuaToken? Context()
    {
        int i=TokenIndex(Caret-1);
        return i<Tokens.Count && Tokens[i].Start<Caret && Tokens[i].Kind is LuaTokenKind.Comment or LuaTokenKind.String
            ? Tokens[i] : null;
    }

    private static char Close(char c) => c switch
    {
        '('=>')','['=>']','{'=>'}','\''=>'\'','"'=>'"',_=>'\0'
    };

    public void Type(string text)
    {
        if (ReadOnly) return;
        if (text.Length==1 && "()[]{}'\"".Contains(text[0]))
        {
            var c=text[0];
            var context=Context();
            bool escaped=false;
            for (int i=Caret-1;i>=0 && Text[i]=='\\';i--) escaped=!escaped;
            if (Start==End && Caret<Text.Length && Text[Caret]==c && !escaped &&
                (c is ')' or ']' or '}' && context==null ||
                 c is '\'' or '"' && context?.Kind==LuaTokenKind.String && context.End==Caret+1))
            {
                Move(Caret+1);
                return;
            }
            if (context==null && Close(c)!='\0')
            {
                Commit(Start,End,c+Selection+Close(c),Start+1,End+1);
                return;
            }
        }
        Replace(text);
    }

    public void Delete(bool back)
    {
        if (Start!=End) { Replace(""); return; }
        if (back && Caret>0 && Caret<Text.Length && Close(Text[Caret-1])!='\0' &&
            Close(Text[Caret-1])==Text[Caret] && Context() is null or {Kind:LuaTokenKind.String,Length:2})
        {
            Commit(Caret-1,Caret+1,"",Caret-1,Caret-1);
            return;
        }
        int other=Adjacent(back ? -1 : 1);
        int start=Math.Min(other,Caret);
        Commit(start,Math.Max(other,Caret),"",start,start);
    }

    public void Indent(bool reverse)
    {
        if (Start==End && !reverse) { Replace("    "); return; }
        int first=Line(Start), last=Line(End);
        if (End>Start && Begin(last)==End) last--;
        int a=Anchor,c=Caret;
        var block=new StringBuilder();
        for (int row=first;row<=last;row++)
        {
            int from=Begin(row),to=Limit(row);
            int remove=0;
            if (!reverse) block.Append("    ");
            else if (from<to && Text[from]=='\t') remove=1;
            else while (remove<4 && from+remove<to && Text[from+remove]==' ') remove++;
            int MapPoint(int point,int original) => original<from ? point :
                point+(reverse ? -Math.Min(original-from,remove) : 4);
            a=MapPoint(a,Anchor);
            c=MapPoint(c,Caret);
            block.Append(Text,from+remove,(row==last ? to : Begin(row+1))-from-remove);
        }
        Commit(Begin(first),Limit(last),block.ToString(),a,c);
    }

    public void NewLine()
    {
        string newline=Count>1 ? Text[Limit(0)..Begin(1)] : Environment.NewLine;
        int start=Begin(Line(Start));
        string text=Text.Remove(Start,End-Start);
        int caret=Start;
        int? closing=LuaIndentation.ClosingColumns(text,start);
        if (closing.HasValue)
        {
            int old=0;
            while (start+old<text.Length && text[start+old] is ' ' or '\t') old++;
            text=text.Remove(start,old).Insert(start,new string(' ',closing.Value));
            caret=start+closing.Value+Math.Max(0,caret-start-old);
        }
        string insertion=newline+LuaIndentation.ForNewLine(text,caret);
        int target=caret+insertion.Length;
        if (caret>0 && caret<text.Length && text[caret-1] is '(' or '[' or '{' &&
            Close(text[caret-1])==text[caret] &&
            !LuaSyntax.Parse(text).Any(t=>t.Start<caret && t.End>caret && t.Kind is LuaTokenKind.String or LuaTokenKind.Comment))
            insertion+=newline+new string(' ',LuaIndentation.Columns(text[start..caret]));
        int end=Text.Length-(text.Length-caret);
        Commit(start,end,text[start..caret]+insertion,target,target);
    }
}
