// SPDX-FileCopyrightText: 2026 Творческая группа Lidara InDev
// SPDX-License-Identifier: MIT

using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows.Automation;
using Lidara.UI.Core;
using Lidara.UI.Platform.Windows;
using Lidara.UI.Skia;
using SkiaSharp;

namespace Lidara.UI.WindowsProbe;

internal sealed partial class Probe : Form
{
    private sealed class Box : UiComponent<UiVisual>
    {
        protected override UiVisual Describe() => Parameters;
    }

    private static UiElement Item(string key, UiVisual visual, params UiElement[] children) =>
        UiElement.Create<Box, UiVisual>(key, visual, children);

    private readonly UiEditor editor = new("A");
    private readonly UiEditor secret = new("sample", password: true);
    private readonly UiRoot root;
    private readonly SkiaReceiver receiver;
    private WindowsBridge? bridge;
    private SKSurface? surface;
    private int calls;
    private int result = 1;

    private readonly bool interactive;

    private Probe(bool interactive)
    {
        Text = "Lidara.UI automation probe";
        this.interactive = interactive;
        ShowInTaskbar = interactive;
        if (!interactive) Opacity = 0;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new(420, 320);
        receiver = new(() => surface) { ResolveBidi = WindowsBidi.Resolve };
        root = new(receiver, receiver);
        root.Input.Invoked += _ => { calls++; Build(); };
        Build();
        if (interactive)
        {
            Shown += (_, _) =>
            {
                bridge = new WindowsBridge(Handle, root, action => BeginInvoke(action), Render);
                ClientSize = new(420 * DeviceDpi / 96, 320 * DeviceDpi / 96);
                ResizeTarget();
            };
            ClientSizeChanged += (_, _) => ResizeTarget();
            DpiChanged += (_, _) => ResizeTarget();
            LocationChanged += (_, _) => bridge?.Publish();
            FormClosing += (_, _) => { result = 0; Disconnect(); };
        }
        else Shown += Run;
    }

    private void Build()
    {
        var items = new List<UiElement>
        {
            Item("entry", new(new(Height: 50, Padding: 4), Semantics: new(Name: "Input"), HitTest: true,
                Text: new("", 18, 0xff000000, Wrap: true), Outline: 0xffbbbbbb, Editor: editor, FocusColor: 0xff224466)),
            Item("secret", new(new(Height: 40), Semantics: new(Name: "Password"), HitTest: true,
                Text: new("", 16, 0xff000000), Editor: secret, Outline: 0xffbbbbbb, FocusColor: 0xff224466)),
            Item("disabled", new(new(Height: 40), Semantics: new("button", "Disabled", Disabled: true), HitTest: true, Text: new("Disabled", 16, 0xff666666))),
            Item("status", new(new(Height: 40), Semantics: new("status", $"Count {calls}"), Text: new($"Count {calls}", 16, 0xff222222))),
            // Materialize just one row. Recycle the slot after activation with
            // a new key so an external client cannot mistake it for the old item.
            Item($"row-{calls}", new(new(Height: 30), Semantics: new("row", $"Row {calls}"),
                Text: new($"Row {calls}", 16, 0xff222222)))
        };
        if (calls < 2)
            items.Add(Item("action", new(new(Height: 50), Semantics: new("button", "Next"), HitTest: true,
                Fill: 0xff449922, Text: new("→", 16, 0xff000000), FocusColor: 0xff002244)));
        root.SetContent(Item("root", new(new(UiFlow.Column), Fill: 0xffffffff), items.ToArray()));
    }

    private void Render()
    {
        if (bridge == null || surface == null) return;
        if (root.TryPresent() && interactive) Invalidate();
        bridge.Publish();
    }

    protected override bool IsInputKey(Keys keyData) => interactive &&
        (keyData & Keys.KeyCode) is Keys.Tab or Keys.Enter or Keys.Escape or Keys.Left or Keys.Right or Keys.Up or Keys.Down ||
        base.IsInputKey(keyData);

    private void ResizeTarget()
    {
        if (bridge == null) return;
        surface?.Dispose();
        surface = null;
        if (WindowState == FormWindowState.Minimized || ClientSize.Width == 0 || ClientSize.Height == 0)
        {
            root.SetViewport(default);
            bridge.Publish();
            return;
        }
        surface = SKSurface.Create(new SKImageInfo(ClientSize.Width, ClientSize.Height, SKColorType.Bgra8888));
        root.SetViewport(new(ClientSize.Width, ClientSize.Height, DeviceDpi));
        root.InvalidateSurface();
        Render();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (!interactive || surface == null) return;
        // Only this diagnostic host borrows raster memory for GDI. Both
        // wrappers are disposed before the surface can be resized.
        using var pixmap = surface.PeekPixels();
        using var bitmap = new Bitmap(pixmap.Width, pixmap.Height, pixmap.RowBytes,
            System.Drawing.Imaging.PixelFormat.Format32bppPArgb, pixmap.GetPixels());
        e.Graphics.DrawImageUnscaled(bitmap, 0, 0);
    }

    protected override void WndProc(ref Message m)
    {
        if (bridge != null && bridge.Handle(m.Msg, m.WParam, m.LParam, out var value)) { m.Result = value; return; }
        base.WndProc(ref m);
    }

    private async void Run(object? sender, EventArgs args)
    {
        try
        {
            surface = SKSurface.Create(new SKImageInfo(ClientSize.Width, ClientSize.Height));
            root.SetViewport(new(ClientSize.Width, ClientSize.Height));
            bridge = new WindowsBridge(Handle, root, action => BeginInvoke(action), Render);
            Render();
            var mixed = receiver.Shape("אבג (123) ABC", 16, double.PositiveInfinity);
            Check(mixed.Clusters.Any(c => c.RightToLeft) &&
                mixed.Clusters.Where(c => c.Start is >= 5 and <= 7).Select(c => c.Start).SequenceEqual([5, 6, 7]),
                "bidirectional numeric run");
            var origin = PointToScreen(Point.Empty);
            var info = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false, CreateNoWindow = true };
            if (Path.GetFileNameWithoutExtension(info.FileName).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
                info.ArgumentList.Add(typeof(Probe).Assembly.Location);
            foreach (var arg in new[] { "client", Handle.ToString(), origin.X.ToString(), origin.Y.ToString() })
                info.ArgumentList.Add(arg);
            using var client = Process.Start(info)!;
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(25));
            try { await client.WaitForExitAsync(deadline.Token); }
            catch (OperationCanceledException) { if (!client.HasExited) client.Kill(); throw; }
            if (client.ExitCode != 0 || calls != 2 || editor.Value != "InputЖ") throw new Exception("Client failed.");
            Console.WriteLine($"Window: {DeviceDpi} DPI, two actions, text committed.");
            result = 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); }
        finally
        {
            Disconnect();
            Close();
        }
    }

    private void Disconnect()
    {
        bridge?.Dispose();
        bridge = null;
        root.Dispose();
        receiver.Dispose();
        surface?.Dispose();
        surface = null;
    }

    private void CaptureFrames(string folder)
    {
        Opacity = 0;
        ShowInTaskbar = false;
        Shown += (_, _) =>
        {
            Directory.CreateDirectory(folder);
            root.Input.Key(UiKey.Tab);
            foreach (int width in new[] { 420, 320 })
            {
                ClientSize = new(width * DeviceDpi / 96, 320 * DeviceDpi / 96);
                Render();
                using var capture = new Bitmap(Width, Height);
                DrawToBitmap(capture, new Rectangle(Point.Empty, Size));
                capture.Save(Path.Combine(folder, $"probe-{width}.png"));
            }
            BeginInvoke(Close);
        };
    }

    [LibraryImport("user32.dll", EntryPoint = "PostMessageW")]
    private static partial int Post(nint hwnd, uint message, nint wParam, nint lParam);

    private static void Check(bool success, string label)
    {
        if (!success) throw new Exception(label);
    }

    private static void Until(Func<bool> ready, string label)
    {
        if (!SpinWait.SpinUntil(ready, 6000)) throw new TimeoutException(label);
    }

    private static int Client(string[] args)
    {
        nint hwnd = nint.Parse(args[1], CultureInfo.InvariantCulture);
        var window = AutomationElement.FromHandle(hwnd);
        AutomationElement? Find(string key) => window.FindFirst(TreeScope.Children,
            new PropertyCondition(AutomationElement.AutomationIdProperty, key));
        var field = Find("entry") ?? throw new Exception("Missing UIA field.");
        Check(field.Current.Name == "Input" && field.Current.ControlType == ControlType.Edit, "field semantics");
        var rect = field.Current.BoundingRectangle;
        Check(rect.X == int.Parse(args[2]) && rect.Y == int.Parse(args[3]) &&
            rect.Width == 420 && rect.Height == 50, $"field screen bounds {rect}");
        var password = Find("secret")!;
        Check(password.Current.IsPassword && !password.TryGetCurrentPattern(ValuePattern.Pattern, out _), "password");
        Check(!Find("disabled")!.Current.IsEnabled, "disabled");
        Check(Find("row-0")!.Current.ControlType == ControlType.ListItem, "list item");
        var button = Find("action")!;
        Check(button.Current.Name == "Next" && button.Current.ControlType == ControlType.Button, "icon button");
        var invoke = (InvokePattern)button.GetCurrentPattern(InvokePattern.Pattern);
        var edit = (ValuePattern)field.GetCurrentPattern(ValuePattern.Pattern);
        Check(edit.Current.Value == "A", "field value");
        using var fieldChanged = new ManualResetEventSlim();
        using var notified = new ManualResetEventSlim();
        Automation.AddAutomationPropertyChangedEventHandler(field, TreeScope.Element, (_, e) =>
        {
            if (e.Property == ValuePattern.ValueProperty) fieldChanged.Set();
        }, ValuePattern.ValueProperty);
        Automation.AddAutomationEventHandler(AutomationElementIdentifiers.LiveRegionChangedEvent,
            Find("status")!, TreeScope.Element, (_, _) => notified.Set());
        edit.SetValue("Input");
        Until(() => edit.Current.Value == "Input", "set value");
        Check(fieldChanged.Wait(4000), "value notification");
        // Target only our own host HWND. Do not send global keystrokes or alter the clipboard.
        Post(hwnd, 0x0201, 1, (20 << 16) | 200);
        Post(hwnd, 0x0202, 0, (20 << 16) | 200);
        Until(() => field.Current.HasKeyboardFocus, "pointer focus");
        Post(hwnd, 0x0102, 'Ж', 0);
        Until(() => edit.Current.Value == "InputЖ", "WM_CHAR");
        Post(hwnd, 0x0100, 9, 0);
        Until(() => password.Current.HasKeyboardFocus, "tab navigation");
        button.SetFocus();
        Until(() => button.Current.HasKeyboardFocus, "focus action");
        Post(hwnd, 0x0100, 13, 0);
        Until(() => Find("status")?.Current.Name == "Count 1", "keyboard activation");
        Check(notified.Wait(4000), "live region notification");
        Check(Find("row-0") == null && Find("row-1")?.Current.Name == "Row 1", "recycled list item");
        Automation.RemoveAllEventHandlers();
        invoke.Invoke();
        Until(() => Find("action") == null, "removed node");
        try { invoke.Invoke(); }
        catch (ElementNotAvailableException) { }
        catch (InvalidOperationException) { }
        Check(Find("status")!.Current.Name == "Count 2", "stale action");
        Console.WriteLine("External UIA: names, roles, value, bounds, password, focus, invoke and removal verified.");
        return 0;
    }

    [STAThread]
    public static int Main(string[] args)
    {
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        if (args.Length != 0 && args[0] == "client")
        {
            try { return Client(args); }
            catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
        }
        using var form = new Probe(args is ["--interactive"] or ["--capture", _]);
        if (args is ["--capture", var folder]) form.CaptureFrames(folder);
        Application.Run(form);
        return form.result;
    }
}
