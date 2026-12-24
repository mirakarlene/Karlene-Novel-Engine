// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Text.Json;
using KNE;
using KNE.Graphics.Abstractions;
using KNE.Rendering;
using KNE.UI.Adapter;
using Kne.GraphicsPrototype.Adapter;

namespace Kne.GraphicsPrototype.WindowProbe;

internal static unsafe partial class SceneProbe
{
    // One command pipe drives the real worker and an independent editor VM.
    // Replaying the same inputs must not touch the pipe, disk or worker.
    private static void RunControls(TextWriter protocol,string mode,string shaders,string folder,
        Dictionary<Asset,Pixels> assets,SceneResources resources,SceneTheme theme,SceneTypography typography)
    {
        CheckEffects(typography);
        var route = mode switch { "vk" => OutputMode.Vulkan, "gl" => OutputMode.OpenGL, _ => OutputMode.Auto };
        var log = new AllocationLog();
        var faults = new Queue<string>();
        var stream = new SceneSession();
        var local = new SceneSession();
        SurfaceHost Open(SceneSession session,int width,int height)
        {
            if (mode == "reserve") faults.Enqueue("Vulkan/borrow");
            var buffer = new CaptureBuffer();
            var host = new SurfaceHost(session,route,(api,ct) => new RecoveryWindow(api,
                new(ct,faults,api,log,buffer,true),typography,shaders,assets,width,height,controls:false));
            try { host.Open([]); return host; }
            catch { host.Dispose(); throw; }
        }

        using var previews = new SlotPreviewRequests<Pixels>();
        using var player = Open(stream,1898,1024);
        using var preview = Open(local,938,664);
        using var ui = new LidaraDialogue(() => player.Dialogue);
        using var other = new LidaraDialogue(() => preview.Dialogue);
        int? requested = null;
        ui.FooterInvoked += index => requested = index;
        using var page = new LidaraPage(typography.Engine,theme.Font,"ru",() => player.CanInteract ? Window(player).Last : null);
        protocol.WriteLine("ready");
        string Read() => Console.ReadLine() ?? throw new EndOfStreamException();
        var layouts = JsonSerializer.Deserialize<Dictionary<string,PageItem[]>>(Read())!;
        static RecoveryWindow Window(SurfaceHost client) => (RecoveryWindow)client.Active!;
        using var scripted = new LidaraPage(typography.Engine,theme.Font,"ru",() => null);
        layouts.Add("confirmation",GamePages.Confirmation("Подтвердите выход","Выйти из игры?","Да","Нет"));
        layouts.Add("permission",GamePages.Confirmation("Разрешение игрока","Разрешить чтение буфера обмена?","Да","Нет"));
        using var overlay = new LidaraPage(typography.Engine,theme.Font,"ru",() => null);
        int permissionStep = -1;
        string? failure = null;
        var tape = new List<(string Request,RuntimeSnapshot Game,RuntimeSnapshot Preview)>();
        var frames = new List<string>();
        var actions = new List<string>();
        var idle = new RuntimeSnapshot(new("KNE",1280,720,"#21162F"),StorySnapshot.Empty,SceneSnapshot.Empty);
        JsonElement listing = default;
        long resize = 0;
        var original = theme;
        var captures = new List<string>();
        for (int pass = 0; pass < 2; pass++)
        {
            var area = new PresentationArea("ru",1280,720);
            theme = original;
            void BindSettings() => resources = resources with
            {
                Screens = resources.Screens.SetItem("settings",
                    scripted.Build("settings",layouts["settings"],theme,modal:false,resources:resources))
            };
            BindSettings();
            bool slotExists = false;
            PageSlot[] rows = [];
            byte[]? screenshot = null, firstMenu = null;
            var preferences = new Dictionary<string,double> { ["music_volume"]=.8,["sound_volume"]=.8,["text_speed"]=0 };
            bool live = pass == 0;
            int cursor = 0, number = 0;
            long generation = 0, scene = 0, version = 0;
            void Begin()
            {
                previews.Reset();
                generation = player.BeginPlayback(typography.Engine,dialogue:ui);
                scene = preview.BeginPlayback(typography.Engine,dialogue:other);
                version = 0;
            }
            void Record(string point, SurfaceHost target)
            {
                Pump();
                var window = Window(target);
                var frame = window.Last!;
                string signature = point + Signature(frame);
                if (live)
                {
                    frames.Add(signature);
                    captures.Add(point);
                    WritePng(folder,point,window.Pixels!,frame.Width,frame.Height);
                }
                else
                {
                    CheckProbe(frames[number] == signature,"command replay " + point);
                    using var png = SkiaSharp.SKBitmap.Decode(Path.Combine(folder,point+".png"));
                    using var bgra = png.Copy(SkiaSharp.SKColorType.Bgra8888);
                    try { RequirePixels(bgra.Bytes,window.Pixels!); }
                    catch (InvalidDataException ex)
                    {
                        WritePng(folder,point+"-repeat",window.Pixels!,frame.Width,frame.Height);
                        throw new InvalidDataException("Pixel replay " + point,ex);
                    }
                }
                number++;
            }
            void Paint(string name)
            {
                CheckProbe(player.Paint(theme,resources),"paint " + name);
                // A pointer over the player must not wake the idle draft.
                Record(name,player);
                if (name is not ("hint" or "resumed" or "from-history"))
                {
                    CheckProbe(preview.Paint(theme,resources),"preview " + name);
                    Record(name+"-small",preview);
                }
                if (stream.Current!.Snapshot.Visuals.OverlayScreen == "settings")
                {
                    var layers = Window(player).Last!.Commands.Select(c => c.Layer).ToList();
                    var layer = stream.Current.Snapshot.Visuals.ScreenLayer;
                    int screen = layers.IndexOf(layer + ":settings"), line = layers.IndexOf("dialogue");
                    CheckProbe(screen >= 0 && line >= 0 && (screen < line) == (layer == "main"),"screen order");
                }
            }
            void Banner(string key,PageItem[] items,bool blocks)
            {
                var controls = overlay.Build(key,items,theme,modal:blocks);
                var view = blocks ? resources with { Modal=controls } : resources with { Overlay=controls };
                CheckProbe(player.Paint(theme,view) && (blocks || player.Dialogue != null),"overlay " + key);
                Record(key,player);
            }
            void Footer(int index)
            {
                requested = null;
                var frame = player.Dialogue!.Value;
                var node = ui.Frame!.Value.Nodes.Single(n => n.Key == $"footer-{index}");
                var box = frame.Projection.Pixels(UiDrawing.RectOf(node.Visible));
                var x = box.X + box.Width/2;
                var y = box.Y + box.Height/2;
                CheckProbe(ui.Press(frame,x,y) && ui.ReleaseCommand(frame,x,y) == null &&
                    requested == index && ui.ReleaseCommand(frame,x,y) == null,"footer " + index);
            }
            string Page(string key,string action,string point)
            {
                var state = stream.Current!.Snapshot;
                var items = layouts[key].Select(item => item.Type switch
                {
                    "history_list" when key == "history" => item with { Journal=state.DialogueJournal?.Entries ?? [] },
                    "save_list" => item with { Slots = rows },
                    "slider" => item with { Value=preferences[item.Action] },
                    "button" when item.Action is "load_slot" or "delete_slot" => item with { Enabled = slotExists },
                    "save_name" => item with { Text = "" },
                    _ => item
                }).ToArray();
                var focus = key switch
                {
                    "main_menu" => "start", "pause" => "resume", "saves" => "save_slot",
                    "confirmation" or "permission" => "no", "error" => "exit", _ => "back"
                };
                // The initial idle frame already contains the window fill.
                // Add it once after Clear, never twice on fractional edges.
                uint? background = key == "main_menu" && stream.Current.ReturnToMenu
                    ? SceneBuilder.Color(idle.Window.Background) : null;
                if (point == "opening")
                {
                    var start = items.Single(i => i.Action == "start");
                    foreach (var (phase,name) in new[] { (0d,"enter"),(.5,"mid") })
                    {
                        var sample = page.Build(key,items,theme,focus,elapsed:TimeSpan.FromSeconds(phase*start.Motion!.Duration),
                            resources:resources,backdrop:background);
                        CheckProbe(player.Paint(theme,resources with { Modal=sample }),"menu motion");
                        var pose = Window(player).Last!;
                        page.Accept(pose,sample);
                        var nodeAtTime = page.Frame.Nodes.Single(n => n.Key == start.Id);
                        CheckProbe(Math.Abs(nodeAtTime.Visible.X-start.X-start.Motion.MotionX*(1-phase)) < .001,"menu offset");
                        Record(name,player);
                    }
                }
                var commands = page.Build(key,items,theme,focus,resources:resources,backdrop:background);
                var independent = preview.Dialogue;
                bool replacesDialogue = key is "pause" or "settings" or "history" or "saves";
                var modal = resources with { Modal = commands, HideDialogue = replacesDialogue };
                CheckProbe(player.Paint(theme,modal) && player.Dialogue == null,"modal lease");
                if (replacesDialogue)
                    CheckProbe(Window(player).Last!.Commands.All(c => c.Layer != "dialogue"),"hidden HUD");
                Record(point,player);
                if (point == "returned") RequirePixels(firstMenu!,Window(player).Pixels!);
                if (point == "opening") firstMenu = Window(player).Pixels!.ToArray();
                if (point is "opening" or "pause" or "settings" or "cancel-exit" or "history" or "load" or "permission" or "error")
                {
                    // A replay at a new extent retains just the overlay. Neither the old
                    // projection nor the underlying dialogue may handle this click.
                    var previous = Window(player).Last!;
                    if (point == "permission")
                    {
                        page.Accept(previous,commands);
                        CheckProbe(!player.Resize(++resize,default,theme,modal) && !player.CanInteract &&
                            page.Key(previous,Lidara.UI.Core.UiKey.Enter)==null,"hidden permission");
                        commands = page.Build(key,items,theme,focus,resources:resources);
                        modal = modal with { Modal=commands };
                    }
                    CheckProbe(player.Resize(++resize,Window(player).Resize(938,664),theme,modal),"shrink page");
                    CheckProbe(player.Dialogue == null && page.Click(previous,640,360) == null,"old page");
                    Record(point+"-small",player);
                    CheckProbe(player.Resize(++resize,Window(player).Resize(1898,1024),theme,modal),"restore page");
                }
                var frame = Window(player).Last!;
                page.Accept(frame,commands);
                if (key == "error")
                    CheckProbe(frame.Commands.Any(c => c.Layer == "shell:error" &&
                        c.Paint is Text { Value: "ui-77-stop" }),"missing error detail");
                CheckProbe(preview.Dialogue == independent,"modal leaked into preview");
                if (point == "history")
                {
                    var history = items.Single(i => i.Type == "history_list");
                    var r = frame.Projection.Pixels(new(history.X,history.Y,history.Width,history.Height));
                    int last = page.FirstRow;
                    CheckProbe(last > 1 && page.Scroll(frame,r.X+20,r.Y+20,-2) &&
                        page.FirstRow == last-2,"journal scroll");
                    return Page(key,action,"scrolled");
                }
                if (point == "empty-slot")
                {
                    var editor = items.Single(i => i.Type == "save_name");
                    var r = frame.Projection.Pixels(new(editor.X,editor.Y,editor.Width,editor.Height));
                    page.Click(frame,r.X+20,r.Y+20);
                    CheckProbe(page.EditSlot(frame,"Переход"),"slot input");
                    return Page(key,action,"save");
                }
                if (point == "select-slot")
                {
                    var entry = page.Frame.Nodes.Single(n => n.Key.EndsWith("/0",StringComparison.Ordinal));
                    var r = frame.Projection.Pixels(UiDrawing.RectOf(entry.Visible));
                    CheckProbe(page.Click(frame,r.X+20,r.Y+20) == "slot:Переход","select saved slot");
                    return Page(key,action,"load");
                }
                var target = items.Single(i => i.Action == action);
                var node = page.Frame.Nodes.Single(n => n.Key == target.Id);
                var bounds = frame.Projection.Pixels(UiDrawing.RectOf(node.Visible));
                var x = bounds.X + bounds.Width/2;
                var y = bounds.Y + bounds.Height/2;
                CheckProbe(page.Focus == page.Frame.Nodes.Single(n => n.Key == items.Single(i => i.Action == focus).Id).Id && page.Click(frame,-1,-1) == null,"modal focus " + action);
                string clicked = page.Click(frame,x,y) ?? throw new InvalidOperationException("Click " + action);
                CheckProbe(clicked == action && page.Click(frame,x,y) == null,"modal command " + action);
                if (target.Type == "slider")
                {
                    CheckProbe(Math.Abs(page.SliderValue-.5)<.001,"slider position");
                    preferences[action] = page.SliderValue;
                }
                return clicked;
            }
            void Turn(string request,string point)
            {
                if (request is "load_slot" or "rollback" or "start") Begin();
                version++;
                var current = stream.ConfirmAsync(generation,version,area,_ =>
                {
                    if (live)
                    {
                        protocol.WriteLine(request);
                        if (request is "load_slot" or "save_slot") protocol.WriteLine(page.SlotName);
                        if (request == "save_slot") protocol.WriteLine(Convert.ToBase64String(screenshot!));
                        var reply = JsonSerializer.Deserialize<JsonElement>(Read());
                        if (reply.TryGetProperty("permission",out var prompt))
                        {
                            CheckProbe(prompt.GetString() == "clipboard_read" && permissionStep < 0,"permission scope");
                            permissionStep = cursor;
                            CheckProbe(Page("permission","no","permission") == "no","permission denial");
                            protocol.WriteLine("deny");
                            reply = JsonSerializer.Deserialize<JsonElement>(Read());
                        }
                        if (request == "save_slot") listing = reply.GetProperty("listing");
                        tape.Add((request,reply.GetProperty("player").Deserialize<RuntimeSnapshot>()!,
                            reply.GetProperty("preview").Deserialize<RuntimeSnapshot>()!));
                        actions.Add(request.StartsWith("submit ",StringComparison.Ordinal) ? "submit" : request);
                    }
                    else if (cursor == permissionStep) Page("permission","no","permission");
                    CheckProbe(tape[cursor].Request == request,"input divergence " + point);
                    return Task.FromResult(tape[cursor].Game);
                }).GetAwaiter().GetResult()!.Value;
                if (point is "next" or "again" or "after-load")
                    CheckProbe(current.Effects.HasFlag(PresentationEffects.SyncAudio) &&
                        current.State.Snapshot.Visuals.AudioChannels.Any(c =>
                            c.Channel == "music" && c.Loop && c.Path == "silent.wav"),"music after restore");
                if (current.State.ReturnToMenu)
                    CheckProbe(current.Effects == PresentationEffects.Clear,"clear playing channels");
                var retry = stream.ConfirmAsync(generation,version,area,_ => throw new InvalidOperationException("Repeated turn"))
                    .GetAwaiter().GetResult()!.Value;
                CheckProbe(retry.Effects == PresentationEffects.None && ReferenceEquals(retry.State,current.State),"effects");
                local.ConfirmAsync(scene,version,area,_ => Task.FromResult(tape[cursor].Preview)).GetAwaiter().GetResult();
                if (request == "save_slot")
                {
                    var name = listing.GetProperty("Slot").GetString()!;
                    var key = new Asset("slot-preview",resources.Revision,resources.Project);
                    if (live)
                    {
                        var bytes = listing.GetProperty("thumbnail").GetBytesFromBase64();
                        var read = previews.Start(name,_ => Task.FromResult<Pixels?>(DecodeSlot(bytes)));
                        read.GetAwaiter().GetResult();
                        assets.Add(key,previews.Take(name,read) ?? throw new InvalidDataException("Stale thumbnail"));
                        Window(player).UpdateImages(assets);
                    }
                    rows = [new(name,listing.GetProperty("Preview").GetString()!,
                        listing.GetProperty("Damaged").GetBoolean(),key)];
                    resources = resources with { Images=resources.Images.SetItem(key.Id,new(key.Id,320,180)) };
                    slotExists = true;
                }
                var canRewind = current.State.Snapshot.Story.Text == "Вторая реплика";
                if (theme.Footer[0].Enabled != canRewind || theme.Footer[4].Enabled != slotExists)
                    theme = theme with { Footer = theme.Footer.SetItem(0,theme.Footer[0] with { Enabled = canRewind })
                        .SetItem(4,theme.Footer[4] with { Enabled = slotExists }) };
                cursor++;
                if (!current.State.ReturnToMenu) Paint(point);
            }
            string Submit()
            {
                var a = ui.Submit(player.Dialogue!.Value)!;
                var b = other.Submit(preview.Dialogue!.Value);
                CheckProbe(a != null && a == b && ui.Submit(player.Dialogue.Value) == null,"submit once");
                return "submit " + JsonSerializer.Serialize(a!.Text);
            }
            void Type(string value) => CheckProbe(ui.Insert(player.Dialogue!.Value,value) &&
                other.Insert(preview.Dialogue!.Value,value),"focused input");

            Begin();
            stream.ConfirmAsync(generation,++version,area,_ => Task.FromResult(idle)).GetAwaiter().GetResult();
            Banner("splash",GamePages.Loading("Подождите, идёт загрузка"),true);
            Turn(Page("main_menu","start","opening"),"rich");
            CheckProbe(stream.Current!.Snapshot.Story.TextEffect?.Kind == "wave" &&
                stream.Current.Snapshot.Visuals.UiConfigurations.Any(c => c.Target == "dialogue"),"rich snapshot");
            player.Elapsed = preview.Elapsed = TimeSpan.FromSeconds(.125);
            Paint("wave");

            (double X,double Y) Cluster(string word)
            {
                var frame = Window(player).Last!;
                var draw = frame.Commands.Single(c => c.Paint is Text t && t.Value.Contains(word,StringComparison.Ordinal));
                var label = (Text)draw.Paint;
                var hit = typography.Engine.Measure(draw.Bounds,label).Clusters.First(c =>
                    c.Start == label.Value.IndexOf(word,StringComparison.Ordinal));
                var box = frame.Projection.Pixels(hit.Bounds with
                    { X=draw.Bounds.X+hit.Bounds.X, Y=draw.Bounds.Y+hit.Bounds.Y });
                return (box.X+box.Width/2,box.Y+box.Height/2);
            }
            var (sx,sy) = Cluster("секрет");
            var spoiler = player.TargetAt(sx,sy);
            CheckProbe(spoiler?.Spoiler == "dark" && ui.HoverInline(player.Dialogue!.Value,spoiler,sx,sy),"spoiler");
            CheckProbe(player.Paint(theme,resources),"hover");
            Record("reveal",player);
            var (hx,hy) = Cluster("помощь");
            var tooltip = player.TargetAt(hx,hy);
            CheckProbe(tooltip?.Tooltip == "Совет" && ui.HoverInline(player.Dialogue!.Value,tooltip,hx,hy),"tooltip");
            CheckProbe(player.Paint(theme,resources),"hover");
            Record("tooltip",player);
            var (lx,ly) = Cluster("ссылка");
            CheckProbe(player.TargetAt(lx,ly)?.Link == "https://example.org/","link intent");
            Turn("advance","line");
            Banner("diagnostics",GamePages.Diagnostics($"Сцена · {stream.Current!.Snapshot.Story.Kind}\n" +
                $"Кадр · {stream.Current.Version}\nЯзык · {stream.Current.Area.Language}"),false);
            Turn("advance","choice");
            var options = stream.Current!.Answers;
            CheckProbe(options.Length == 3 && options[0].Option.Text == "" && !options[1].Option.IsEnabled &&
                options[1].Option.Hint == "Нужен ключ","locked choice");
            var blocked = player.Dialogue!.Value;
            var locked = blocked.Projection.Pixels(UiDrawing.RectOf(ui.Frame!.Value.Nodes.Single(n => n.Key == "answer-2").Visible));
            CheckProbe(ui.Hover(blocked,locked.X+10,locked.Y+10),"hover locked choice");
            Paint("hint");
            var withHint = player.Dialogue!.Value;
            CheckProbe(ui.Frame!.Value.Nodes.Any(n => n.Key == "hint") &&
                !ui.Press(withHint,locked.X+10,locked.Y+10),"disabled answer");
            Turn("tick 2","timer");
            CheckProbe(stream.Current.Snapshot.Story.ChoiceTimer!.RemainingSeconds == 8,"timer");
            var choice = ClickAnswer(player,ui,3);
            CheckProbe(choice == ClickAnswer(preview,other,3),"preview selection");
            Turn($"choose {choice.Option}","field");
            Type("x1");
            Turn(Submit(),"invalid");
            CheckProbe(stream.Current.Snapshot.Story.InputFeedback == "Проверьте код" &&
                ui.Submit(player.Dialogue!.Value,escape:true) == null,"validation and Esc");
            Type("2345");
            Paint("masked");
            CheckProbe(!Signature(Window(player).Last!).Contains("12-34",StringComparison.Ordinal),"password");
            Turn(Submit(),"typing");
            CheckProbe(stream.Current.Snapshot.Story.VisiblePrefix == 0,"initial reveal");
            Turn("tick 0.1","first-letter");
            CheckProbe(stream.Current.Snapshot.Story.VisiblePrefix == 1,"reveal tick");
            Turn("advance","fast-forward");
            CheckProbe(stream.Current.Snapshot.Story.Reveal == null,"fast forward");
            Turn("advance","wait");
            CheckProbe(stream.Current.Snapshot.Story.RemainingSeconds == .5,"timed wait");
            Turn("tick 0.5","wait-key");
            CheckProbe(stream.Current.Snapshot.Story.WaitForKey,"input marker");
            Turn("advance","cleared");
            CheckProbe(stream.Current.Snapshot.Story.Text == "После нажатия","clear after wait");
            Turn("advance","pair");
            void SelectLast(int count,string next)
            {
                CheckProbe(stream.Current!.Answers.Length == count,"answer count");
                var answer = ClickAnswer(player,ui,count);
                CheckProbe(answer.Option == count && answer == ClickAnswer(preview,other,count),"answer order");
                Turn($"choose {count}",next);
            }
            SelectLast(2,"five");
            SelectLast(5,"journal-1");
            for (int i=2;i<=10;i++) Turn("advance","journal-"+i);
            Turn("advance","accepted");
            if (live) screenshot = CaptureSlot(Window(player));
            CheckProbe(stream.Current.Snapshot.Story.Text == "Выбор 3","input result");
            Footer(5);
            Page("pause","settings","pause");
            if (Page("settings","animation","settings") == "animation")
            {
                theme = theme with { Animate = !theme.Animate };
                BindSettings();
            }
            Page("settings","music_volume","changed");
            Page("settings","sound_volume","music");
            Page("settings","text_speed","sound");
            Page("settings","back","speed");
            Page("pause","exit","exit");
            Page("confirmation","no","cancel-exit");
            Page("pause","resume","resume");
            Paint("resumed");
            Footer(1);
            Page("history","back","history");
            Paint("from-history");
            Footer(5);
            Page("pause","saves","browser");
            Turn(Page("saves","save_slot","empty-slot"),"saved");
            Banner("notice",GamePages.Notice("Сохранение записано"),false);
            Turn("advance","next");
            Footer(0);
            Turn("rollback","back");
            CheckProbe(stream.Current.Snapshot.Story.Text == "Выбор 3","rollback");
            Turn("advance","again");
            Footer(4);
            Turn(Page("saves","load_slot","select-slot"),"loaded");
            CheckProbe(stream.Current.Snapshot.Story.Text == "Выбор 3","restored");
            Turn("advance","after-load");
            Turn("advance","end");
            CheckProbe(stream.Current.ReturnToMenu,"menu action");
            var start = Page("main_menu","start","returned");
            CheckProbe(Window(player).Last!.Commands.All(c => c.Layer == "shell:main_menu"),"old scene left behind");
            area = new("en",1280,720);
            Turn(start,"restart");
            Turn("advance","restart-line");
            CheckProbe(stream.Current.Snapshot.Story.Text == "First line" &&
                local.Current!.Snapshot.Story.Text == "First line","translated restart");
            Turn("advance","timeout-choice");
            var old = player.Dialogue!.Value;
            var last = old.Projection.Pixels(UiDrawing.RectOf(ui.Frame!.Value.Nodes.Single(n => n.Key == "answer-3").Visible));
            CheckProbe(ui.Press(old,last.X+12,last.Y+12),"press before timeout");
            Turn("tick 10","expired");
            CheckProbe(ui.Release(old,last.X+12,last.Y+12) == null,"late release");
            CheckProbe(!ui.Press(old,1,1) && stream.Current.Snapshot.Story.Text == "Timeout","timer wins");
            if (live)
            {
                protocol.WriteLine("fault");
                failure = Read();
                CheckProbe(failure == "ui-77-stop","worker error");
            }
            layouts["error"] = GamePages.Error("Ошибка выполнения сценария",failure!,false);
            var exit = Page("error","exit","error");
            if (live) protocol.WriteLine(exit);
            CheckProbe(cursor == tape.Count && number == frames.Count,"incomplete control replay");
        }
        preview.Dispose();
        if (Environment.GetEnvironmentVariable("KNE_UI_REFERENCES") is { Length: >0 } source)
            AuditPages(source,Path.Combine(folder,"pages"),player,stream,typography,resources,original,layouts,resize);
        player.Dispose();
        CheckProbe(log.Balanced && faults.Count == 0,"control leaks");
        File.WriteAllText(Path.Combine(folder,"controls.json"),JsonSerializer.Serialize(new
        {
            actions,captures,frames = frames.Count, replay = true,log.Balanced,
            player = player.Attempts.Select(a => new { Api = a.Api.ToString(), a.Stage }),
            preview = preview.Attempts.Select(a => new { Api = a.Api.ToString(), a.Stage })
        }));
    }
}
