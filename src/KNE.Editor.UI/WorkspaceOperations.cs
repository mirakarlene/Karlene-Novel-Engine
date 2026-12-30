// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using Lidara.UI.Core;

namespace KNE.Editor.UI;

internal sealed record FindingRow(string Level,string Code,string Location,string Message);
internal sealed record AnalysisPage(string Id,string Summary,FindingRow[] Rows);

internal sealed partial class BrowserPanel
{
    internal AnalysisPage? Analysis { get; private set; }
    internal bool ShowingAnalysis { get; private set; }
    internal bool Running { get; private set; }
    private bool canCancel;
    private string? previousFocus;
    private int firstFinding,findingPage,finding;
    private string FindingKey(int index) => $"finding/{Analysis!.Id}/{index}";

    internal void PresentAnalysis(AnalysisPage? page)
    {
        if (page != Analysis) firstFinding = finding = firstTab = 0;
        Analysis = page;
        ShowingAnalysis = page != null;
        if (ShowingAnalysis) { Testing=null; Code=null; Debug=null; Scenes = null; Extension = null; }
        Cancel();
        Layout();
        if (ShowingAnalysis)
        {
            if (Running) previousFocus = "findings";
            else Focus("findings");
        }
    }

    internal void Progress(bool running,string status,bool cancellable)
    {
        if (Running == running && Status == status && canCancel == cancellable) return;
        if (!Running && running)
        {
            previousFocus = Focused;
            Cancel();
        }
        Running = running;
        Status = status;
        canCancel = cancellable;
        Layout();
        if (!running && previousFocus != null) Focus(previousFocus);
    }

    internal string WorkTime { get; set; }="";
    private void StatusLine(double w,double h)
    {
        string prefix = !Running && Extension == null && !ShowingAnalysis && Scenes == null ? "Файлов: "+Model.Count+"  " : "";
        double width = canCancel ? w-124 : w;
        string text = WorkTime+prefix+Status;
        parts.Add(Node("status",new(0,h-26,width,24),Fit(text.ReplaceLineEndings(" "),width),"status",name:text,color:Muted));
        if (canCancel) ActionButton("cancel","Отменить",w-114,h-32,114,30);
    }

    private void Findings(UiRect r)
    {
        var page = Analysis!;
        parts.Add(Node("summary",new(r.X+10,r.Y+6,r.Width-20,28),page.Summary,"status"));
        const int pitch = 56;
        var list = new UiRect(r.X,r.Y+40,r.Width,r.Height-40);
        findingPage = Math.Max(1,(int)(list.Height/pitch));
        firstFinding = Offset(firstFinding,findingPage,page.Rows.Length,-1);
        var rows = new List<UiElement>();
        for (int i=firstFinding;i<Math.Min(page.Rows.Length,firstFinding+findingPage);i++)
        {
            int index = i;
            var row = page.Rows[i];
            string title = $"{row.Level} {row.Code} · {row.Location}";
            double width = list.Width-36;
            rows.Add(Node(FindingKey(i),new(0,(i-firstFinding)*pitch,list.Width-12,pitch-2),
                role:"row",name:title+" · "+row.Message,skip:true,selected:i == finding,
                fill:i == finding ? Selected : Surface,click:() => OpenFinding(index),children:[
                    Node("location",new(10,4,width,21),Fit(title,width),color:Accent),
                    Node("message",new(10,28,width,21),Fit(row.Message.ReplaceLineEndings(" "),width))]));
        }
        AddList("findings","Диагностика проекта",list,rows,firstFinding,findingPage,page.Rows.Length);
    }

    private void OpenFinding(int index)
    {
        finding = index;
        Focus("findings");
        Command!("finding",FindingKey(index));
    }

    private void FindingKeyDown(UiKey key)
    {
        int count = Analysis!.Rows.Length;
        if (count == 0) return;
        if (key is UiKey.Enter or UiKey.Space) { OpenFinding(finding); return; }
        finding = Math.Clamp(key switch
        {
            UiKey.Down => finding+1, UiKey.Up => finding-1,
            UiKey.PageDown => finding+findingPage, UiKey.PageUp => finding-findingPage,
            UiKey.Home => 0, UiKey.End => count-1, _ => finding
        },0,count-1);
        firstFinding = Offset(firstFinding,findingPage,count,finding);
        Layout();
    }
}
