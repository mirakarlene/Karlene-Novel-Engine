// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

#if KNE_LIDARA_PLAYTEST
using KNE.Editor.UI;

namespace KNE.Tests.Phase9;

internal sealed partial class WorkspaceHost
{
    private BreakSheet? breakSheet;
    private FormSheet? suspendedSheet;
    private string? suspendedFocus;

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
