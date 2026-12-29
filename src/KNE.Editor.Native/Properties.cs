// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using KNE.Editing;
using KNE.Editor.UI;
using static KNE.Editor.UI.InspectorKind;

namespace KNE;

internal sealed partial class GraphSession
{
    // Row identity follows the option object. Retaining its UiEditor across
    // reorder also retains the caret and selection when labels are identical.
    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<GraphOption,string> keys=new();
    private readonly PropertyFields properties=new();
    internal string? PropertyError=>properties.Error;
    private int next;
    private string Key(GraphOption answer)=>keys.GetValue(answer,_=>"answer"+next++);
    private int Row(GraphNode node,string key)=>node.Options.FindIndex(option=>Key(option)==key);

    private static readonly string[] Effects=["dim","strike","glitch","hide","scramble"];
    private static readonly string[] Types=["boolean","number","string"];
    private static bool IsChoice(GraphNode n)=>n.Kind is ScriptNodeKind.Choice or ScriptNodeKind.TimedChoice;

    private List<InspectorField> Fields()
    {
        List<InspectorField> fields=[];
        void Label(string key,string name)=>fields.Add(new("caption-"+key,Caption,name));
        void Field(string key,string name,string text,bool multiline=false)
        {
            Label(key,name);
            fields.Add(new(key,InspectorKind.Edit,name,text,Multiline:multiline));
        }
        void List(string key,string name,int index,string[] values)
        {
            Label(key,name);
            fields.Add(new(key,InspectorKind.Select,name,values[Math.Clamp(index,0,values.Length-1)],Options:values,Index:index));
        }
        properties.Begin(fields);
        if (Selected is not {} n) { Label("empty","Выберите блок"); return fields; }
        Label("title",Title(n));
        Narrative(n,properties);
        FlowFields(n,properties);
        EventFields(n,properties);
        if (Recipe(n)) RecipeFields(recipeDraft??n,properties);
        else if (n.Kind==ScriptNodeKind.Random) LogicFields(n,properties);
        if (n.Kind is ScriptNodeKind.RemoveLayerShaders or ScriptNodeKind.RemoveAllShaders) ShaderRemoval(n,properties);
        if (n.Kind==ScriptNodeKind.LuaBlock) LuaFields(n,properties);
        MediaFields(n,properties);
        if (n.Kind==ScriptNodeKind.TextInput) InputFields(n,properties);
        if (n.Kind==ScriptNodeKind.TimedChoice) TimerFields(n,properties);
        properties.Finish();
        if (!IsDialogue(n.Kind) && n.Kind is not (ScriptNodeKind.Animation or ScriptNodeKind.Anchor) && (IsChoice(n) || n.Kind is ScriptNodeKind.Title or ScriptNodeKind.Comment
            or ScriptNodeKind.ConsoleWrite || n.Text.Length>0))
            Field("body",IsChoice(n)?"Текст вопроса":"Текст",n.Text,true);
        if (n.Path.Length>0 && !properties.Edits.ContainsKey("path")) Field("path","Путь",n.Path);
        if (!IsChoice(n)) return fields;
        List("placement","Расположение ответов",n.ChoicePlacement==ChoicePlacement.AboveCenter?0:1,
            ["Чуть выше центра экрана","В диалоговом окне"]);
        List("alignment","Центрирование текста",(int)(n.ChoiceTextAlignment??ChoiceTextAlignment.Left),
            ["Слева","Справа","По центру","По ширине"]);
        for(int i=0;i<n.Options.Count;i++)
        {
            var option=n.Options[i];
            var dest=graph.Nodes.Find(b=>b.Id==option.Target);
            fields.Add(new(Key(option),Answer,"Вариант "+(i+1),option.Text,Index:i,Color:dest==null?0xffffa450:Color(dest),
                Number:preferences.NumberChoiceBadges,Chevron:preferences.ChoiceChevron,
                Expanded:expanded==i,CanRemove:n.Options.Count>ChoiceEdits.Minimum));
            if (expanded!=i) continue;
            fields.Add(new("lock",Toggle,"Блокировать при выполнении условия",(option.Lock!=null).ToString()));
            if (option.Lock is not {} rule) continue;
            Field("variable","Переменная для проверки",rule.Variable);
            bool variable=rule.CompareVariable.Length!=0;
            List("operand","Второй операнд",variable?1:0,["Значение","Переменная"]);
            List("operator","Оператор сравнения",(int)rule.Operator,variable?["==","!="]:["==","!=",">","<",">=","<="]);
            if (variable) Field("compare","Переменная",rule.CompareVariable);
            else
            {
                List("type","Тип значения",Array.IndexOf(Types,rule.ValueType),["Логическое","Число","Строка"]);
                Field("value","Значение",rule.Value);
            }
            List("effect","Вид блокировки",Array.IndexOf(Effects,rule.Effect),
                ["Затемнение","Зачёркивание","Глитч","Скрытие букв","Циклическое превращение"]);
            fields.Add(new("hint-toggle",Toggle,"Показать пояснение при наведении",rule.ShowHint.ToString()));
            if (rule.ShowHint)
            {
                Field("hint","Пояснение",rule.Hint,true);
                List("hint-place","Положение",rule.HintPlacement=="side"?0:1,["Рядом с вариантом","Поверх варианта"]);
            }
        }
        fields.Add(new("answer-add",Button,"Добавить вариант",Disabled:n.Options.Count>=ChoiceEdits.Maximum));
        return fields;
    }

    private void Edit(string key,string value)
    {
        if (Selected is not {} n) return;
        if (properties.Edits.TryGetValue(key,out var write))
        {
            bool typed=Inspector.Fields.Any(f=>f.Key==key && f.Kind==InspectorKind.Edit);
            if (typed)
            {
                if (properties.Error==panel.Status) panel.Status="";
                properties.SetDraft(key,value);
            }
            if (Recipe(n))
            {
                if (key.StartsWith("cell")) Inspector.TableRow=int.Parse(key.AsSpan(4,key.IndexOf('_')-4));
                EditRecipe(()=>write(value),key);
            }
            else Change(()=>write(value),field:typed?key:null);
            return;
        }
        int.TryParse(value,out int index);
        Change(()=>
        {
            switch(key)
            {
                case "body": n.Text=value; break;
                case "path": n.Path=value; break;
                case "placement": n.ChoicePlacement=index==0?ChoicePlacement.AboveCenter:ChoicePlacement.Dialogue; break;
                case "alignment": n.ChoiceTextAlignment=(ChoiceTextAlignment)index; break;
                default:
                    if (key.StartsWith("answer") && Row(n,key) is int i && i>=0)
                        ChoiceEdits.Rename(n.Options[i],value,()=>{});
                    else if (expanded>=0 && expanded<n.Options.Count && n.Options[expanded].Lock is {} rule)
                        n.Options[expanded].Lock=key switch
                        {
                            "variable"=>rule with {Variable=value},
                            "operand"=>rule with {CompareVariable=index==0?"":"other",Operator=ScriptComparison.Equal},
                            "operator"=>rule with {Operator=(ScriptComparison)index},
                            "compare"=>rule with {CompareVariable=value},
                            "type"=>rule with {ValueType=Types[index],Value=index==0?"true":index==1?"0":""},
                            "value"=>rule with {Value=value},
                            "effect"=>rule with {Effect=Effects[index]},
                            "hint"=>rule with {Hint=value},
                            "hint-place"=>rule with {HintPlacement=index==0?"side":"overlay"},
                            _=>rule
                        };
                    break;
            }
        });
    }

    private void Invoke(string key)
    {
        if (key is "undo" or "redo") { History(key=="redo"); return; }
        if (properties.Commands.TryGetValue(key,out var run))
        {
            // Modal commands commit through their own bindings after acceptance.
            // Wrapping them in Change would record a second undo entry.
            if (key is "browseResource" or "browseTexture" or "script" or "externalLua") run();
            else if (Selected is {} node && Recipe(node)) EditRecipe(run,key);
            else Change(run);
            return;
        }
        if (Selected is not {} n || !IsChoice(n)) return;
        if (key.StartsWith("settings/answer") && Row(n,key[9..]) is int i && i>=0)
        {
            expanded=expanded==i?-1:i;
            Inspector.Set(revision,Fields(),key);
        }
        else if (key.StartsWith("remove/answer") && Row(n,key[7..]) is int remove && remove>=0)
        {
            expanded=-1;
            Change(()=>ChoiceEdits.Reorder(n,n.Options,remove,null,()=>{}),true);
        }
        else if (key=="answer-add")
        {
            Change(()=>ChoiceEdits.Add(n.Options,()=>{}));
            Inspector.Focus(Key(n.Options[^1]));
        }
        else if (expanded>=0 && expanded<n.Options.Count)
        {
            var option=n.Options[expanded];
            if (key=="lock") Change(()=>option.Lock=option.Lock==null ? new() : null);
            if (key=="hint-toggle" && option.Lock is {} rule) Change(()=>option.Lock=rule with {ShowHint=!rule.ShowHint});
        }
    }

    private void MoveAnswer(string from,string to)
    {
        if (Selected is not {} n) return;
        int a=Row(n,from),b=Row(n,to);
        if (a<0 || b<0) return;
        expanded=-1;
        properties.Forget("timerDefault");
        Change(()=>ChoiceEdits.Reorder(n,n.Options,a,b,()=>{}),false,from);
    }
}
