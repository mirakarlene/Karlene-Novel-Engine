// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Diagnostics;
using System.IO;
using System.Text.Json;
using KNE.Tests.Compatibility;
using Xunit;

namespace KNE.Tests.Phase4;

internal static partial class PresentationTransport
{
    // One temporary pair of projects per client. The UI can request only
    // these operations, never supply a path, slot filename or Lua fragment.
    private static async Task<(int Commands, int Workers)> PlayControlsAsync(StreamWriter replies, StreamReader commands,
        Task<string> errors, CancellationToken token)
    {
        using var game = new CompatibilityProject("C");
        using var draft = new CompatibilityProject("C");
        var choice = ChoiceRuntimeTests.Command(new ChoiceRequest
        {
            Prompt = "Куда пойти?", Placement = ChoicePlacement.AboveCenter,
            Options = [new(""),new("К реке",new() { ShowHint = true, Hint = "Нужен ключ" }),new("В лес")],
            Timer = new() { Seconds = 10, DefaultOption = 1, TimerDisplay = "numeric" }
        });
        var pair = ChoiceRuntimeTests.Command(new ChoiceRequest
        {
            Prompt = "Продолжить?", Placement = ChoicePlacement.Dialogue,
            TextAlignment = ChoiceTextAlignment.Center, Options = [new("Нет"),new("Да")]
        });
        var routes = ChoiceRuntimeTests.Command(new ChoiceRequest
        {
            Prompt = "Маршрут", Placement = ChoicePlacement.AboveCenter,
            TextAlignment = ChoiceTextAlignment.Right,
            Options = [new("Север"),new("Восток"),new("Юг"),new("Запад"),new("Назад")]
        });
        var field = JsonSerializer.Serialize(new TextInputSettings
        {
            Prompt = "Введите код", Placeholder = "00-00", MaximumLength = 5, InputMask = "00-00",
            ValidationMode = TextInputValidationMode.Exact, ExpectedValue = "12-34", IsPassword = true,
            IgnoreEscape = true, FailureMessage = "Проверьте код"
        },EngineSettings.JsonOptions);
        var appearance = JsonSerializer.Serialize(GameplayUiStyle.ForTarget("dialogue") with
        {
            X=160,Width=960,Height=240,PaddingTop=16,PaddingBottom=16,CornerRadius=14
        }, EngineSettings.JsonOptions);
        var motion = JsonSerializer.Serialize(new TextEffectSettings { Kind="wave" },EngineSettings.JsonOptions);
        string script = $$"""
            function main()
              set_text_speed(0)
              state.locked = true
              configure_ui('dialogue',[=[{{appearance}}]=])
              kne_say('Мира','{ruby=мир}Мир{/ruby} {normal}стоит{/normal} {spoiler=dark}секрет{/spoiler} {tooltip=Совет}помощь{/tooltip} {link=https://example.org/}ссылка{/link}',nil,[=[{{motion}}]=])
              d('Мира', 'Первая реплика')
              local n = {{choice}}
              if n == 1 then d(nil,'Таймер') error('ui-77-stop') end
              text_input([=[{{field}}]=])
              local allowed = pcall(clipboard_read)
              if allowed then error('unexpected clipboard permission') end
              persistent_set('ui_session',true)
              set_text_speed(10)
              d(nil,'Печать текста')
              set_text_speed(0)
              d(nil,'Пауза{w=0.5} и продолжение{input}{clr}После нажатия')
              local proceed = {{pair}}
              local route = {{routes}}
              assert(proceed == 2 and route == 5)
              for i=1,10 do d(nil,'Запись журнала ' .. i) end
              show_screen('settings',0.4,'main')
              d(nil,'Выбор ' .. n)
              show_screen('settings',0.4,'overlay')
              play_music('silent.wav',true)
              d(nil,'Вторая реплика')
              show_screen('')
              kne_end('menu','')
            end
            """;
        foreach (var copy in new[] { game,draft })
        {
            await File.WriteAllTextAsync(Path.Combine(copy.Root,"game/scenes/main.krl"),script,token);
            using var wave = new NAudio.Wave.WaveFileWriter(Path.Combine(copy.Root,"silent.wav"),new(8000,16,1));
            wave.Write(new byte[800],0,800);
        }
        var project = await game.LoadAsync();
        var local = await draft.LoadAsync();
        foreach (var source in new[] { project,local })
            await ProjectTranslations.SaveAsync(source,"en",new Dictionary<string,string>
            {
                [ProjectTranslations.Key(GameTextCategory.Dialogue,"Первая реплика")] = "First line",
                [ProjectTranslations.Key(GameTextCategory.Dialogue,"Таймер")] = "Timeout"
            },token);
        var screens = project.Engine.Screens.Screens.ToDictionary(s => s.Kind, s => s.Elements.Select((item,index) => new
        {
            Id = $"{s.Kind}-{index}", SourceId = item.Id, item.Type, item.Action, item.Image,
            Motion = new { item.MotionX,item.MotionY,item.MotionOrder,item.Duration,item.Delay,item.Loop },
            Text = ProjectTranslations.Empty.ScreenText(project,GameTextCatalog.ScreenCategory(s),item.Text),
            item.X, item.Y, item.Width, item.Height, item.FontSize, item.Opacity, Enabled = item.Action != "continue"
        }));
        await replies.WriteLineAsync(JsonSerializer.Serialize(screens).AsMemory(),token);
        var store = new GameSaveStore(game.Root);
        var slots = new SlotStore<SessionCheckpoint>(game.Root,store.DirectoryPath,SlotCodec.Portable);
        var system = new GameSystemServices(project,store);
        int mutations = 0, prompts = 0;
        async Task<SystemReply> Invoke(SystemCall call, CancellationToken ct)
        {
            if (call.Operation == "clipboard_read")
            {
                // Exercise a real suspended worker call. The control route
                // always declines it and never accesses the OS clipboard.
                Assert.Equal(1,Interlocked.Increment(ref prompts));
                await replies.WriteLineAsync("{\"permission\":\"clipboard_read\"}".AsMemory(),ct);
                Assert.Equal("deny",await commands.ReadLineAsync(ct));
                return SystemReply.Failure("Игрок запретил доступ к буферу обмена.");
            }
            Assert.Equal("persistent_set",call.Operation);
            Assert.Equal("ui_session",call.Arguments[0].GetString());
            Assert.Equal(1,Interlocked.Increment(ref mutations));
            return await system.InvokeAsync(call,ct);
        }
        int count = 0, joined = 0, writes = 0, loads = 0, rollbacks = 0;
        await using var workers = PlayerComposition.CreateSessions();
        // Start owns a new runtime. Retire and join the previous worker
        // before opening its successor on the very same two GPU windows.
        for (int run = 0; run < 2; run++)
        {
            Process? child = null;
            try { await Play(run); }
            finally
            {
                if (child != null)
                {
                    using (child) await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10));
                    joined++;
                }
            }

            async Task Play(int attempt)
            {
                await using var owner = workers.Create(new(project, _ => { }, SystemHost:Invoke, PluginsEnabled:false), token);
                var worker = Assert.IsType<ProcessGameSession>(owner.Session);
                var player = worker.AsRuntimeSession();
                var draftRuntime = new LuaRuntime(local,_ => { },interactive:true,preview:true,pluginsEnabled:false);
                await using var scene = draftRuntime.AsRuntimeSession();
                if (attempt == 1)
                {
                    worker.PresentationLanguage = "en";
                    draftRuntime.SetPresentationLanguage("en");
                }
                (SessionCheckpoint Player, SessionCheckpoint Preview)? back = null;
                SessionCheckpoint? saved = null;
                string? slotName = null;
                while (count < 48)
                {
                    string? line = await commands.ReadLineAsync(token);
                    if (line == null) throw new InvalidDataException(await errors.WaitAsync(token));
                    if (line == "fault")
                    {
                        Assert.Equal(1,attempt);
                        Assert.Equal("Timeout",player.Snapshot.Story.Text);
                        var trouble = await Record.ExceptionAsync(() => player.ExecuteAsync(new SessionCommand.Advance(),token));
                        Assert.NotNull(trouble);
                        Assert.Contains("ui-77-stop",trouble.Message);
                        // Strip file names and stack data before sending diagnostics.
                        await replies.WriteLineAsync("ui-77-stop".AsMemory(),token);
                        Assert.Equal("exit",await commands.ReadLineAsync(token));
                        return;
                    }
                    count++;
                    object? listing = null;
                    if (line is "save_slot" or "load_slot")
                    {
                        string slot = await commands.ReadLineAsync(token) ?? throw new EndOfStreamException();
                        Assert.Equal("Переход",slot);
                        slotName = slot;
                    }
                    if (line == "save_slot")
                    {
                        Assert.Equal(1, ++writes);
                        var bytes = Convert.FromBase64String(await commands.ReadLineAsync(token) ?? throw new EndOfStreamException());
                        await slots.SaveWithPreviewAsync(slotName!,await player.GetCheckpointAsync(token),bytes,token);
                        var row = Assert.Single(await slots.ListAsync(token),s => s.Slot == slotName);
                        var thumbnail = await slots.ReadPreviewAsync(row.Slot,token);
                        Assert.Equal(bytes,thumbnail);
                        listing = new { row.Slot,row.Preview,row.Damaged,thumbnail };
                        saved = await scene.GetCheckpointAsync(token);
                    }
                    else if (line == "load_slot" || line == "rollback")
                    {
                        if (line == "load_slot")
                        {
                            Assert.Equal(1, ++loads);
                            await player.RestoreAsync(await slots.LoadAsync(slotName!,token),token);
                            await scene.RestoreAsync(saved!,token);
                        }
                        else
                        {
                            Assert.Equal(1, ++rollbacks);
                            await player.RestoreAsync(back!.Value.Player,token);
                            await scene.RestoreAsync(back.Value.Preview,token);
                        }
                        back = null;
                    }
                    else
                    {
                        SessionCommand request = line switch
                        {
                            "start" => new SessionCommand.Start(),
                            "advance" => new SessionCommand.Advance(),
                            "choose 2" => new SessionCommand.Choose(2),
                            "choose 5" => new SessionCommand.Choose(5),
                            "choose 3" => new SessionCommand.Choose(3),
                            "tick 0.1" => new SessionCommand.Tick(.1),
                            "tick 0.5" => new SessionCommand.Tick(.5),
                            "tick 2" => new SessionCommand.Tick(2),
                            "tick 10" => new SessionCommand.Tick(10),
                            _ when line.StartsWith("submit ",StringComparison.Ordinal) =>
                                new SessionCommand.Submit(JsonSerializer.Deserialize<string>(line[7..])!),
                            _ => throw new InvalidDataException("Unexpected control request")
                        };
                        if (request is SessionCommand.Advance && player.Snapshot.Story.Text == "Выбор 3")
                            back = (await player.CaptureCheckpointAsync(token),await scene.CaptureCheckpointAsync(token));
                        await player.ExecuteAsync(request,token);
                        await scene.ExecuteAsync(request,token);
                    }
                    child ??= Process.GetProcessById(Assert.IsType<int>(worker.WorkerProcessId));
                    Assert.Equal(child.Id,worker.WorkerProcessId);
                    var a = SceneCopy(player.Snapshot,game.Root);
                    var b = SceneCopy(scene.Snapshot,draft.Root);
                    Assert.Equal(a.Story.Text,b.Story.Text);
                    Assert.Equal(a.Story.Kind,b.Story.Kind);
                    Assert.Equal(a.Story.InputFeedback,b.Story.InputFeedback);
                    Assert.Equal(a.Story.ChoiceTimer,b.Story.ChoiceTimer);
                    // No Lua variables or checkpoint payloads on the diagnostic pipe.
                    object Public(RuntimeSnapshot s) => new
                    {
                        s.Window, s.DialogueJournal,
                        // The renderer observes channel transitions without
                        // opening the host audio device or learning local paths.
                        Visuals = s.Visuals with
                        {
                            Music = Path.GetFileName(s.Visuals.Music),
                            AudioChannels = [.. s.Visuals.AudioChannels.Select(c => c with { Path=Path.GetFileName(c.Path) })]
                        },
                        Story = s.Story.Input is { } input
                            ? s.Story with { Input = input with { ExpectedValue = "", Pattern = "" } }
                            : s.Story
                    };
                    await replies.WriteLineAsync(JsonSerializer.Serialize(new { player=Public(a),preview=Public(b),listing }).AsMemory(),token);
                    if (a.Story.Completed)
                    {
                        Assert.Equal(0,attempt);
                        Assert.Equal("menu",a.Story.EndAction);
                        return;
                    }
                }
                throw new InvalidDataException("Too many control requests");
            }
        }
        Assert.Equal((1,1,1),(writes,loads,rollbacks));
        Assert.Equal(1,prompts);
        Assert.Equal(1,mutations);
        Assert.True(new PersistentGameStore(store.DirectoryPath).Get("ui_session").GetBoolean());
        return (count, joined);
    }
}
