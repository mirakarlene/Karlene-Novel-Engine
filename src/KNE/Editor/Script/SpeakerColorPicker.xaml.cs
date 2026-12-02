// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace KNE;

public partial class SpeakerColorPicker : UserControl
{
    private Color color;
    private double saturation, brightness;
    private bool updating, dragging;
    private readonly SpeakerColorFormatPreference formatPreference;

    internal event Action<string>? ColorApplied;
    internal event Action? EditCancelled;

    public SpeakerColorPicker() : this(SpeakerColorFormatPreference.Shared) { }

    internal SpeakerColorPicker(SpeakerColorFormatPreference formatPreference)
    {
        this.formatPreference = formatPreference;
        InitializeComponent();
        HexInput.TextChanged += (_, _) => ReadHex();
        RedInput.TextChanged += (_, _) => ReadChannels();
        GreenInput.TextChanged += (_, _) => ReadChannels();
        BlueInput.TextChanged += (_, _) => ReadChannels();
        HueInput.ValueChanged += (_, _) => { if (!updating) ChangeTone(); };
        ToneArea.Background = Brushes.Transparent;
        ToneArea.SizeChanged += (_, _) => MoveMarker();
        ToneArea.MouseLeftButtonDown += (_, args) =>
        {
            dragging = ToneArea.CaptureMouse();
            SelectTone(args.GetPosition(ToneArea));
            args.Handled = true;
        };
        ToneArea.MouseMove += (_, args) => { if (dragging) SelectTone(args.GetPosition(ToneArea)); };
        ToneArea.MouseLeftButtonUp += (_, args) =>
        {
            if (!dragging) return;
            SelectTone(args.GetPosition(ToneArea));
            ToneArea.ReleaseMouseCapture();
            args.Handled = true;
        };
        ToneArea.LostMouseCapture += (_, _) => dragging = false;
        ApplyColorButton.Click += (_, _) =>
        {
            if (!ApplyColorButton.IsEnabled) return;
            bool useRgb = OutputFormat.SelectedIndex == 1;
            formatPreference.Remember(useRgb);
            ColorApplied?.Invoke(useRgb ? $"rgb({color.R}, {color.G}, {color.B})" : FormatHex(color));
        };
        CancelColorButton.Click += (_, _) => EditCancelled?.Invoke();
        PreviewKeyDown += (_, args) =>
        {
            if (args.Key != Key.Escape || OutputFormat.IsDropDownOpen) return;
            EditCancelled?.Invoke();
            args.Handled = true;
        };
    }

    internal void Edit(string value)
    {
        updating = true;
        HueInput.Value = 0;
        bool usesRgb = value.TrimStart().StartsWith("rgb(", StringComparison.OrdinalIgnoreCase);
        OutputFormat.SelectedIndex = formatPreference.PreferRgb(usesRgb) ? 1 : 0;
        ApplyRgb(InlineText.TryParseRgbColor(value, out string hex) ? (Color)ColorConverter.ConvertFromString(hex) : Colors.White);
    }

    internal void FocusColorInput() => HexInput.Focus();

    private void ReadHex()
    {
        if (updating) return;
        string text = HexInput.Text;
        if (!text.StartsWith('#') || !InlineText.TryParseRgbColor(text, out string hex))
        {
            SetError("Введите HEX в формате #RRGGBB.");
            return;
        }
        OutputFormat.SelectedIndex = 0;
        ApplyRgb((Color)ColorConverter.ConvertFromString(hex), keepHex: true);
    }

    private void ReadChannels()
    {
        if (updating) return;
        if (!ReadChannel(RedInput, out byte r) || !ReadChannel(GreenInput, out byte g) || !ReadChannel(BlueInput, out byte b))
        {
            SetError("Введите целые числа от 0 до 255 в полях RGB.");
            return;
        }
        OutputFormat.SelectedIndex = 1;
        ApplyRgb(Color.FromRgb(r, g, b), keepChannels: true);

        static bool ReadChannel(TextBox input, out byte value) => byte.TryParse(input.Text, NumberStyles.None, CultureInfo.InvariantCulture, out value);
    }

    private void SetError(string message)
    {
        InputError.Text = message;
        InputError.Visibility = message.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        ApplyColorButton.IsEnabled = message.Length == 0;
    }

    private void ApplyRgb(Color value, bool keepHex = false, bool keepChannels = false)
    {
        double brightest = Math.Max(value.R, Math.Max(value.G, value.B));
        double range = brightest - Math.Min(value.R, Math.Min(value.G, value.B));
        brightness = brightest / 255;
        saturation = brightest == 0 ? 0 : range / brightest;
        updating = true;
        if (range > 0)
        {
            double hue = brightest == value.R ? (value.G - value.B) / range
                : brightest == value.G ? 2 + (value.B - value.R) / range
                : 4 + (value.R - value.G) / range;
            HueInput.Value = (hue * 60 + 360) % 360;
        }
        Refresh(value, keepHex, keepChannels);
    }

    private void SelectTone(Point point)
    {
        if (ToneArea.ActualWidth == 0 || ToneArea.ActualHeight == 0) return;
        saturation = Math.Clamp(point.X / ToneArea.ActualWidth, 0, 1);
        brightness = Math.Clamp(1 - point.Y / ToneArea.ActualHeight, 0, 1);
        ChangeTone();
    }

    private void ChangeTone()
    {
        updating = true;
        Refresh(FromHsv(HueInput.Value, saturation, brightness));
    }

    private void Refresh(Color value, bool keepHex = false, bool keepChannels = false)
    {
        color = value;
        if (!keepHex) HexInput.Text = FormatHex(value);
        if (!keepChannels)
        {
            RedInput.Text = value.R.ToString(CultureInfo.InvariantCulture);
            GreenInput.Text = value.G.ToString(CultureInfo.InvariantCulture);
            BlueInput.Text = value.B.ToString(CultureInfo.InvariantCulture);
        }
        ColorSample.Background = new SolidColorBrush(value);
        HueFill.Background = new SolidColorBrush(FromHsv(HueInput.Value, 1, 1));
        MoveMarker();
        SetError("");
        updating = false;
    }

    private void MoveMarker()
    {
        double x = saturation * ToneArea.ActualWidth, y = (1 - brightness) * ToneArea.ActualHeight;
        Canvas.SetLeft(ToneMarker, x - ToneMarker.Width / 2);
        Canvas.SetTop(ToneMarker, y - ToneMarker.Height / 2);
        Canvas.SetLeft(ToneMarkerOutline, x - ToneMarkerOutline.Width / 2);
        Canvas.SetTop(ToneMarkerOutline, y - ToneMarkerOutline.Height / 2);
    }

    private static string FormatHex(Color value) => $"#{value.R:X2}{value.G:X2}{value.B:X2}";

    private static Color FromHsv(double hue, double saturation, double brightness)
    {
        double sector = hue % 360 / 60;
        double chroma = saturation * brightness, secondary = chroma * (1 - Math.Abs(sector % 2 - 1));
        var (red, green, blue) = (int)sector switch
        {
            0 => (chroma, secondary, 0d), 1 => (secondary, chroma, 0d), 2 => (0d, chroma, secondary),
            3 => (0d, secondary, chroma), 4 => (secondary, 0d, chroma), _ => (chroma, 0d, secondary)
        };
        double offset = brightness - chroma;
        byte Channel(double value) => (byte)Math.Clamp(Math.Round((value + offset) * 255), 0, 255);
        return Color.FromRgb(Channel(red), Channel(green), Channel(blue));
    }
}

internal sealed class SpeakerColorFormatPreference(string path)
{
    internal static SpeakerColorFormatPreference Shared { get; } = new(
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "KNE", "speaker-color-format.txt"));
    private readonly object gate = new();
    private bool? useRgb;

    internal bool PreferRgb(bool fallback)
    {
        lock (gate)
        {
            if (useRgb is bool current) return current;
            try
            {
                var file = new FileInfo(path);
                if (file.Exists && file.Length == 3)
                    useRgb = File.ReadAllText(path) switch { "rgb" => true, "hex" => false, _ => null };
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            { EngineDiagnostics.Trace("Палитра реплики", error.Message); }
            return useRgb ?? fallback;
        }
    }

    internal void Remember(bool rgb)
    {
        lock (gate)
        {
            if (useRgb == rgb) return;
            string fullPath = Path.GetFullPath(path);
            string staged = fullPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
                try
                {
                    File.WriteAllText(staged, rgb ? "rgb" : "hex");
                    File.Move(staged, fullPath, overwrite: true);
                }
                finally { File.Delete(staged); }
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            { EngineDiagnostics.Trace("Палитра реплики", error.Message); }
            useRgb = rgb;
        }
    }
}
