// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later


using System.Globalization;
using KNE.Editor.UI;
using static KNE.ScriptNodeKind;

namespace KNE;

internal sealed partial class GraphSession
{
    private GraphNode? recipeDraft;
    private readonly List<int> groupPath=[];
    private string? nextField;
    private FormulaTemplate[] templates=[];
    private static bool Recipe(GraphNode n)=>CommandCatalog.IsCalculation(n.Kind) || CommandCatalog.IsLogic(n.Kind)
        || SystemCommands.All.ContainsKey(n.Kind) || ShaderCommands.IsShader(n.Kind);

    private void ResetRecipe()
    {
        luaSlice=null;
        recipeDraft=null;
        groupPath.Clear();
        templates=[];
        nextField=null;
    }

    // Some changes span several fields, e.g. switching an empty string
    // operand to a number, then typing its value. Keep the invalid operands
    // together outside the graph until the entire command validates.
    private void EditRecipe(Action edit,string key)
    {
        if (Selected is not {} target) return;
        var candidate=recipeDraft??target;
        if (properties.Error==panel.Status) panel.Status="";
        try
        {
            edit();
            target.Logic=candidate.Logic;
            target.Calculation=candidate.Calculation;
            target.Variable=candidate.Variable;
            target.SystemArguments=candidate.SystemArguments;
            // Keep connections made while a Float range was being edited.
            if (candidate.Shader is {} settings && target.Shader is {} live && candidate!=target)
            {
                settings.Inputs=live.Inputs;
                target.Shader=settings;
                target.Path=candidate.Path;
            }
            if (target.Kind==ShowVideo && SystemCommands.CanSkipVideo(target.SystemArguments))
                _=VideoSkipShortcut.Parse(SystemCommands.VideoKey(target.SystemArguments));
            string source=graph.Serialize();
            if (source!=Source)
            {
                history.Remember(Source);
                Source=source;
            }
            recipeDraft=null;
            properties.Forget("recipe");
        }
        catch (Exception ex) when (ex is InvalidDataException or ArgumentException or InvalidOperationException)
        {
            recipeDraft=candidate;
            graph=GraphDocument.Parse(Source);
            panel.Status=ex.Message;
            // Unparsed shader values and weights have no typed representation.
            // Their raw text must still block saving after another field changes.
            properties.Reject(ex is FormatWeightException or FormatShaderException?key:"recipe",ex.Message);
        }
        var focus=nextField;
        nextField=null;
        Rebuild(focus:focus);
    }

    private sealed class FormatWeightException() : ArgumentException("Вес должен быть конечным неотрицательным числом.");

    private void RecipeFields(GraphNode n,PropertyFields p)
    {
        if (SystemCommands.All.ContainsKey(n.Kind)) { SystemFields(n,p); return; }
        if (ShaderCommands.IsShader(n.Kind)) { ShaderFields(n,p); return; }
        if (CommandCatalog.IsLogic(n.Kind)) { LogicFields(n,p); return; }
        var s=n.Calculation??new();
        p.Text("result","Записать результат в state",n.Variable,v=>n.Variable=v.Trim());
        void Operand(string key,string label,string value,Func<CalculationSettings,string,CalculationSettings> update)=>
            p.Text(key,label,value,v=>n.Calculation=update(s,v));
        void Choose(string key,string label,string value,string[] options,Func<CalculationSettings,string,CalculationSettings> update)=>
            p.Options(key,label,value,options,v=>n.Calculation=update(s,v));
        if (n.Kind is not (Constant or WeightedRandom or Formula))
            Operand("CalculationAInput", n.Kind == Trigonometry ? "A · угол в радианах" : "A · число или выражение", s.A, (current, v) => current with { A = v });
        if (n.Kind is ScriptNodeKind.Arithmetic or Modulo or Pow or Clamp or Lerp or Remap)
            Operand("CalculationBInput", n.Kind is Clamp or Remap ? "B · исходный минимум" : "B · число или выражение", s.B, (current, v) => current with { B = v });
        if (n.Kind is Clamp or Remap)
            Operand("CalculationCInput", "C · исходный максимум", s.C, (current, v) => current with { C = v });
        if (n.Kind == Remap)
            Operand("CalculationDInput", "D · новый минимум", s.D, (current, v) => current with { D = v });
        if (n.Kind is Lerp or Remap)
            Operand("CalculationTInput", n.Kind == Lerp ? "t · смешивание от 0 до 1" : "Новый максимум", s.T, (current, v) => current with { T = v });
        if (n.Kind == ScriptNodeKind.Arithmetic) Choose("CalculationOperatorInput", "Операция", s.Operator, ["+", "-", "*", "/"], (current, v) => current with { Operator = v });
        if (n.Kind == Trigonometry) Choose("CalculationFunctionInput", "Функция", s.Function, ["sin", "cos", "tan"], (current, v) => current with { Function = v });
        if (n.Kind == Constant) Choose("CalculationConstantInput", "Константа: π / τ / e / φ / π/2 / √2", s.Constant, CalculationCompiler.Constants.ToArray(), (current, v) => current with { Constant = v });
        if (n.Kind is WeightedRandom or Formula) Table(n,s,p);
        p.Hint("math","Выражения: числа, переменные state, + − * / % ^, скобки, pi и функции sqrt, sin, clamp, lerp и другие. Подробности — в HTML-справке.");
    }

    private void Table(GraphNode n,CalculationSettings s,PropertyFields p)
    {
        bool formula=n.Kind==Formula;
        if (formula) p.Text("formulaName","Название формулы",s.FormulaName,v=>n.Calculation=s with {FormulaName=v.Trim()});
        p.Hint("table",formula?"Шаги по порядку · последний — результат":"Значения и относительные веса (точка — разделитель)");
        string a=formula?"Имя":"Значение", b=formula?"Выражение":"Вес";
        p.Heading(0,a);
        p.Heading(1,b);
        int count=formula?s.Steps.Count:s.Weights.Count;
        for (int i=0;i<count;i++)
        {
            int row=i;
            p.Cell(i,0,a,formula?s.Steps[i].Name:s.Weights[i].Value,v=>
            {
                if (formula) s.Steps[row]=s.Steps[row] with {Name=v.Trim()};
                else s.Weights[row]=s.Weights[row] with {Value=v};
                n.Calculation=s;
            });
            p.Cell(i,1,b,formula?s.Steps[i].Expression:s.Weights[i].Weight.ToString("R",CultureInfo.InvariantCulture),v=>
            {
                if (formula) s.Steps[row]=s.Steps[row] with {Expression=v};
                else
                {
                    if (!double.TryParse(v,NumberStyles.Float,CultureInfo.InvariantCulture,out double weight) ||
                        !double.IsFinite(weight) || weight<0) throw new FormatWeightException();
                    s.Weights[row]=s.Weights[row] with {Weight=weight};
                }
                n.Calculation=s;
            });
        }
        p.Button("addRow","+ Строка",()=>
        {
            if (formula)
            {
                var name="step"+(count+1);
                while (s.Steps.Any(step=>step.Name==name)) name+="_";
                s.Steps.Add(new(name));
            }
            else s.Weights.Add(new("0",1));
            n.Calculation=s;
            nextField=$"cell{count}_0";
        },0,count<(formula?64:100));
        p.Button("removeRow","− Строка",()=>
        {
            int row=Inspector.TableRow;
            if ((uint)row>=count) return;
            p.RemoveRow(row,count);
            if (formula) s.Steps.RemoveAt(row);
            else s.Weights.RemoveAt(row);
            n.Calculation=s;
            nextField=count==1?"addRow":$"cell{Math.Min(row,count-2)}_0";
        },1,count>0);
        if (!formula) return;
        p.Button("copyFormula","Скопировать формулу",()=>panel.Command?.Invoke("formula.copy",n.Id));
        p.Button("pasteFormula","Вставить формулу",()=>panel.Command?.Invoke("formula.paste",n.Id));
        p.Button("findFormula","Найти формулы в проекте",()=>panel.Command?.Invoke("formula.find",n.Id));
        p.Choice("templates","Формулы проекта",-1,templates.Select(t=>t.Label).ToArray(),
            i=>ReplaceFormula(n,templates[i].Settings),caption:false);
    }

    private void ReplaceFormula(GraphNode n,CalculationSettings settings)
    {
        var copy=FormulaLibrary.Decode(FormulaLibrary.Encode(settings));
        _=CalculationCompiler.Compile(Formula,copy,n.Variable);
        properties.Reset();
        n.Calculation=copy;
        nextField="formulaName";
    }
}
