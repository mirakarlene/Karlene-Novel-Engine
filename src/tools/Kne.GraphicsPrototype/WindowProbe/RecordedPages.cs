// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Text.Json;
using KNE;
using KNE.Graphics.Abstractions;
using KNE.Rendering;
using KNE.UI.Adapter;
using Kne.GraphicsPrototype.Adapter;
using SkiaSharp;
using SDL;
using static SDL.SDL3;
using static SDL.SDL_EventType;
using Lidara.UI.Core;

namespace Kne.GraphicsPrototype.WindowProbe;

internal static unsafe partial class SceneProbe
{
    // Reproduce the input from Kne.UiReference/Capture.cs.txt without using
    // the expected pictures or control rectangles to build the candidate.
    // The local preview has already closed. The player must remain usable.
    private static void AuditPages(string source, string destination, SurfaceHost host, SceneSession stream,
        SceneTypography typography, SceneResources resources, SceneTheme theme, Dictionary<string,PageItem[]> screens,
        long revision)
    {
        Directory.CreateDirectory(destination);
        RecoveryWindow Window() => (RecoveryWindow)host.Active!;
        using var dialogue = new LidaraDialogue(() => host.Dialogue,focusFirst:false);
        // Footer targets only exist when the host actually handles them.
        int requested = -1;
        dialogue.FooterInvoked += index => requested=index;
        using var page = new LidaraPage(typography.Engine,theme.Font,"ru",() => Window().Last);
        var original = new StorySnapshot("dialogue","Лея","Ты слышишь дождь? Á {b}Ветер{/b} — שלום",[]) { PresentationId=1 };
        var options = new StorySnapshot("choice","","Куда пойти?",["","К реке","В лес"])
        {
            PresentationId=2, ChoiceTimer=new(10,10,"numeric"), ChoicePlacement=ChoicePlacement.AboveCenter,
            ChoiceOptions=[new("",true),new("К реке",false),new("В лес",true)]
        };
        var field = new StorySnapshot("input","","Имя",[])
        {
            PresentationId=5, Input=new(){ Prompt="Имя",Placeholder="Введите имя" },HasBackgroundTasks=true
        };
        var sample = new RuntimeSnapshot(new("Новелла с пробелами",1280,720,"#FF201134"),
            StorySnapshot.Empty,SceneSnapshot.Empty);
        theme = theme with { Backdrop=null,Height=240,Margin=28,Padding=24,FontSize=24 };
        var report = new List<string> { "size,action,control,maxDip,inside,interactiveHit" };
        foreach (int size in new[]{1280,640})
        {
            string root = Path.Combine(source,size.ToString());
            long generation = host.BeginPlayback(typography.Engine,dialogue:dialogue);
            var events = File.ReadLines(Path.Combine(root,"events.jsonl")).Take(16)
                .Select(s=>JsonSerializer.Deserialize<JsonElement>(s)).ToArray();
            CheckProbe(events.Length == 16,"missing player references");
            for (int i=0;i<events.Length;i++)
            {
                Pump();
                var row = events[i];
                var action = row.GetProperty("action").GetString()!;
                var story = action switch
                {
                    "menu" => StorySnapshot.Empty,
                    "dialogue" or "pause" or "settings" or "slots" or "history" or "confirm" => original,
                    "choice" or "locked" => options,
                    "tick" => options with { ChoiceTimer=new(10,8,"numeric") },
                    "selected" => new("dialogue","","Выбор принят",[]) { PresentationId=4 },
                    "edit" or "background" or "escape" => field,
                    "submit" => new("dialogue","","Ответ принят",[]) { PresentationId=6 },
                    "inline" => options with { PresentationId=7,ChoicePlacement=ChoicePlacement.Dialogue },
                    _ => throw new InvalidDataException(action)
                };
                var key = action switch
                {
                    "menu"=>"main_menu", "slots"=>"saves", "confirm"=>"confirmation",
                    "settings" or "pause" or "history"=>action, _=>null
                };
                var current = resources;
                if (key != null)
                {
                    var items = key == "confirmation" ? GamePages.Confirmation("Подтверждение","Продолжить?","Да","Нет") :
                        screens[key].Select(item=>item switch
                        {
                            { SourceId:"title" } when key=="main_menu" => item with { Text=sample.Window.Title },
                            { Type:"save_name" } => item with { Text="slot-1" },
                            { Action:"load_slot" or "delete_slot" } => item with { Enabled=false },
                            { Type:"slider" } => item with { Value=item.Action=="text_speed" ? 0 : .8 },
                            { Type:"history_list" } => item with { Journal=[new(1,"Лея","Ты слышишь дождь?",false),new(2,"","Да",true)] },
                            _ => item
                        }).ToArray();
                    var focus = key switch { "main_menu"=>"start","pause"=>"resume","history"=>"back","confirmation"=>"no",_=>null };
                    current = resources with { Modal=page.Build(key,items,theme,focus),HideDialogue=key!="confirmation" };
                }
                var shot = sample with { Story=story };
                CheckProbe(stream.ConfirmAsync(generation,i+1,new("ru",1280,720),_=>Task.FromResult(shot))
                    .GetAwaiter().GetResult()!=null,"reference publication");
                var pixels = row.GetProperty("pixels").Deserialize<int[]>()!;
                if (Window().Last!.Width != pixels[0] || Window().Last!.Height != pixels[1])
                    CheckProbe(host.Resize(++revision,Window().Resize(pixels[0],pixels[1]),theme,current),"reference resize");
                else CheckProbe(host.Paint(theme,current),"reference frame");
                if (action=="edit")
                {
                    CheckProbe(dialogue.Insert(host.Dialogue!.Value,"Мира") && host.Paint(theme,current),"reference input");
                    foreach (var (keyPress,shift) in new[]{ (UiKey.Left,false),(UiKey.Left,false),(UiKey.Left,false),(UiKey.Right,true),(UiKey.Right,true) })
                        CheckProbe(dialogue.Key(host.Dialogue!.Value,keyPress,shift)==null,"unexpected command");
                    CheckProbe(host.Paint(theme,current),"selection repaint");
                }

                if (story==field) CheckProbe(dialogue.Selection==(1,3),"selection "+dialogue.Selection);

                // WPF captured at 96 DPI, rounded the bitmap UP, and laid out
                // against the fractional client DIP extent. Preserve both sizes.
                var dip = row.GetProperty("clientDip").Deserialize<double[]>()!;
                double scale = Math.Min(dip[0]/1280,dip[1]/720);
                var p = new Projection((dip[0]-1280*scale)/2,(dip[1]-720*scale)/2,scale,scale);
                var view = key == null ? dialogue.Frame!.Value : page.Frame;
                foreach (var control in row.GetProperty("controls").EnumerateArray())
                {
                    var name = control.GetProperty("key").GetString()!;
                    string? id = name switch
                    {
                        "ScreenCanvas"=>"page","PlayerAnswer"=>"field","DialogueText"=>"body",
                        "ConfirmationYes"=>"yes","ConfirmationNo"=>"no","DialoguePanel"=>"panel",
                        "PauseButton"=>"footer-5",
                        "StartButton" or "ResumeButton" or "HistoryBackButton" => screens[key!]
                            .Single(t=>t.Action==(name=="StartButton"?"start":name=="ResumeButton"?"resume":"back")).Id,
                        "HistoryEntries" or "SaveSlotsList" => screens[key!].Single(t=>t.Type.EndsWith("_list")).Id,
                        _ when name.StartsWith("answer-",StringComparison.Ordinal) => name,
                        _ => null
                    };
                    if (name=="TextBlock")
                    {
                        var timer = Window().Last!.Commands.Single(c=>c.Layer=="choice-timer" && c.Paint is Text);
                        CheckProbe(((Text)timer.Paint).Value==control.GetProperty("text").GetString(),"countdown");
                        continue;
                    }
                    // The inner WPF stack has no independent Lidara hit target.
                    // Check each option against the enclosing dialogue instead.
                    if (name=="ChoicePanel")
                    {
                        var panel = view.Nodes.Single(n=>n.Key=="panel").Visible;
                        var rows = view.Nodes.Where(n=>n.Key.StartsWith("answer-") && n.Semantics.Role=="button").ToArray();
                        CheckProbe(rows.Length==3 && rows.All(n=>!n.Visible.IsEmpty && n.Visible.Intersect(panel)==n.Visible),"inline answers");
                        continue;
                    }
                    if (id==null) throw new InvalidDataException("Unmapped WPF control: "+name);
                    var node = view.Nodes.Single(n=>n.Key==id);
                    var box = p.Pixels(UiDrawing.RectOf(node.Visible));
                    var r = control.GetProperty("rect").Deserialize<double[]>()!;
                    double delta = new[]{Math.Abs(box.X-r[0]),Math.Abs(box.Y-r[1]),Math.Abs(box.Width-r[2]),Math.Abs(box.Height-r[3])}.Max();
                    var center = p.Logical(r[0]+r[2]/2,r[1]+r[3]/2);
                    bool inside = center.X>=node.Visible.X && center.Y>=node.Visible.Y &&
                        center.X<node.Visible.X+node.Visible.Width && center.Y<node.Visible.Y+node.Visible.Height;
                    bool? hit = null;
                    if (control.GetProperty("role").GetString() is "Button" or "Edit")
                    {
                        hit = view.Hit(center.X,center.Y)?.Key == id;
                        CheckProbe(hit == control.GetProperty("centerHit").GetBoolean(),"WPF hit test: "+name);
                    }
                    report.Add(FormattableString.Invariant($"{size},{action},{name},{delta:F4},{inside},{hit}"));
                    CheckProbe(inside,"missed WPF center: "+name);
                }
                var frame = Window().Last!;
                Window().Present(frame with { Projection=p });
                using var png = SKBitmap.Decode(Path.Combine(root,row.GetProperty("image").GetString()!));
                using var reference = png.Copy(SKColorType.Bgra8888);
                var candidate = new byte[png.Width*png.Height*4];
                for (int y=0;y<png.Height;y++)
                    Array.Copy(Window().Pixels!,y*frame.Width*4,candidate,y*png.Width*4,png.Width*4);
                string label = $"{size}-{action}";
                CompareUi(destination,label,reference.Bytes,candidate,png.Width,png.Height,png.Width);
                WritePng(destination,label,candidate,png.Width,png.Height);
                Window().Present(frame);
                if (action == "inline")
                {
                    // Preserve the 32 WPF comparisons above. These extra captures
                    // exercise real glyph heights and the submitted projection.
                    var footer = view.Nodes.Single(n => n.Key == "footer-5").Bounds;
                    var scroll = view.Nodes.Single(n => n.Key == "scroll").Visible;
                    var at = host.Dialogue!.Value;
                    var box = at.Projection.Pixels(UiDrawing.RectOf(scroll));
                    SDL_Event wheel = default;
                    wheel.wheel = new() { type=SDL_EVENT_MOUSE_WHEEL, windowID=Window().Handle.Id,
                        mouse_x=(float)box.X+8, mouse_y=(float)box.Y+8, y=-4 };
                    CheckProbe(SDL_PushEvent(&wheel), "enqueue wheel");
                    bool moved = false;
                    SdlVideo.Pump(e =>
                    {
                        if (e.windowID != Window().Handle.Id || e.y == 0) return;
                        int steps = (int)Math.CopySign(Math.Ceiling(Math.Abs(e.y)), -e.y);
                        if (e.direction == SDL_MouseWheelDirection.SDL_MOUSEWHEEL_FLIPPED) steps = -steps;
                        moved |= dialogue.Scroll(at, e.mouse_x, e.mouse_y, steps);
                    });
                    CheckProbe(moved && host.Paint(theme,current),"wheel");
                    var updated = dialogue.Frame!.Value;
                    var last = updated.Nodes.Single(n => n.Key == "answer-3");
                    CheckProbe(Math.Abs(last.Visible.Height-last.Bounds.Height)<.001 &&
                        updated.Nodes.Single(n => n.Key == "footer-5").Bounds == footer,"inline scroll clip");
                    Window().Present(Window().Last! with { Projection=p });
                    for (int y=0;y<png.Height;y++)
                        Array.Copy(Window().Pixels!,y*frame.Width*4,candidate,y*png.Width*4,png.Width*4);
                    WritePng(destination,label+"-wheel",candidate,png.Width,png.Height);
                }
            }
        }
        CheckProbe(requested == -1,"unexpected action while inspecting hit targets");
        File.WriteAllLines(Path.Combine(destination,"controls.csv"),report);
    }
}
