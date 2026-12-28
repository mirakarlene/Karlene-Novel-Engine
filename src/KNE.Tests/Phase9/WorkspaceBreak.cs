// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

#if KNE_LIDARA_PLAYTEST
using KNE.Editor.UI;
using KNE.Graphics.Sdl;

namespace KNE.Tests.Phase9;

internal sealed partial class WorkspaceHost
{
    private BreakSheet? breakSheet;
    private FormSheet? suspendedSheet;
    private string? suspendedFocus;

    // The topmost dialog owns the break, even if it is itself a confirmation.
    // Keep its control tree alive, but suspend both SDL input and UI Automation
    // through the existing Modal identity check until the break has ended.
    private async Task PauseModalAsync(BrowserHost owner)
    {
        var clock=workspace.SessionClock;
        var panel=owner.Panel;
        var focus=panel.Focused;
        panel.Cancel();
        double scale=panel.View.Projection.Scale;
        const int width=470,height=210;
        var sheet=new BreakSheet(panel.Sheet!.Colors,Host.Minimize,workspace.EndSessionBreak)
            { NextFocus="minimize", Countdown=clock.Countdown };
        using var pause=owner.OpenModal(sheet,new((int)Math.Ceiling(width*scale),
            (int)Math.Ceiling(height*scale),96*scale),width,height);
        if(interactive) DialogArea.Place(owner.Handle,pause.Handle);
        else pause.SimulationDpi=96*scale;
        pause.ShellInput=input=>input.Action==WindowAction.Close;
        pause.Enabled=()=>clock.IsOnBreak && !disposed && !workspace.ShellClosed;
        Modal=pause;
        try
        {
            pause.Draw();
            if(interactive) pause.Visible(true);
            while(!disposed && !workspace.ShellClosed && clock.IsOnBreak)
            {
                Host.Pump();
                // Discard inputs sent to the disabled owner during the break.
                // Never let a queued Enter confirm an operation afterwards.
                owner.Pump();
                pause.Pump();
                if(!clock.IsOnBreak) break;
                if(sheet.Countdown!=clock.Countdown)
                {
                    sheet.Countdown=clock.Countdown;
                    pause.Panel.Layout();
                }
                pause.Draw();
                await Task.Delay(16);
            }
            if(!disposed && !workspace.ShellClosed) owner.Pump();
        }
        finally
        {
            Modal=owner;
            if(!disposed && !workspace.ShellClosed && focus!=null && panel.Focused!=focus)
                panel.Focus(focus);
        }
    }

    // Always use the editor's monotonic clock. The SDL and WPF pumps can
    // run at very different rates and must never both advance the interval.
    private void SyncBreak()
    {
        if(disposed || !Active || workspace.ShellClosed) return;
        var clock=workspace.SessionClock;
        var panel=Host.Panel;
        if(clock.IsOnBreak)
        {
            if(breakSheet==null)
            {
                if(Modal!=null) return;
                suspendedSheet=panel.Sheet;
                suspendedFocus=panel.Focused;
                breakSheet=new(suspendedSheet?.Colors ?? CreationColors,Host.Minimize,workspace.EndSessionBreak)
                { NextFocus="minimize", Countdown=clock.Countdown };
                panel.PresentForm(breakSheet);
            }
            else if(breakSheet.Countdown!=clock.Countdown)
            {
                breakSheet.Countdown=clock.Countdown;
                panel.Layout();
            }
        }
        else if(breakSheet!=null)
        {
            breakSheet=null;
            panel.PresentForm(suspendedSheet);
            if(suspendedFocus!=null) panel.Focus(suspendedFocus);
            suspendedSheet=null;
            suspendedFocus=null;
        }
    }
}
#endif
