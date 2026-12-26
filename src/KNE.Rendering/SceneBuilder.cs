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

    public static SceneContent Build(PresentedState state, SceneTheme theme, SceneResources resources,
        ITextMetrics? typography = null, ISceneDialogue? dialogue = null, double dpi = 1)
    {
        if (state.ReturnToMenu) return new(resources.Modal, [], null, [], true);
        var snapshot = state.Snapshot;
        var scene = snapshot.Visuals;
        var story = snapshot.Story;
        var commands = ImmutableArray.CreateBuilder<Draw>();
        var answers = ImmutableArray.CreateBuilder<Answer>();
        var screens = ImmutableArray.CreateBuilder<string>();
        string language = state.Area.Language;
        long uiRevision = 0;
        int body = -1, editor = -1, countdown = -1;
        ImmutableArray<int> boundaries = [];
        var interactions = ImmutableArray.CreateBuilder<InlineTarget>();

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

        if (dialogue == null && scene.UiConfigurations.Length != 0)
            throw new NotSupportedException("UI configuration requires a dialogue adapter");
        var profile = scene.UiConfigurations.LastOrDefault(s => s.Target == "dialogue")?.Style;
        if (profile != null)
            theme = theme with { Font = profile.FontFamily, FontSize = (int)Math.Round(profile.FontSize),
                Panel = Color(profile.BackgroundColor), Foreground = Color(profile.TextColor) };
        if (!scene.BackgroundsCleared)
        {
            commands.Add(new(Stage, Stage, new Rectangle(Color(snapshot.Window.Background)), Layer: "base"));
            if (theme.UsesDefault(snapshot.Window.Background))
            {
                if (theme.BackgroundImage is { } path) Picture(path, true, "theme");
                else if (theme.Backdrop is { } pattern)
                    commands.Add(new(Stage, Stage, new Pattern(pattern.Kind, pattern.Ink, pattern.Amplitude), .28, Layer: "pattern"));
            }
        }
        if (!scene.BackgroundsCleared && scene.Background is { } background) Picture(background, true);
        if (scene.Character is { } character) Picture(character, false);
        if (mainCount != 0) Screen(0);
        if (scene.Title.Length > 0)
            commands.Add(new(new(48,48,1184,624), Stage, Label(InlineText.Parse(scene.Title).Text, 36, theme.Foreground)
                with { Alignment = Alignment.Center }, Layer: "title"));
        int startUi = commands.Count;
        if (state.ShowDialogue || story.Kind is "preview" or "text_pause")
        {
            if (!resources.HideDialogue) Dialogue();
        }
        else if (story.Kind is not ("idle" or "wait" or "completed"))
            throw new NotSupportedException("story: " + story.Kind);
        for (int i = startUi; i < commands.Count; i++)
            commands[i] = commands[i] with { Layer = "dialogue" };

        if (scene.Flash is { Version: > 0, Duration: > 0 })
            commands.Add(new(Stage, Stage, new Rectangle(Color(scene.Flash.Color)), 0, Layer: "flash"));

        // Shaders are already resolved by the session in execution order.
        // Do not run activation scripts or replay a suppressed flow here.
        if (scene.ShaderSuppressions.IsEmpty)
        {
            foreach (var path in scene.Shaders)
            {
                if (!resources.Programs.TryGetValue(SceneResources.Key(path), out var effect))
                    throw new NotSupportedException("missing-filter: " + path);
                if (effect.Identity) continue;
                // A procedural shader may still produce pixels after a
                // clear. Supply a transparent input for its first pass.
                if (commands.Count == 0)
                    commands.Add(new(Stage,Stage,new Rectangle(0),Layer:"empty"));
                commands.Add(new(Stage, Stage, new ApplyProgram(resources.ProgramKey(effect), effect.EntryPoint,
                    effect.Source, effect.Textures, effect.Parameters, effect.UsesTime), Blend: BlendMode.Replace, Layer: "effect"));
            }
        }
        for (int i = mainCount; i < screens.Count; i++) Screen(i);

        // WPF places the choice countdown above the script screen (z=25).
        // Keep it independent of the dialogue's placement and scrolling.
        if (!resources.HideDialogue && story.ChoiceTimer is { Display: "bar" or "numeric" } timer)
        {
            bool bar = timer.Display == "bar";
            var bounds = new Rect(34,22,1212,bar ? 8 : 32);
            commands.Add(new(new(24,16,1232,bounds.Height+12),Stage,new Rectangle(0xD2191124,8),Layer:"choice-timer"));
            countdown = commands.Count;
            commands.Add(new(bounds,Stage,bar ? new Rectangle(theme.Name) :
                Label("",24,theme.Name,600) with { Alignment = Alignment.Center }, Layer:"choice-timer"));
        }

        if (scene.Watermark is { } mark)
        {
            var align = mark.Position.EndsWith("left", StringComparison.Ordinal) ? Alignment.Left :
                mark.Position.EndsWith("right", StringComparison.Ordinal) ? Alignment.Right : Alignment.Center;
            const double height = 12 * 1.33;
            double y = mark.Position.StartsWith("top", StringComparison.Ordinal) ? 16 :
                mark.Position.StartsWith("bottom", StringComparison.Ordinal) ? 704-height : (720-height)/2;
            commands.Add(new(new(16,y,1248,height), Stage, Label(InlineText.Parse(mark.Text).Text, 12, 0xFFFFFFFF)
                with { Alignment = align }, mark.Opacity, Layer: "watermark"));
        }
        if (scene.GlobalTimer is { Visible: true })
            commands.Add(new(new(16,16,1248,24), Stage, new Text("", "Consolas", language, 18, 400, 0xFFFFFFFF, [],
                Alignment.Center), Layer: "timer"));

        void Screen(int index)
        {
            bool script = index == 0 && scene.OverlayScreen != null;
            var layer = (script ? scene.ScreenLayer : "plugin") + ":" + screens[index];
            foreach (var draw in resources.Screens[screens[index]])
                commands.Add(draw with { Layer = layer, GroupOpacity = script ? scene.ScreenOpacity : 1 });
        }

        commands.AddRange(resources.Overlay);
        if (!resources.Modal.IsEmpty)
        {
            // Modal commands follow every scene filter. Never publish an
            // input lease or a clickable link to the obscured scene.
            commands.AddRange(resources.Modal);
            uiRevision = 0;
            answers.Clear();
            interactions.Clear();
        }
        return new(commands.ToImmutable(), answers.ToImmutable(), story.ChoiceTimer, screens.ToImmutable(), false)
        {
            UiRevision = uiRevision, InlineTargets = interactions.ToImmutable(),
            Visuals = scene, Countdown = countdown, Body = body, Editor = editor, Password = story.Input?.IsPassword == true,
            Suffix = story.VisibleSuffix.HasValue, Boundaries = boundaries
        };

        void Picture(string path, bool backdrop, string? layer = null)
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
                new Image(resources.ImageKey(texture)), Layer: layer ?? (backdrop ? "background" : "sprite")));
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
            double inset = (theme is { Height: 240, Padding: 24 } ? 16 : theme.Padding) + 1;
            if (profile != null) { panel = Geometry(profile); inset = profile.PaddingTop + 1; }
            Text? speaker = story.Speaker.Length == 0 ? null : Label(story.Speaker, 20,
                story.SpeakerColorOverride is { } c ? Color(c) : theme.Name, 600);
            var parsed = InlineText.Parse(story.Text);
            var spans = ImmutableArray.CreateBuilder<TextSpan>();
            var paragraph = parsed.Runs.FirstOrDefault()?.GetStyle();
            foreach (var run in parsed.Runs)
            {
                var style = run.GetStyle();
                bool decorated = style.Shadow || style.Glow || style.Outline || style.Ruby != null ||
                    style.Phonetic != null || style.Spoiler != null || style.Rotate != null || style.Scale != null;
                // One label has one paragraph style. Do not silently flatten
                // distinct paragraph settings or discard the host's actions.
                if (style.Alignment != paragraph?.Alignment || style.LineHeight != paragraph?.LineHeight ||
                    style.Indent != paragraph?.Indent || style.MarginLeft != paragraph?.MarginLeft ||
                    style.MarginRight != paragraph?.MarginRight)
                    throw new NotSupportedException("Mixed paragraph settings");
                if (style.Link != null || style.Tooltip != null || style.Spoiler != null)
                    interactions.Add(new(run.Start,run.Length,style.Link,style.Tooltip,style.Spoiler));
                uint ink = run.Color == null ? theme.Foreground : Color(run.Color);
                if (style.Opacity is double alpha)
                    ink = (ink & 0xFFFFFF) | ((uint)Math.Round((ink >> 24)*alpha) << 24);
                spans.Add(new(run.Start,run.Length,run.Bold ? 700 : Weight(profile),run.Italic,run.Size ?? profile?.FontSize ?? theme.FontSize,ink)
                {
                    Language=style.Language, Direction=style.Direction, Strike=style.Strike,
                    Family=style.Monospace ? "Consolas" : run.Font, Spacing=style.LetterSpacing ?? 0,
                    Decoration = !decorated && story.TextEffect == null ? null : new(run.IgnoresEffect(),run.Color != null,
                        style.Ruby,style.Phonetic,style.Spoiler,style.Shadow,style.Glow,style.Outline,style.Rotate ?? 0,style.Scale ?? 1)
                });
            }
            if (story.VisiblePrefix.HasValue || story.VisibleSuffix.HasValue)
                boundaries = [.. StringInfo.ParseCombiningCharacters(parsed.Text), parsed.Text.Length];

            var bodyText = Label(parsed.Text,profile?.FontSize ?? theme.FontSize,theme.Foreground,Weight(profile)) with
            {
                UseFrameTime = story.TextEffect != null && theme.Animate,
                Motion = story.TextEffect is { } effect && theme.Animate ?
                    new(effect.Kind,effect.Speed,effect.Loop,Color(effect.Color1),Color(effect.Color2)) : null,
                Spans=spans.ToImmutable(), LineHeight=Math.Max(paragraph?.LineHeight ?? 100,
                    spans.Any(s => s.Decoration?.Ruby != null || s.Decoration?.Phonetic != null) ? 190 : 0),
                Indent=paragraph?.Indent ?? 0,
                Left=paragraph?.MarginLeft ?? 0, Right=paragraph?.MarginRight ?? 0,
                Alignment=(paragraph?.Alignment ?? profile?.TextAlignment) switch
                {
                    "center"=>Alignment.Center, "right"=>Alignment.Right, "justify"=>Alignment.Justify, _=>Alignment.Left
                }
            };
            var alignment = story.ChoiceTextAlignment switch
            {
                ChoiceTextAlignment.Center => Alignment.Center,
                ChoiceTextAlignment.Right => Alignment.Right,
                ChoiceTextAlignment.Justify => Alignment.Justify,
                _ => Alignment.Left
            };
            if (dialogue != null)
            {
                var slice = dialogue.Compose(state, theme, new(panel, inset, speaker, bodyText, alignment, dpi),
                    typography ?? throw new InvalidOperationException("Dialogue requires the target text service"));
                // An offscreen question has no draw. Do not apply reveal or
                // inline hit testing to the next visible label in its place.
                bool hiddenQuestion = slice.Body == -1 && slice.Answers.Length > 0;
                if (slice.Revision <= 0 || !hiddenQuestion && (slice.Body < 0 || slice.Body >= slice.Commands.Length ||
                    slice.Commands[slice.Body].Paint is not Text))
                    throw new InvalidDataException("Invalid dialogue slice");
                uiRevision = slice.Revision;
                if (!hiddenQuestion) body = commands.Count + slice.Body;
                commands.AddRange(slice.Commands);
                answers.AddRange(slice.Answers);
                return;
            }

            // WPF measures the corner radius on the centre of its 1 DIP pen.
            commands.Add(new(panel, Stage, new Rectangle(theme.Panel, 16.5, theme.Border, 1)));
            double x = panel.X + theme.Padding + 1;
            double y = panel.Y + inset;
            double inner = width - 2 * (theme.Padding + 1);
            if (speaker != null)
            {
                commands.Add(new(new(x, y, inner, 26.6), panel, speaker));
                y += 26.6 + 10;
            }
            // The headless recorder still accepts snapshots without a font
            // provider. With one, wrap first and position following fields once.
            double textHeight = (1 + parsed.Text.Count(c => c == '\n')) * theme.FontSize * (37.24333333333333 / 28)
                * bodyText.LineHeight/100;
            if (typography != null)
                textHeight=typography.Measure(new(x,y,inner,textHeight),bodyText).Lines.Sum(line=>line.Height);
            body = commands.Count;
            commands.Add(new(new(x,y,inner,textHeight),panel,bodyText));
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
                    // Match DialogueFooterButton and its disabled trigger.
                    // WPF specifies the centreline radius. The drawing command
                    // takes the outer radius, including half the border width.
                    double opacity = caption.Enabled ? 1 : .4;
                    // Disabled buttons fade as a unit. Compositing the caption
                    // separately would let the button fill show through the ink.
                    commands.Add(new Draw(bounds,panel,new Rectangle(theme.Button,8+.75/2,theme.Name,.75))
                        { GroupOpacity = opacity });
                    commands.Add(new(bounds,bounds,Label(caption.Text,12,theme.Foreground)
                        with { Alignment=Alignment.Center, CaptionAdvance=caption.Advance }) { GroupOpacity = opacity });
                    left += bounds.Width + gap;
                }
            }
        }
    }

    public static int Weight(GameplayStyleData? style) => style?.FontWeight switch
    {
        "Thin" => 100, "ExtraLight" => 200, "Light" => 300, "Medium" => 500, "SemiBold" => 600,
        "Bold" => 700, "ExtraBold" => 800, "Black" => 900, _ => 400
    };

    // Mirror WPF alignment including one-sided margins on centred elements.
    public static Rect Geometry(GameplayStyleData s)
    {
        double x = s.HorizontalAlignment switch
        { "right" => 1280-s.Width-s.X, "center" => (1280-s.Width+s.X)/2, _ => s.X };
        double y = s.VerticalAlignment switch
        { "bottom" => 720-s.Height-s.Y, "center" => (720-s.Height+s.Y)/2, _ => s.Y };
        return new(x,y,s.HorizontalAlignment == "stretch" ? Math.Max(0,1280-2*s.X) : s.Width,
            s.VerticalAlignment == "stretch" ? Math.Max(0,720-2*s.Y) : s.Height);
    }

    public static uint Color(string value)
    {
        var hex = value.AsSpan().TrimStart('#');
        if (hex.Length is not (6 or 8)) throw new NotSupportedException("color: " + value);
        uint color = uint.Parse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        return hex.Length == 6 ? color | 0xFF000000 : color;
    }
}
