// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace KNE;

public partial class GameWindow
{
    private TranslateTransform? consoleDragOffset;

    private void UpdateDiagnosticDragHandles()
    {
        bool enabled = project.Engine.Performance.DragDiagnostics;
        StatusText.Background = enabled && detachedConsole == null ? Brushes.Transparent : null;
        StatusText.Cursor = enabled && detachedConsole == null ? Cursors.SizeAll : null;
        NoticePanel.Cursor = enabled ? Cursors.SizeAll : null;
        if (performanceOverlay != null)
        {
            performanceOverlay.IsHitTestVisible = enabled;
            performanceOverlay.Cursor = enabled ? Cursors.SizeAll : null;
        }
    }

    private static TranslateTransform EnableDiagnosticDrag(FrameworkElement panel, FrameworkElement handle,
        FrameworkElement host, Func<bool> enabled)
    {
        var offset = new TranslateTransform();
        panel.RenderTransform = offset;
        Point grabbedAt = default;
        handle.PreviewMouseLeftButtonDown += (_, args) =>
        {
            if (!enabled()) return;
            grabbedAt = args.GetPosition(handle);
            args.Handled = handle.CaptureMouse();
        };
        handle.PreviewMouseMove += (_, args) =>
        {
            if (!handle.IsMouseCaptured) return;
            if (!enabled() || args.LeftButton != MouseButtonState.Pressed) { handle.ReleaseMouseCapture(); return; }
            TrackDiagnosticPanel(panel, handle, host, offset, grabbedAt, args.GetPosition(host));
            args.Handled = true;
        };
        handle.PreviewMouseLeftButtonUp += (_, args) =>
        {
            if (!handle.IsMouseCaptured) return;
            handle.ReleaseMouseCapture();
            args.Handled = true;
        };
        void KeepPanelInClient(object sender, SizeChangedEventArgs args)
        {
            if (!enabled()) return;
            if (handle.IsMouseCaptured) TrackDiagnosticPanel(panel, handle, host, offset, grabbedAt, Mouse.GetPosition(host));
            else MoveDiagnosticPanel(panel, host, offset, default);
        }
        host.SizeChanged += KeepPanelInClient;
        panel.SizeChanged += KeepPanelInClient;
        if (!ReferenceEquals(panel, handle)) handle.SizeChanged += KeepPanelInClient;
        return offset;
    }

    private static void TrackDiagnosticPanel(FrameworkElement panel, FrameworkElement handle, FrameworkElement host,
        TranslateTransform offset, Point grabbedAt, Point pointer)
    {
        if (!host.IsAncestorOf(panel)) return;
        // The handle can move when a diagnostic label reflows or an edge-aligned panel resizes.
        MoveDiagnosticPanel(panel, host, offset, pointer - handle.TranslatePoint(grabbedAt, host));
    }

    private static void MoveDiagnosticPanel(FrameworkElement panel, FrameworkElement host, TranslateTransform offset, Vector movement)
    {
        if (!host.IsAncestorOf(panel) || panel.ActualWidth <= 0 || panel.ActualHeight <= 0) return;
        var bounds = panel.TransformToAncestor(host).TransformBounds(new Rect(panel.RenderSize));
        offset.X += Math.Clamp(movement.X, -bounds.Left, Math.Max(-bounds.Left, host.ActualWidth - bounds.Right));
        offset.Y += Math.Clamp(movement.Y, -bounds.Top, Math.Max(-bounds.Top, host.ActualHeight - bounds.Bottom));
    }
}
