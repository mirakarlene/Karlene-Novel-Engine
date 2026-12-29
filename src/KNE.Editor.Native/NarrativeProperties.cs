// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later


using KNE.Editor.UI;
using static KNE.ScriptNodeKind;

namespace KNE;

internal sealed partial class GraphSession
{
    private static bool IsDialogue(ScriptNodeKind kind)=>kind is Dialogue or AutoDialogue or ReverseDialogue or EffectDialogue;

    private void Narrative(GraphNode n,PropertyFields p)
    {
        if (IsDialogue(n.Kind))
        {
            p.Text("speaker","Говорящий (пусто — спикер по умолчанию / рассказчик)",n.Speaker,
                v=>{n.Speaker=v; n.SpeakerId="";});
            p.Hint("reference",n.SpeakerId.Length==0
                ?"Пустое поле использует спикера по умолчанию, если он установлен. Кнопка «Рассказчик» явно отключает спикера для этой реплики."
                :"Профиль: "+n.SpeakerId+". Правка имени переключит на ручной ввод.");
            p.Button("chooseSpeaker","Выбрать персонажа…",()=>panel.Command?.Invoke("graph.characters",n.Id));
            p.Button("narrator","Рассказчик / мысль",()=>{n.Speaker=n.SpeakerId=""; n.Narration=true; properties.Forget("speaker");});
            p.Text("body","Текст / вопрос",n.Text,v=>n.Text=v,true);
            if (n.Kind==ReverseDialogue)
            {
                p.Check("reverseStart","Раскрывать текст с конца",!n.RevealFromStart,v=>n.RevealFromStart=!v);
                p.Check("reverseWords","Инвертировать порядок слов",n.ReverseWords,v=>n.ReverseWords=v);
                p.Check("reverseLetters","Инвертировать порядок букв",n.ReverseLetters,v=>n.ReverseLetters=v);
            }
            p.Check("narration","Игнорировать спикера",n.Narration,v=>n.Narration=v);
            p.Text("speakerColor","Переназначить цвет",n.SpeakerColorOverride??"",v=>n.SpeakerColorOverride=v.Trim()==""?null:v.Trim());
            p.Button("speakerPalette","Палитра…",()=>panel.OpenColor(n.SpeakerColorOverride,color=>
            {
                if (Selected!=n) return;
                properties.SetDraft("speakerColor",color);
                Change(()=>n.SpeakerColorOverride=color,field:"speakerColor");
            }));
        }
        if (n.Kind is RegisterCharacter or UpdateCharacter)
        {
            var c=n.Character??new();
            p.Text("profileId","ID (латиница, без пробелов)",c.Id,v=>n.Character=c with {Id=v.Trim()});
            p.Text("profileName","Отображаемое имя",c.Name,v=>n.Character=c with {Name=v});
            p.Text("profileColor","Цвет имени",c.NameColor,v=>n.Character=c with {NameColor=v});
            string[] align=["left","center","right","justify"];
            p.Choice("profileAlign","Выравнивание текста по умолчанию",Array.IndexOf(align,c.TextAlignment),align,
                v=>n.Character=c with {TextAlignment=align[v]});
            p.Text("profileFont","Семейство шрифта",c.FontFamily,v=>n.Character=c with {FontFamily=v});
            p.Number("profileSize","Размер шрифта",c.FontSize,v=>n.Character=c with {FontSize=v});
        }
        if (n.Kind==SetSpeaker)
            p.Text("defaultSpeaker","ID зарегистрированного персонажа",n.SpeakerId,v=>n.SpeakerId=v.Trim());
        if (n.Kind is SetSpeaker or UpdateCharacter)
            p.Button("chooseSpeaker","Выбрать профиль персонажа…",()=>panel.Command?.Invoke("graph.characters",n.Id));
        if (n.Kind is TextPause or ClearText or AutoDialogue)
            p.Number("duration",n.Kind==AutoDialogue?"Через сколько секунд продолжить":"Длительность, секунды",n.Duration,v=>n.Duration=v);
        if (n.Kind is TextPause or AutoDialogue)
            p.Check("skippable","Разрешить пропуск ожидания по клику",n.Skippable,v=>n.Skippable=v);
        if (n.Kind==ClearText)
            p.Check("animated","Анимация стирания (выключено — мгновенно)",n.Animated,v=>n.Animated=v);
        if (n.Kind==EffectDialogue)
        {
            var effect=n.TextEffect??new();
            string[] kinds=["shake", "wave", "sway", "bounce", "float", "explode", "pulse", "spin", "squash", "glitch", "blur", "dissolve", "scramble", "rainbow", "color_cycle", "drip"];
            p.Choice("effectKind","Эффект всего текста",Array.IndexOf(kinds,effect.Kind),
                ["Дрожание · Shake", "Волна · Wave", "Покачивание · Sway", "Прыжки · Bounce", "Плавание · Float", "Взрыв · Explode", "Пульсация · Pulse", "Кручение · Spin", "Сжатие / растяжение · Squash", "Глитч · Glitch", "Размытие · Blur", "Растворение · Dissolve", "Печать хаосом · Scramble", "Радуга · Rainbow", "Пульсация цвета · Color Cycle", "Растекание · Drip"],i=>n.TextEffect=effect with {Kind=kinds[i]});
            p.Number("effectSpeed","Скорость эффекта (больше 0, до 100)",effect.Speed,v=>n.TextEffect=effect with {Speed=v});
            p.Check("effectLoop","Повторять эффект циклично",effect.Loop,v=>n.TextEffect=effect with {Loop=v});
            p.Text("effectStart","Первый цвет (пульсация цвета)",effect.Color1,v=>n.TextEffect=effect with {Color1=v});
            p.Text("effectEnd","Второй цвет (пульсация цвета)",effect.Color2,v=>n.TextEffect=effect with {Color2=v});
        }
    }

    internal void PickCharacter(string id,(CharacterData Data,string Origin)[] profiles)
    {
        if (Selected is not {} n || n.Id!=id) return;
        panel.OpenCharacters(profiles.Select(e=>e.Data.Name+" ("+e.Data.Id+") · "+e.Origin).ToArray(),
            Array.FindIndex(profiles,e=>e.Data.Id==(n.Character?.Id??n.SpeakerId)),index=>
            {
                if (Selected!=n || panel.Graph!=this) return;
                var profile=profiles[index].Data;
                Change(()=>
                {
                    if (n.Kind==UpdateCharacter) n.Character=profile;
                    else
                    {
                        properties.Forget(n.Kind==SetSpeaker?"defaultSpeaker":"speaker");
                        n.SpeakerId=profile.Id;
                        n.Speaker=n.Kind==SetSpeaker?"":profile.Name;
                        n.Narration=false;
                    }
                },n.Kind==UpdateCharacter);
            });
    }
}

internal sealed partial class Workspace
{
    private void Characters(string id)
    {
        if (session.ActiveDocument is not { Graph:{} graph } doc) return;
        var root=Root;
        var path=PathSafety.ResolveRelative(root,doc.Path);
        var sources=Sources();
        // Prefer live tabs, starting with the active document. Broken drafts in
        // unrelated files must not make every other character unavailable.
        var entries=Run("Поиск профилей в блок-схемах проекта…",token=>
        {
            var result=new Dictionary<string,(CharacterData Data,string Origin)>(StringComparer.Ordinal);
            var files=ProjectLoader.EnumerateFiles(root,token).Files
                .Where(f=>f.EndsWith(".knegraph",StringComparison.OrdinalIgnoreCase)).Prepend(path);
            foreach (var file in files.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                token.ThrowIfCancellationRequested();
                try
                {
                    PathSafety.EnsureInside(root,file);
                    if (new FileInfo(file).Length>8_000_000) continue;
                    var source=sources.GetValueOrDefault(file)??File.ReadAllText(file);
                    var origin=file==path?"текущая схема":Path.GetRelativePath(root,file).Replace('\\','/');
                    foreach (var n in GraphDocument.Parse(source).Nodes)
                        if (n.Kind==ScriptNodeKind.RegisterCharacter && n.Character is {} c)
                            result.TryAdd(c.Id,(c,origin));
                }
                catch(Exception e) when (e is IOException or ArgumentException or InvalidDataException or UnauthorizedAccessException) { }
            }
            return Task.FromResult(result.Values.OrderBy(e=>e.Data.Name,StringComparer.CurrentCultureIgnoreCase)
                .ThenBy(e=>e.Data.Id,StringComparer.Ordinal).ToArray());
        });
        graph.PickCharacter(id,entries);
    }
}
