// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Collections.Immutable;
using System.Globalization;
using KNE;
using KNE.Graphics.Abstractions;

namespace KNE.Rendering;

/// <summary>Build a complete logical display list before handing anything to a surface.</summary>
public static class SceneBuilder
{
    private static readonly Rect Stage = new(0, 0, 1280, 720);

    public static SceneContent Build(PresentedState state, SceneTheme theme, SceneResources resources)
    {
        if (state.ReturnToMenu) return new([], [], null, [], true);
        var snapshot = state.Snapshot;
        var scene = snapshot.Visuals;
        var story = snapshot.Story;
        var commands = ImmutableArray.CreateBuilder<Draw>();
        var answers = ImmutableArray.CreateBuilder<Answer>();
        var screens = ImmutableArray.CreateBuilder<string>();
        string language = state.Area.Language;
        int body = -1, editor = -1;
        ImmutableArray<int> boundaries = [];

        // Resolve every screen first, even the last plugin overlay. Never hand
        // the receiver a partial list if an upper layer requires another host.
        if (scene.OverlayScreen != null && scene.ScreenLayer is not ("main" or "overlay"))
            throw new NotSupportedException("screen-layer: " + scene.ScreenLayer);
        if (!string.IsNullOrEmpty(story.EndScreen))
            throw new NotSupportedException("end-screen: " + story.EndScreen);
        if (scene.OverlayScreen != null && scene.ScreenLayer == "main") screens.Add(scene.OverlayScreen);
        int mainCount = screens.Count;
        if (scene.OverlayScreen != null && mainCount == 0) screens.Add(scene.OverlayScreen);
        screens.AddRange(snapshot.PluginScreens);
        foreach (var id in screens)
            if (!resources.Screens.ContainsKey(id)) throw new NotSupportedException("missing-screen: " + id);

        if (story.TextEffect != null || scene.UiConfigurations.Length != 0 || scene.Title.Length != 0 ||
            scene.Watermark != null || scene.Shake.Amount != 0 || scene.Flash.Duration != 0 ||
            scene.BackgroundAnimation.Kind != "none" || scene.CharacterAnimation.Kind != "none")
            throw new NotSupportedException("Unsupported scene animation or UI");
        if (!scene.BackgroundsCleared)
            commands.Add(new(Stage, Stage, new Rectangle(Color(snapshot.Window.Background)), Layer: "base"));
        if (!scene.BackgroundsCleared && scene.Background is { } background) Picture(background, true);
        if (scene.Character is { } character) Picture(character, false);
        if (mainCount != 0) Screen(0);
        int startUi = commands.Count;
        if (state.ShowDialogue || story.Kind is "preview" or "text_pause") Dialogue();
        else if (story.Kind is not ("idle" or "wait" or "completed"))
            throw new NotSupportedException("story: " + story.Kind);
        for (int i = startUi; i < commands.Count; i++)
            commands[i] = commands[i] with { Layer = "dialogue" };

        // Shaders are already resolved by the session in execution order.
        // Do not run activation scripts or replay a suppressed flow here.
        foreach (var path in scene.Shaders)
        {
            if (!resources.Programs.TryGetValue(SceneResources.Key(path), out var effect))
                throw new NotSupportedException("missing-filter: " + path);
            commands.Add(new(Stage, Stage, new ApplyProgram(resources.ProgramKey(effect), effect.EntryPoint,
                effect.Source, effect.Textures, effect.Parameters, effect.UsesTime), Blend: BlendMode.Replace, Layer: "effect"));
        }
        for (int i = mainCount; i < screens.Count; i++) Screen(i);

        void Screen(int index)
        {
            bool script = index == 0 && scene.OverlayScreen != null;
            var layer = (script ? scene.ScreenLayer : "plugin") + ":" + screens[index];
            foreach (var draw in resources.Screens[screens[index]])
                commands.Add(draw with { Layer = layer, Opacity = draw.Opacity * (script ? scene.ScreenOpacity : 1) });
        }

        return new(commands.ToImmutable(), answers.ToImmutable(), story.ChoiceTimer, screens.ToImmutable(), false)
        {
            Visuals = scene, Body = body, Editor = editor, Password = story.Input?.IsPassword == true,
            Suffix = story.VisibleSuffix.HasValue, Boundaries = boundaries
        };

        void Picture(string path, bool backdrop)
        {
            if (!resources.Images.TryGetValue(SceneResources.Key(path), out var texture))
                throw new NotSupportedException("missing-image: " + path);
            if (texture.Width <= 0 || texture.Height <= 0) throw new InvalidDataException("Image dimensions");
            double scale = backdrop ? Math.Max(Stage.Width / texture.Width, Stage.Height / texture.Height)
                : Math.Min((double)theme.CharacterWidth / texture.Width, Stage.Height / texture.Height);
            double w = texture.Width * scale, h = texture.Height * scale;
            double x = backdrop ? 0 : scene.Position switch
            {
                "right" => Stage.Width - w,
                "left" => 0,
                "center" => (Stage.Width - w) / 2,
                _ => throw new NotSupportedException("position: " + scene.Position)
            };
            commands.Add(new(new(x, backdrop ? 0 : Stage.Height - h, w, h), Stage,
                new Image(resources.ImageKey(texture)), Layer: backdrop ? "background" : "sprite"));
        }

        Text Label(string value, double size, uint color, int weight = 400) =>
            new(value, theme.Font, language, size, weight, color, []);

        void Dialogue()
        {
            // Mirror EnginePresentation's default-height exception. For C the
            // authored height selects uniform padding and a one-unit border.
            double width = Math.Min(960, Stage.Width - 2 * theme.Margin);
            double height = theme.Height == 240 ? 224 : theme.Height;
            var panel = new Rect((Stage.Width - width) / 2, Stage.Height - theme.Margin - height, width, height);
            commands.Add(new(panel, Stage, new Rectangle(theme.Panel, 16, theme.Border, 1)));
            double x = panel.X + theme.Padding + 1;
            double inset = (theme is { Height: 240, Padding: 24 } ? 16 : theme.Padding) + 1;
            double y = panel.Y + inset;
            double inner = width - 2 * (theme.Padding + 1);
            if (story.Speaker.Length != 0)
            {
                uint color = story.SpeakerColorOverride is { } c ? Color(c) : theme.Name;
                commands.Add(new(new(x, y, inner, 26.6), panel, Label(story.Speaker, 20, color, 600)));
                y += 26.6 + 10;
            }

            var parsed = InlineText.Parse(story.Text);
            var spans = ImmutableArray.CreateBuilder<TextSpan>();
            foreach (var run in parsed.Runs)
            {
                if (run.HasExtendedStyle() || run.Font != null) throw new NotSupportedException("extended text");
                spans.Add(new(run.Start, run.Length, run.Bold ? 700 : 400, run.Italic,
                    run.Size ?? theme.FontSize, run.Color == null ? theme.Foreground : Color(run.Color)));
            }
            if (story.VisiblePrefix.HasValue || story.VisibleSuffix.HasValue)
                boundaries = [.. StringInfo.ParseCombiningCharacters(parsed.Text), parsed.Text.Length];

            // Line boxes use the Segoe UI metrics of the reference. Actual
            // shaping and automatic wrapping belong to the text adapter.
            double textHeight = (1 + parsed.Text.Count(c => c == '\n')) * theme.FontSize * (37.24333333333333 / 28);
            body = commands.Count;
            commands.Add(new(new(x, y, inner, textHeight), panel,
                Label(parsed.Text, theme.FontSize, theme.Foreground) with { Spans = spans.ToImmutable() }));
            y += textHeight + 8;
            if (state.ShowInput)
            {
                var field = new Rect(x, y, inner, 32);
                commands.Add(new(field, panel, new Rectangle(0xFF000000, 0, theme.Border, 1)));
                editor = commands.Count;
                commands.Add(new(field, field, Label(story.Input!.Placeholder, 20, theme.Foreground)));
            }

            bool centered = story.ChoicePlacement == ChoicePlacement.AboveCenter;
            if (centered) y = Stage.Height * .45 - state.Answers.Length * 20;
            foreach (var answer in state.Answers)
            {
                var bounds = new Rect(x, y, inner, 36);
                var alignment = story.ChoiceTextAlignment switch
                {
                    ChoiceTextAlignment.Center => Alignment.Center,
                    ChoiceTextAlignment.Right => Alignment.Right,
                    ChoiceTextAlignment.Justify => Alignment.Justify,
                    _ => Alignment.Left
                };
                answers.Add(new(answer.Index, answer.Option, bounds));
                commands.Add(new(bounds, centered ? Stage : panel, new Rectangle(theme.Panel, 6, theme.Border, 1)));
                commands.Add(new(bounds, bounds, Label(answer.Option.Text, 20,
                    answer.Option.IsEnabled ? theme.Foreground : 0x80FFFFFF) with { Alignment = alignment }));
                y += 40;
            }
            // Static control labels are part of the filtered composition.
            // No click handlers or WPF objects are needed to draw the footer.
            if (!theme.Footer.IsEmpty)
            {
                const double padding = 2 * (8 + .75), gap = 6, buttonHeight = 15.96 + 2 * (3 + .75);
                double row = theme.Footer.Sum(button => button.Advance + padding + gap) - gap;
                double left = (Stage.Width - row) / 2;
                foreach (var caption in theme.Footer)
                {
                    var bounds = new Rect(left, panel.Y + panel.Height - inset - buttonHeight,
                        caption.Advance + padding, buttonHeight);
                    commands.Add(new(bounds, panel, new Rectangle(0xFF322046, 7, theme.Name, .75)));
                    commands.Add(new(bounds, bounds, Label(caption.Text, 12,
                        caption.Enabled ? theme.Foreground : 0x80FFFFFF) with { Alignment = Alignment.Center }));
                    left += bounds.Width + gap;
                }
            }
            if (story.ChoiceTimer is { } timer)
            {
                double fraction = timer.Seconds > 0 ? Math.Clamp(timer.RemainingSeconds / timer.Seconds, 0, 1) : 0;
                commands.Add(new(new(x, y, inner * fraction, 3), centered ? Stage : panel, new Rectangle(theme.Name)));
            }
        }
    }

    private static uint Color(string value)
    {
        var hex = value.AsSpan().TrimStart('#');
        if (hex.Length is not (6 or 8)) throw new NotSupportedException("color: " + value);
        uint color = uint.Parse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        return hex.Length == 6 ? color | 0xFF000000 : color;
    }
}
