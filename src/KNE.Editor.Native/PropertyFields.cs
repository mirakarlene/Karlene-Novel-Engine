// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later


using System.Globalization;
using KNE.Editor.UI;

namespace KNE;

// Bind only the currently visible fields. Rebuilding this table on selection
// and Undo prevents a callback from writing into a superseded graph object.
internal sealed class PropertyFields
{
    internal readonly Dictionary<string,Action<string>> Edits=[];
    internal readonly Dictionary<string,Action> Commands=[];
    private List<InspectorField> fields=[];
    private readonly Dictionary<string,string> raw=[];
    private readonly Dictionary<string,string> errors=[];
    internal string? Error=>errors.Values.FirstOrDefault();

    internal void Begin(List<InspectorField> list)
    {
        fields=list;
        Edits.Clear();
        Commands.Clear();
    }

    internal void Reset()
    {
        raw.Clear();
        errors.Clear();
    }

    internal void Forget(string key)
    {
        raw.Remove(key);
        errors.Remove(key);
    }

    internal void Finish()
    {
        foreach (var key in raw.Keys.Where(key=>!Edits.ContainsKey(key)).ToArray())
        {
            raw.Remove(key);
            errors.Remove(key);
        }
    }

    internal void SetDraft(string key,string text)
    {
        raw[key]=text;
        errors.Remove(key);
    }

    internal void Reject(string key,string message)=>errors[key]=message;

    internal void Hint(string key,string text)=>fields.Add(new("caption-"+key,InspectorKind.Caption,text));
    internal void Divide(string key)=>fields.Add(new(key,InspectorKind.Divider,""));

    internal void Text(string key,string name,string text,Action<string> write,bool multi=false)
    {
        Hint(key,name);
        // Keep partial numbers, RGB strings, masks and regular expressions
        // editable. Only a valid revision may be saved or sent to the player.
        fields.Add(new(key,InspectorKind.Edit,name,raw.GetValueOrDefault(key,text),Multiline:multi));
        Edits.Add(key,write);
    }

    internal void Code(string key,string name,string text,Action<string> write)
    {
        Text(key,name,text,write,true);
        fields[^1]=fields[^1] with {Code=true};
    }

    internal void Operand(string key,string name,string text,Action<string> write,string[] choices)
    {
        fields.Add(new(key,InspectorKind.Edit,name,raw.GetValueOrDefault(key,text),
            Options:choices,Index:Array.IndexOf(choices,text)));
        Edits.Add(key,write);
    }

    internal void Number(string key,string name,double value,Action<double> write) =>
        Text(key,name,value.ToString("R",CultureInfo.InvariantCulture),text=>
        {
            if (!double.TryParse(text,NumberStyles.Float,CultureInfo.InvariantCulture,out double x) || !double.IsFinite(x))
                throw new InvalidDataException(name+" — укажите число с точкой.");
            write(x);
        });

    internal void Integer(string key,string name,int value,Action<int> write) =>
        Text(key,name,value.ToString(CultureInfo.InvariantCulture),text=>
        {
            if (!int.TryParse(text,NumberStyles.Integer,CultureInfo.InvariantCulture,out int x))
                throw new InvalidDataException(name+" — укажите целое число.");
            write(x);
        });

    internal void Bounded(string key,string name,double value,double min,double max,Action<double> write) =>
        Number(key,name,value,v=>
        {
            if (v<min || v>max)
                throw new InvalidDataException(FormattableString.Invariant($"{name} — допустимо от {min} до {max}."));
            write(v);
        });

    internal void Options(string key,string name,string value,string[] options,Action<string> write)
    {
        // Old graphs can contain a retired option (next, stretch, ...).
        // Keep its actual label until the user deliberately chooses a replacement.
        int index=Array.IndexOf(options,value);
        Hint(key,name);
        fields.Add(new(key,InspectorKind.Select,name,value,Index:index,Options:options));
        Edits.Add(key,s=>write(options[int.Parse(s,CultureInfo.InvariantCulture)]));
    }

    internal void Choice(string key,string name,int index,string[] labels,Action<int> write,bool caption=true)
    {
        if (caption) Hint(key,name);
        fields.Add(new(key,InspectorKind.Select,name,(uint)index<labels.Length?labels[index]:"",Disabled:labels.Length==0,Index:index,Options:labels));
        Edits.Add(key,s=>write(int.Parse(s,CultureInfo.InvariantCulture)));
    }

    internal void Check(string key,string name,bool value,Action<bool> write,bool enabled=true)
    {
        fields.Add(new(key,InspectorKind.Toggle,name,value.ToString(),Disabled:!enabled));
        if (enabled) Commands.Add(key,()=>write(!value));
    }

    internal void Button(string key,string name,Action invoke,int column=-1,bool enabled=true)
    {
        fields.Add(new(key,InspectorKind.Button,name,Disabled:!enabled,Column:column));
        if (enabled) Commands.Add(key,invoke);
    }

    internal void Heading(int column,string name)=>
        fields.Add(new("heading"+column,InspectorKind.Caption,name,Column:column));

    internal void Cell(int row,int column,string name,string text,Action<string> write)
    {
        string key=$"cell{row}_{column}";
        fields.Add(new(key,InspectorKind.Edit,name+" · "+(row+1),raw.GetValueOrDefault(key,text),Column:column));
        Edits.Add(key,write);
    }

    internal void RemoveRow(int index,int total)
    {
        for (int i=index;i<total;i++)
            for (int c=0;c<2;c++)
            {
                string key=$"cell{i}_{c}",next=$"cell{i+1}_{c}";
                Forget(key);
                if (raw.TryGetValue(next,out var v)) raw[key]=v;
                if (errors.TryGetValue(next,out var error)) errors[key]=error;
            }
    }
}
