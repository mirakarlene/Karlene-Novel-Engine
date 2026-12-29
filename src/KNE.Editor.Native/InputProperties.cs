// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later


using KNE.Editing;

namespace KNE;

internal sealed partial class GraphSession
{
    private static void InputFields(GraphNode node,PropertyFields p)
    {
        var input=node.Input??new();
        void Store(TextInputSettings value)=>PropertyPorts.SetInput(node,value);
        p.Text("inputPrompt","Текст вопроса",input.Prompt,v=>Store(input with {Prompt=v}));
        p.Text("inputPlaceholder","Заполнитель пустого поля",input.Placeholder,v=>Store(input with {Placeholder=v}));
        p.Integer("inputLength","Максимальная длина (1–256)",input.MaximumLength,v=>Store(input with {MaximumLength=v}));
        p.Check("inputPassword","Скрывать ответ символами пароля",input.IsPassword,v=>Store(input with {IsPassword=v}));
        p.Divide("destination");
        p.Text("inputVariable","Сохранить ответ в переменную",input.Variable,v=>Store(input with {Variable=v.Trim()}));
        p.Text("inputArray","Массив для переменной (пусто — сохранить в state)",input.StateArray??"",
            v=>Store(input with {StateArray=string.IsNullOrWhiteSpace(v)?null:v.Trim()}));
        p.Check("inputFocus","Автофокус поля ввода",input.AutoFocus,v=>Store(input with {AutoFocus=v}));
        p.Divide("validation");
        p.Choice("inputValidation","Проверка ответа",(int)input.ValidationMode,
            ["Без проверки","Точное совпадение","Регулярное выражение"],
            v=>Store(input with {ValidationMode=(TextInputValidationMode)v,IgnoreCase=v==1 && input.IgnoreCase}));
        if (input.ValidationMode==TextInputValidationMode.Exact)
        {
            p.Text("inputExpected","Ожидаемый ответ",input.ExpectedValue,v=>Store(input with {ExpectedValue=v}));
            p.Check("inputCase","Игнорировать регистр",input.IgnoreCase,v=>Store(input with {IgnoreCase=v}));
        }
        if (input.ValidationMode==TextInputValidationMode.Regex)
            p.Text("inputPattern","Ожидаемый ответ",input.Pattern,v=>Store(input with {Pattern=v}));
        if (input.ValidationMode!=TextInputValidationMode.None)
            p.Text("inputFailure","Сообщение при ошибке",input.FailureMessage,v=>Store(input with {FailureMessage=v}));
        p.Divide("mask");
        p.Text("inputMask","Маска ввода (опционально)",input.InputMask,v=>Store(input with {InputMask=v}));
        p.Hint("symbols","0 — цифра\nL — латинская буква\nA — латинская буква или цифра\n& — любой символ\n\\ — экранирование следующего символа");
        p.Divide("ports");
        p.Check("inputBranch","Разветвлять по результату проверки",input.BranchOnResult,
            v=>Store(input with {BranchOnResult=v,HasErrorOutput=false,HasCancelOutput=false}));
        p.Check("inputError","Добавить выход «Ошибка»",input.HasErrorOutput,
            v=>Store(input with {HasErrorOutput=v}),input.BranchOnResult);
        p.Check("inputBack","Добавить кнопку «Назад»",input.HasCancelOutput,
            v=>Store(input with {HasCancelOutput=v}),input.BranchOnResult);
        p.Check("inputEscape","Esc не отменяет ввод",input.IgnoreEscape,v=>Store(input with {IgnoreEscape=v}));
        p.Hint("cancel","Без выхода «Отмена» кнопка «Назад» скрыта.");
    }

    private static void TimerFields(GraphNode node,PropertyFields p)
    {
        var timer=node.ChoiceSettings??new();
        void Store(ChoiceSettings value)
        {
            value.Validate(node.Options.Count);
            node.ChoiceSettings=value;
        }
        p.Number("timerSeconds","Время на ответ, секунды (0–3600, не включая 0)",timer.Seconds,
            v=>Store(timer with {Seconds=v}));
        p.Integer("timerDefault","Вариант по умолчанию (номер от 1)",timer.DefaultOption,
            v=>Store(timer with {DefaultOption=v}));
        p.Choice("timerDisplay","Отображение таймера",timer.TimerDisplay=="numeric"?1:0,
            ["Полоса наверху экрана","Числовой таймер"],v=>Store(timer with {TimerDisplay=v==0?"bar":"numeric"}));
        p.Hint("timer","Если вариант по умолчанию заблокирован, движок выберет первый доступный ответ. Таймер приостанавливается вместе с игрой.");
    }
}
