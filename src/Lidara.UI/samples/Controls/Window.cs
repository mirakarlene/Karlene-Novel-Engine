// SPDX-FileCopyrightText: 2026 Творческая группа Lidara InDev
// SPDX-License-Identifier: MIT

using Lidara.UI.Core;
using Lidara.UI.Platform.Windows;
using Lidara.UI.Skia;
using SkiaSharp;

namespace Lidara.Sample;

internal sealed partial class Window : Form
{
    private readonly SKTypeface face = SKTypeface.FromFamilyName("Segoe UI");
    private readonly UiRoot root;
    private readonly SkiaReceiver receiver;
    private WindowsBridge? bridge;
    private SKSurface? surface;
    private double ScaleFactor => DeviceDpi / 96d;
    private int result;

    private Window(string[] args)
    {
        Text = "Lidara.UI";
        AutoScaleMode = AutoScaleMode.None;
        StartPosition = FormStartPosition.CenterScreen;
        DoubleBuffered = true;
        receiver = new(() => surface, typeface: face) { ResolveBidi = WindowsBidi.Resolve };
        root = new(receiver, receiver);
        if (args.Length != 0) { Opacity = 0; ShowInTaskbar = false; }
        Shown += async (_, _) =>
        {
            bridge = new(Handle, root, a => BeginInvoke(a), Render);
            SetMinimum();
            SetSize(820, 560);
            ResizeSurface();
            if (args.Length != 0)
            {
                try { await CheckWindow(args); }
                catch (Exception ex) { result = 1; Console.Error.WriteLine(ex); }
                finally { Close(); }
            }
        };
        ClientSizeChanged += (_, _) => ResizeSurface();
        DpiChanged += (_, _) => { SetMinimum(); ResizeSurface(); };
        LocationChanged += (_, _) => bridge?.Publish();
        FormClosed += (_, _) =>
        {
            timer.Dispose();
            bridge?.Dispose();
            bridge = null;
            root.Dispose();
            receiver.Dispose();
            face.Dispose();
            surface?.Dispose();
        };
        timer.Tick += (_, _) =>
        {
            if (Remaining <= TimeSpan.Zero) timer.Stop();
            Build();
            Render();
        };
    }

    private void SetMinimum() => MinimumSize = SizeFromClientSize(Pixels(640, 480));
    private Size Pixels(int w, int h) => new((int)Math.Ceiling(w * ScaleFactor), (int)Math.Ceiling(h * ScaleFactor));
    private void SetSize(int w, int h) => ClientSize = Pixels(w, h);

    private void ResizeSurface()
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
        Build();
        Render();
    }

    private void Render()
    {
        if (bridge == null || surface == null) return;
        // Entering or leaving a modal scope can change focus as the new
        // geometry is accepted. Paint the resulting focus ring before UIA.
        if (root.TryPresent()) { root.TryPresent(); Invalidate(); }
        bridge.Publish();
    }

    protected override bool IsInputKey(Keys keys) => (keys & Keys.KeyCode) is Keys.Tab or Keys.Enter or
        Keys.Escape or Keys.Left or Keys.Right or Keys.Up or Keys.Down || base.IsInputKey(keys);

    protected override void WndProc(ref Message m)
    {
        if (bridge != null && bridge.Handle(m.Msg, m.WParam, m.LParam, out var value)) { m.Result = value; return; }
        base.WndProc(ref m);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        if (surface == null) return;
        using var pixmap = surface.PeekPixels();
        using var bitmap = new Bitmap(pixmap.Width, pixmap.Height, pixmap.RowBytes,
            System.Drawing.Imaging.PixelFormat.Format32bppPArgb, pixmap.GetPixels());
        e.Graphics.DrawImageUnscaled(bitmap, 0, 0);
    }

    [STAThread]
    public static int Main(string[] args)
    {
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        if (args is ["client", var handle]) return Client(nint.Parse(handle));
        using var window = new Window(args);
        Application.Run(window);
        return window.result;
    }
}
