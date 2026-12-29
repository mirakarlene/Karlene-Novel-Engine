// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later


using static KNE.ScriptNodeKind;

namespace KNE;

internal sealed partial class GraphSession
{
    private void MediaFields(GraphNode n,PropertyFields p)
    {
        if (n.Kind is Background or Character or Music or Sound or Voice or IncludeLua or IncludeCs or ScriptNodeKind.Script or CallVisualLua)
        {
            p.Text("path",n.Kind==CallVisualLua?"Путь к модулю .vlua от корня проекта":"Путь от корня проекта",
                n.Path,v=>n.Path=v.Trim());
            p.Button("browseResource","Выбрать ресурс…",()=>panel.Command?.Invoke("graph.resource",n.Id));
            if (n.Kind==ScriptNodeKind.Script)
                p.Button("script","Создать / редактировать скрипт…",()=>panel.Command?.Invoke("graph.script",n.Id));
        }
        if (n.Kind==Character)
            p.Options("position","Позиция",n.Position,["left","center","right"],v=>n.Position=v);
        if (n.Kind is Music or AudioChannel)
            p.Check("audioLoop","Повторять аудио",n.Loop,v=>n.Loop=v);

        if (n.Kind is MoveBackground or MoveCharacter or Animation or Shake or Flash or ScriptNodeKind.Camera)
            p.Bounded("duration","Длительность, секунды",n.Duration,0,n.Kind is Shake or Flash?60:3600,v=>n.Duration=v);
        if (n.Kind is MoveBackground or MoveCharacter or ScriptNodeKind.Camera)
        {
            p.Bounded("offsetX","Смещение X",n.OffsetX,-100000,100000,v=>n.OffsetX=v);
            p.Bounded("offsetY","Смещение Y",n.OffsetY,-100000,100000,v=>n.OffsetY=v);
        }
        if (n.Kind is Animation or Shake)
            p.Bounded("amount","Сила эффекта",n.Amount,0,n.Kind==Shake?500:360,v=>n.Amount=v);
        if (n.Kind==ScriptNodeKind.Camera)
            p.Bounded("amount","Масштаб камеры (1 = 100%)",n.Amount,.05,20,v=>n.Amount=v);
        if (n.Kind is AudioChannel or MasterVolume)
            p.Bounded("amount","Громкость от 0 до 1",n.Amount,0,1,v=>n.Amount=v);
        if (n.Kind is Music or Sound or StopSound or AudioChannel)
            p.Options("audioChannel","Аудиоканал",n.Channel,["music","sfx","voice","ambient"],v=>n.Channel=v);
        if (n.Kind==Animation)
        {
            p.Options("animationTarget","Объект",n.Target,["sprite","background"],v=>n.Target=v);
            p.Options("animation","Анимация",n.Text,["pulse","rotate","fade_in","fade_out","none"],v=>n.Text=v);
        }
        if (n.Kind==Flash)
            p.Text("flashColor","Цвет вспышки (#RRGGBB / #AARRGGBB)",n.Value,v=>n.Value=v);
        if (n.Kind==ShowScreen)
        {
            p.Text("path","Название экрана (пусто — скрыть)",n.Path,v=>n.Path=v.Trim());
            p.Bounded("screenOpacity","Прозрачность экрана (0–1)",n.Opacity,0,1,v=>n.Opacity=v);
            p.Options("screenLayer","Слой",n.ScreenLayer,["main","overlay"],v=>n.ScreenLayer=v);
        }
        if (n.Kind is ConfigureDialogue or ConfigureButton) StyleFields(n,p);
    }

    private void StyleFields(GraphNode n,PropertyFields p)
    {
        string target=n.Kind==ConfigureDialogue?"dialogue":n.UiTarget;
        // A missing style is shorthand for the target defaults. Do not write
        // them into a document just because the user opened the inspector.
        var s=n.Ui??GameplayStyleData.DefaultsFor(GameplayStyleData.SupportsTarget(target)?target:"save");
        if (n.Kind==ConfigureButton)
            p.Options("uiTarget","Кнопка (choice — варианты выбора)",target,
                GameplayStyleData.ConfigurableButtons.ToArray(),v=>{n.UiTarget=v; n.Ui=s;});
        p.Number("uiX","X от выбранного края",s.X,v=>n.Ui=s with {X=v});
        p.Number("uiY","Y от выбранного края",s.Y,v=>n.Ui=s with {Y=v});
        p.Number("uiWidth","Ширина",s.Width,v=>n.Ui=s with {Width=v});
        p.Number("uiHeight","Высота",s.Height,v=>n.Ui=s with {Height=v});
        p.Number("uiFontSize","Размер шрифта",s.FontSize,v=>n.Ui=s with {FontSize=v});
        p.Number("uiOpacity","Прозрачность (0–1)",s.Opacity,v=>n.Ui=s with {Opacity=v});
        p.Number("uiRadius","Скругление углов",s.CornerRadius,v=>n.Ui=s with {CornerRadius=v});
        p.Number("uiLeft","Отступ слева",s.PaddingLeft,v=>n.Ui=s with {PaddingLeft=v});
        p.Number("uiTop","Отступ сверху",s.PaddingTop,v=>n.Ui=s with {PaddingTop=v});
        p.Number("uiRight","Отступ справа",s.PaddingRight,v=>n.Ui=s with {PaddingRight=v});
        p.Number("uiBottom","Отступ снизу",s.PaddingBottom,v=>n.Ui=s with {PaddingBottom=v});
        p.Text("uiFont","Семейство шрифта",s.FontFamily,v=>n.Ui=s with {FontFamily=v.Trim()});
        p.Text("uiTextColor","Цвет текста",s.TextColor,v=>n.Ui=s with {TextColor=v.Trim()});
        p.Text("uiBackground","Цвет фона",s.BackgroundColor,v=>n.Ui=s with {BackgroundColor=v.Trim()});
        p.Text("uiTexture","Текстура (пусто — оформление движка)",s.Texture??"",
            v=>n.Ui=s with {Texture=string.IsNullOrWhiteSpace(v)?null:v.Trim()});
        p.Button("browseTexture","Загрузить текстуру…",()=>panel.Command?.Invoke("graph.resource",n.Id));
        p.Options("uiWeight","Насыщенность шрифта",s.FontWeight,
            ["Thin","ExtraLight","Light","Normal","Medium","SemiBold","Bold","ExtraBold","Black"],v=>n.Ui=s with {FontWeight=v});
        p.Options("uiHorizontal","Расположение по горизонтали",s.HorizontalAlignment,
            ["left","center","right"],v=>n.Ui=s with {HorizontalAlignment=v});
        p.Options("uiVertical","Расположение по вертикали",s.VerticalAlignment,
            ["top","center","bottom"],v=>n.Ui=s with {VerticalAlignment=v});
        p.Options("uiAlignment","Выравнивание текста",s.TextAlignment,
            ["left","center","right","justify"],v=>n.Ui=s with {TextAlignment=v});
    }
}
