// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later


using System.Globalization;
using KNE.Editing;
using static KNE.ScriptNodeKind;

namespace KNE;

internal sealed partial class GraphSession
{
    private static void FlowFields(GraphNode n,PropertyFields p)
    {
        if (n.Kind==Initialization)
            p.Integer("priority","Приоритет загрузки (−10000…10000)",n.InitPriority,v=>n.InitPriority=v);
        if (n.Kind==SetDialogueSpeed)
            p.Number("speed","Символов в секунду (0 — мгновенно)",n.Amount,v=>
                n.Amount=v==Math.Truncate(v) && v is >=0 and <=CommandDefaults.MaximumDialogueSpeed?v:throw new InvalidDataException(CommandDefaults.DialogueSpeedError));
        if (n.Kind==SetHistorySize)
            p.Number("historySize","Количество записей (0 — отключить)",n.Amount,v=>n.Amount=DialogueJournalRules.ValidateLimit(v));
        if (n.Kind==End)
        {
            p.Choice("endAction","После конца сцены",(int)n.EndAction,
                ["Завершить ветку / вернуться","Главное меню","Специальный экран","Закрыть игру"],i=>n.EndAction=(ScriptEndAction)i);
            p.Text("path","Название специального экрана (для выбранного действия)",n.Path,v=>n.Path=v);
        }
        if (n.Kind is GotoScene or CallScene or ConditionalGoto)
        {
            p.Text("path","Имя функции",n.Path,v=>n.Path=v.Trim());
            p.Hint("transfer",n.Kind switch
            {
                ConditionalGoto=>"Истинно — перейти в указанную функцию; ложно — продолжить со следующего блока.",
                CallScene=>"call — вызвать функцию, затем продолжить со следующего блока этой ветки.",
                _=>"goto — перейти в функцию навсегда. Продолжение этой ветки не выполняется."
            });
        }
        if (n.Kind==ForEach) p.Text("path","Имя коллекции в state",n.Path,v=>n.Path=v.Trim());
        if (n.Kind is RandomBranch or Switch or ScriptNodeKind.Parallel or Async) Branches(n,p);
        bool test=n.Kind is Condition or ConditionalGoto or While or WaitCondition or Branching or CompareVariables;
        if (test || n.Kind is SetVariable or Switch or ForEach or TryCatch or SetFlag or CheckFlag or ScriptNodeKind.Random or Async or Join)
        {
            p.Text("stateKey",n.Kind switch
            {
                Async=>"Сохранить ID веток в state",Join=>"Переменная с ID веток",
                ForEach=>"Переменная для элемента",TryCatch=>"Переменная для текста ошибки",
                Branching or CompareVariables=>"Первая переменная state",_=>"Переменная state"
            },n.Variable,v=>n.Variable=n.Kind is Branching or CompareVariables?VariableName(v):v.Trim());
        }
        if (test)
            p.Choice("comparison","Сравнение",(int)n.Comparison,Enum.GetNames<ScriptComparison>(),v=>n.Comparison=(ScriptComparison)v);
        if (n.Kind==CompareVariables)
            p.Text("otherKey","Вторая переменная state",n.CompareVariable,v=>n.CompareVariable=VariableName(v));
        else
        {
            if (test || n.Kind is SetVariable or CheckFlag or SetFlag)
                p.Text("literal","Значение"+(n.Kind==Branching?" для сравнения":""),n.Value,v=>n.Value=v);
            if (test || n.Kind is SetVariable or Switch)
                p.Choice("literalType","Тип значения",(int)n.ValueKind,Enum.GetNames<ScriptValueKind>(),v=>n.ValueKind=(ScriptValueKind)v);
        }
        if (n.Kind==ForEach)
            p.Text("iterationKey","Переменная для ключа / индекса",n.IterationKey,v=>n.IterationKey=v);
        if (n.Kind is ScriptNodeKind.Timer or Pause or WaitCondition)
            p.Number("duration",n.Kind==WaitCondition?"Таймаут ожидания, секунды":"Длительность, секунды",n.Duration,v=>n.Duration=v);
        if (n.Kind==ScriptNodeKind.Random)
        {
            p.Number("minimum","От A (включительно)",n.Minimum,v=>n.Minimum=v);
            p.Number("maximum","До B (включительно)",n.Maximum,v=>n.Maximum=v);
        }
        if (n.Kind is While or ForEach or Switch or TryCatch or ScriptNodeKind.Parallel or Async)
            p.Hint("branchEnd","Внутреннюю ветку подключите к выходу «Далее» блока или завершите через «Конец → Завершить ветку / вернуться». Циклы задаются блоком, обратную связь рисовать не нужно.");
    }

    private static string VariableName(string text)
    {
        string name=text.Trim();
        if (name.Length>80 || !LuaSource.IsIdentifier(name))
            throw new InvalidDataException("Имя переменной: латиница, цифры и _, без цифры в начале и ключевых слов Lua.");
        return name;
    }

    private static void Branches(GraphNode node,PropertyFields p)
    {
        p.Text("branches",node.Kind switch
        {
            RandomBranch=>"Названия случайных веток — по одному на строку",
            Switch=>"Значения case — по одному на строку",_=>"Названия веток — по одному на строку"
        },string.Join('\n',node.Options.Select(o=>o.Text)),text=>
        {
            var names=text.Replace("\r","").TrimEnd('\n').Split('\n');
            bool resized=node.Options.Count!=names.Length;
            PropertyPorts.SetBranches(node,names);
            // Weights follow the branch by index. New branches start at 1.
            if (resized) p.Forget("weights");
        },true);
        if (node.Kind!=RandomBranch) return;
        p.Text("weights","Веса веток — по одному на строку, в порядке названий",
            string.Join('\n',node.Options.Select(o=>o.Weight.ToString("R",CultureInfo.InvariantCulture))),text=>
            {
                var values=text.Replace("\r","").TrimEnd('\n').Split('\n');
                if (values.Length!=node.Options.Count)
                    throw new InvalidDataException("Число весов должно совпадать с числом случайных веток.");
                for (int i=0;i<values.Length;i++)
                {
                    if (!double.TryParse(values[i],NumberStyles.Float,CultureInfo.InvariantCulture,out double weight) ||
                        !double.IsFinite(weight) || weight<0)
                        throw new InvalidDataException("Вес ветки: конечное число от 0, с точкой в дробной части.");
                    node.Options[i].Weight=weight;
                }
            },true);
        p.Hint("ratio","Веса относительные. Например, 60 и 40 дают те же вероятности, что 3 и 2. Нужен хотя бы один положительный вес.");
    }
}
