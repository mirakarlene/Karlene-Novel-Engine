// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.IO;
using KNE.Tests.Compatibility;
using Xunit;

namespace KNE.Tests.Phase8;

internal static class FullRoute
{
    internal static void PrepareRestart(CompatibilityProject copy)
    {
        Prepare(copy);
        File.WriteAllText(Path.Combine(copy.Root, "game/scenes/main.krl"), """
            function main()
                set_text_speed(0)
                d(nil, state.order)
                restart_game()
            end
            """.Replace("\r\n", "\n"));
    }

    internal static void Prepare(CompatibilityProject copy)
    {
        ShellSelectionTests.PrepareMinimal(copy);
        void Put(string name, string text) =>
            File.WriteAllText(Path.Combine(copy.Root, name), text.Replace("\r\n", "\n"));
        Put("game/scenes/main.krl", """
            function main()
                set_text_speed(0)
                kne_say(nil, '{b}Привет{/b}, {normal}' .. state.order .. '{/normal}', nil, '{"kind":"wave","speed":2}')
                state.route = kne_choice([[{"prompt":"Маршрут","options":[{"text":"Первый"},{"text":"Второй"},{"text":"Третий"},{"text":"Четвёртый"},{"text":"Пятый"}]}]])
                state.timed = kne_choice([[{"prompt":"Продолжить?","placement":"AboveCenter","options":[{"text":"Сейчас"},{"text":"Позже"}],"timer":{"seconds":2,"default_option":2,"timer_display":"bar"}}]])
                text_input([[{"variable":"answer","prompt":"Имя","placeholder":"Введите имя","auto_focus":true}]])
                persistent.last = state.answer
                d(nil, state.route .. ':' .. state.timed .. ':' .. state.answer)
                pcall(clipboard_read)
                play_sound('game/tone.wav')
                call(chapter)
            end
            """);
        Put("game/scenes/chapter.knegraph", """
            {"Version":1,"FunctionName":"chapter","Nodes":[
              {"Id":"start","Kind":"Start","Next":"line"},
              {"Id":"line","Kind":"Dialogue","Text":"Граф","Next":"end","X":320},
              {"Id":"end","Kind":"End","EndAction":"menu","X":640}
            ]}
            """);

        // A short, quiet PCM tone with deterministic bytes on every CPU.
        using var audio = new BinaryWriter(File.Create(Path.Combine(copy.Root, "game/tone.wav")));
        audio.Write("RIFF"u8);
        audio.Write(836);
        audio.Write("WAVEfmt "u8);
        audio.Write(16);
        audio.Write((short)1); // PCM
        audio.Write((short)1); // mono
        audio.Write(8000);
        audio.Write(8000);
        audio.Write((short)1);
        audio.Write((short)8);
        audio.Write("data"u8);
        audio.Write(800);
        for (int i = 0; i < 800; i++) audio.Write((byte)(i % 20 < 10 ? 130 : 126));
    }
}

public sealed class FullRouteTests
{
    [Fact]
    public async Task ReviewedRoute()
    {
        using var copy = new CompatibilityProject("A");
        FullRoute.Prepare(copy);
        var project = await copy.LoadAsync();
        if (Environment.GetEnvironmentVariable("KNE_FULL_ROUTE_COPY") is { Length: > 0 } directory)
        {
            Assert.False(Directory.Exists(directory));
            foreach (var file in Directory.GetFiles(copy.Root, "*", SearchOption.AllDirectories))
            {
                string target = Path.Combine(directory, Path.GetRelativePath(copy.Root, file));
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.Copy(file, target);
            }
        }
        var scan = PlayerCompatibility.Read(project, true, default);
        Assert.Equal("A-full", scan.Game?.Version);
        Assert.True(ShellPlan.Decide(PlayerShellRequest.Resolve(new("lidara", "auto"), default, default), scan).TryLidara);
        File.AppendAllText(Path.Combine(copy.Root,"game/scenes/main.krl"), " ");
        Assert.Null(ReviewedGame.Identify(project, default));
    }
}
