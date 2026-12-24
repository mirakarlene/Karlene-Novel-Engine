// SPDX-FileCopyrightText: 2026 Творческая группа Lidara InDev
// SPDX-License-Identifier: MIT

using System.Diagnostics;
using System.Windows.Automation;
using Lidara.UI.Core;

namespace Lidara.Sample;

internal sealed partial class Window
{
    private static void Require(bool ok, string step)
    {
        if (!ok) throw new InvalidOperationException(step);
    }

    private async Task CheckWindow(string[] args)
    {
        if (args is ["--measure-ready"])
        {
            // Both processes use the Windows performance counter. End the
            // sample at an operable field, before serializing diagnostics.
            Require(root.Input.Key(UiKey.Tab), "Focus search");
            Render();
            var search = root.LastPresented!.Value.Nodes.Single(n => n.Key == "search");
            Require(root.Input.Focused == search.Id && !search.Visible.IsEmpty, "Search unavailable");
            long ready = Stopwatch.GetTimestamp();
            using var process = Process.GetCurrentProcess();
            Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(new
            {
                ready, process.WorkingSet64, process.PrivateMemorySize64, process.HandleCount
            }));
            return;
        }
        if (args is ["--replay", var file])
        {
            var script = System.Text.Json.JsonSerializer.Deserialize<Scenario>(File.ReadAllText(file))
                ?? throw new InvalidDataException();
            Replay(script);
            return;
        }
        if (args is not (["--check"] or ["--capture", _])) throw new ArgumentException("Expected --check or --capture directory.");
        var input = root.Input;
        UiNode Node(string key) => root.LastPresented!.Value.Nodes.Single(n => n.Key == key);
        void Key(UiKey key, bool shift = false)
        {
            Require(input.Key(key, shift), $"Key {key}");
            Render();
        }
        Replay(new("Segoe UI", "Sample ", "012", Count, 1234, "en"));
        Key(UiKey.Tab);
        Require(input.Focused == Node("search").Id, "Initial focus");
        Key(UiKey.Tab);
        Key(UiKey.End);
        Require(Node("record-10000").Semantics.Selected == true, "Last row");
        Key(UiKey.Home);
        Key(UiKey.Tab);
        input.Text("Проверка длинного имени пользователя в поле ввода");
        Render();
        Require(input.Caret != null && root.LastPresented!.Value.Commands.Any(c => c.TextOffset > 0),
            "Horizontal caret scrolling");
        Key(UiKey.Home);
        Key(UiKey.Tab);
        input.Text("123456");
        Key(UiKey.Tab);
        long toggle = input.Focused;
        foreach (var size in new[] { (820, 560), (640, 480) })
        {
            SetSize(size.Item1, size.Item2);
            foreach (bool night in new[] { false, true })
            {
                if (dark != night) Key(UiKey.Space);
                Require(input.Focused == toggle, "Focus across theme change");
                ValidateLayout();
                Capture("columns");
                Require(input.Focus(Node("open").Id), "Open button");
                Key(UiKey.Enter);
                Require(input.Focused == Node("accept").Id && !input.Allowed(toggle), "Modal scope");
                ValidateLayout();
                Capture("dialog");
                Key(UiKey.Escape);
                Require(input.Focused == Node("open").Id, "Restore focus");
                Require(input.Focus(toggle), "Theme focus");
                Render();
            }
        }
        Key(UiKey.Space);
        Console.WriteLine($"Controls: both sizes, themes and modal focus at {DeviceDpi} DPI.");
        var start = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false, CreateNoWindow = true };
        if (Path.GetFileNameWithoutExtension(start.FileName).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
            start.ArgumentList.Add(typeof(Window).Assembly.Location);
        start.ArgumentList.Add("client");
        start.ArgumentList.Add(Handle.ToString());
        using var client = Process.Start(start)!;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        try { await client.WaitForExitAsync(timeout.Token); }
        catch (OperationCanceledException) { if (!client.HasExited) client.Kill(); throw; }
        Require(client.ExitCode == 0 && saved == Count, "Automation result");

        void Capture(string view)
        {
            if (args is not ["--capture", var path]) return;
            Directory.CreateDirectory(path);
            using var image = surface!.Snapshot();
            using var data = image.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
            using var file = File.Create(Path.Combine(path, $"{view}-{ClientSize.Width}-{dark}.png"));
            data.SaveTo(file);
        }

        void ValidateLayout()
        {
            var frame = root.LastPresented!.Value;
            foreach (var node in frame.Nodes.Where(n => n.Semantics.Role != null && n.Semantics.Name != ""))
            {
                Require(node.Visible.Height + 0.1 >= node.Bounds.Height && node.Visible.Width + 0.1 >= node.Bounds.Width,
                    $"Clipped {node.Key}: {node.Visible} vs {node.Bounds}");
            }
            foreach (var draw in frame.Commands.Where(c => c.Layout != null))
            {
                var node = frame.Nodes[draw.Node];
                Require(draw.Layout!.Metrics.Height <= draw.Rect.Height + 0.1, $"Text height {node.Key}");
                if (node.Semantics.Role != "edit")
                    Require(draw.Layout.Metrics.Width <= draw.Rect.Width + 0.1, $"Text width {node.Key}");
            }
        }
    }

    private static int Client(nint hwnd)
    {
        var window = AutomationElement.FromHandle(hwnd);
        AutomationElement? Find(string key) => window.FindFirst(TreeScope.Children,
            new PropertyCondition(AutomationElement.AutomationIdProperty, key));
        object Pattern(string key, AutomationPattern pattern) => Find(key)!.GetCurrentPattern(pattern);
        void Wait(Func<bool> ready, string step) => Require(SpinWait.SpinUntil(ready, 6000), step);
        var scroll = (ScrollPattern)Pattern("records", ScrollPattern.Pattern);
        Require(scroll.Current.VerticallyScrollable && scroll.Current.VerticalViewSize < 1, "Virtual viewport");
        scroll.SetScrollPercent(-1, 100);
        Wait(() => Find("record-10000") != null && Find("record-1") == null, "Scroll to end");
        var row = (SelectionItemPattern)Pattern("record-10000", SelectionItemPattern.Pattern);
        row.Select();
        Wait(() => row.Current.IsSelected, "Select last record");
        var selection = (SelectionPattern)Pattern("records", SelectionPattern.Pattern);
        Require(selection.Current.GetSelection().Single().Current.AutomationId == "record-10000", "List selection");
        var query = (ValuePattern)Pattern("search", ValuePattern.Pattern);
        query.SetValue("10000");
        Wait(() => Find("count")?.Current.Name == "Найдено · 1", "Filter");
        var toggle = (TogglePattern)Pattern("language", TogglePattern.Pattern);
        toggle.Toggle();
        Wait(() => toggle.Current.ToggleState == ToggleState.On && Find("open")?.Current.Name == "Confirm selection", "Language");
        Require(Find("password")!.Current.IsPassword && !Find("password")!.TryGetCurrentPattern(ValuePattern.Pattern, out _),
            "Protected value");
        ((InvokePattern)Pattern("open", InvokePattern.Pattern)).Invoke();
        Wait(() => Find("accept") != null && !Find("language")!.Current.IsEnabled, "Modal isolation");
        ((InvokePattern)Pattern("accept", InvokePattern.Pattern)).Invoke();
        Wait(() => Find("saved")?.Current.Name == "Selected · 10000", "Confirmed");
        var progress = (RangeValuePattern)Pattern("time", RangeValuePattern.Pattern);
        Wait(() => progress.Current.IsReadOnly && progress.Current.Value is > 0 and < 100, "Timer");
        Console.WriteLine("Controls UIA: scroll, select, filter, toggle, password, confirm and timer verified.");
        return 0;
    }
}
