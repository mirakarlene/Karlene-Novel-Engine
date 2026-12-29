// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later


using KNE.Editor.UI;
using static KNE.ScriptNodeKind;

namespace KNE;

internal sealed partial class GraphSession
{
    private void LogicFields(GraphNode n,PropertyFields p)
    {
        var s=n.Logic??new LogicSettings { List=n.Kind==ScriptNodeKind.Random?"":"inventory" };
        void Text(string key,string label,string current,Action<string> assign,bool multi=false)=>
            p.Text(key,label,current,v=>{ assign(v); n.Logic=s; },multi);
        void Choose(string key,string label,string current,string[] options,Action<string> assign)=>
            p.Options(key,label,current,options,v=>{ assign(v); n.Logic=s; });
        void Operand(string prefix,string label,LogicOperand value,Action<LogicOperand> assign)
        {
            Choose(prefix+"KindInput",label+" · тип",value.Kind,["string","number","boolean","variable","list","null"],
                v=>assign(value with {Kind=v}));
            Text(prefix+"ValueInput","Литерал / имя переменной или массива",value.Value,v=>assign(value with {Value=v}));
        }
        bool list = n.Kind >= CreateList && n.Kind <= ListRandom || n.Kind == ScriptNodeKind.Random;
        if (list) Text("LogicListInput", n.Kind == ScriptNodeKind.Random ? "Список (пусто — числовой диапазон)" : "Имя массива", s.List, text => s.List = text.Trim());
        if (n.Kind is ListMerge or ListCopy) Text("LogicOtherListInput", n.Kind == ListCopy ? "Куда скопировать" : "Какой массив добавить", s.OtherList, text => s.OtherList = text.Trim());
        if (n.Kind == CreateList) Text("LogicInitialValuesInput", "Начальные значения (JSON-массив)", s.InitialValues, text => s.InitialValues = text, multi: true);
        if (n.Kind is ListGet or ListSet or ListInsert or ListRemoveAt) Operand("LogicIndex", "Индекс (с 0)", s.Index, value => s.Index = value);
        if (n.Kind is ListAdd or ListRemove or ListSet or ListInsert or ListContains or ListIndexOf or StringConcat or StringLength or StringContains or StringReplace or StringUpper or StringLower or ConvertType or CopyVariable)
            Operand("LogicA", n.Kind == CopyVariable ? "Исходная переменная (тип: variable)" : "Значение A", s.A, value => s.A = value);
        if (n.Kind is StringConcat or StringContains or StringReplace) Operand("LogicB", n.Kind == StringReplace ? "Что заменить" : "Значение B", s.B, value => s.B = value);
        if (n.Kind == StringReplace) Operand("LogicC", "На что заменить", s.C, value => s.C = value);
        if (n.Kind == ConvertType) Choose("LogicConversionInput", "Преобразовать в", s.Conversion, ["number", "string", "boolean"], value => s.Conversion = value);
        if (n.Kind==CompoundCondition)
        {
            // Navigate by child indices, never by display text or record equality.
            // Two identical comparisons may belong to different branches.
            var group=s.Condition;
            foreach (int i in groupPath) group=group.Children[i];
            if (groupPath.Count>0)
                p.Button("parentGroup","Назад",()=>
                {
                    nextField="group"+groupPath[^1];
                    groupPath.RemoveAt(groupPath.Count-1);
                });
            p.Choice("groupType","Тип условия",Array.IndexOf(Operators,group.Operator),Operators,i=>
            {
                group.Operator=Operators[i];
                if (group.Operator!="compare" && group.Children.Count==0) group.Children.Add(new());
                if (group.Operator=="not" && group.Children.Count>1)
                    group.Children=[new() {Operator="and",Children=group.Children}];
                n.Logic=s;
            },caption:false);
            if (group.Operator=="compare")
            {
                Operand("ConditionA","A",group.A,v=>group.A=v);
                Choose("comparison","Сравнение",group.Comparison,["==","~=","<",">","<=",">="],v=>group.Comparison=v);
                Operand("ConditionB","B",group.B,v=>group.B=v);
            }
            else
            {
                for (int i=0;i<group.Children.Count;i++)
                {
                    int index=i;
                    var child=group.Children[i];
                    string label=child.Operator=="compare"?$"{child.A.Value} {child.Comparison} {child.B.Value}":child.Operator;
                    p.Button("group"+i,$"Условие {i+1} · {label}",()=>
                    {
                        groupPath.Add(index);
                        nextField="groupType";
                    });
                    if (group.Operator!="not")
                        p.Button("deleteGroup"+i,"Удалить условие",()=>
                        {
                            group.Children.RemoveAt(index);
                            n.Logic=s;
                            nextField=group.Children.Count==0?"addGroup":"group"+Math.Min(index,group.Children.Count-1);
                        });
                }
                if (group.Operator!="not")
                    p.Button("addGroup","+ Условие / группа",()=>
                    {
                        nextField="group"+group.Children.Count;
                        group.Children.Add(new());
                        n.Logic=s;
                    },enabled:groupPath.Count<24);
            }
        }
        else if (n.Kind is ListLength or ListGet or ListContains or ListIndexOf or ListIsEmpty or ListExists or ListRandom or StringConcat or StringLength or StringContains or StringReplace or StringUpper or StringLower or ConvertType or CopyVariable or ResetVariable)
            p.Text("logicResult",n.Kind==ResetVariable?"Переменная для сброса":"Записать в state",n.Variable,v=>n.Variable=v.Trim());
    }

    private static readonly string[] Operators=["compare","and","or","not"];
}
