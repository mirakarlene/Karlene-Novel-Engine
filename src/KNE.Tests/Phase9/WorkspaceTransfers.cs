// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

#if KNE_LIDARA_PLAYTEST
using System.IO;
using Microsoft.Win32;
using KNE.Editor.UI;

namespace KNE.Tests.Phase9;

[Flags]
internal enum TransferScreens
{
    None=0, Import=1, Translation=2, Release=4, All=Import|Translation|Release
}

internal sealed partial class WorkspaceHost
{
    internal Func<string,string?>? TransferFile { get; init; }

    private async Task<string> TransferAsync(TransferForm sheet,int width,int height,int minWidth,int minHeight,
        string opener,Func<string,BrowserHost,Task<bool>>? apply=null,BrowserHost? parent=null)
    {
        var owner=parent ?? Host;
        double scale=owner.Panel.View.Projection.Scale;
        if(MinimumDialog && sheet.Resizable) (width,height)=(minWidth,minHeight);
        using var child=owner.OpenModal(sheet,new((int)(width*scale),(int)(height*scale),96*scale),minWidth,minHeight);
        if(!interactive) child.SimulationDpi=96*scale;
        if(sheet is NoticeSheet notice) child.FitHeight((int)Math.Ceiling(notice.DesiredHeight*scale));
        if(interactive) DialogArea.Place(owner.Handle,child.Handle); // Use the fitted notice size.
        int currentHeight=height;
        string? command=null;
        sheet.Send=key=>command??=key;
        child.ShellInput=_=>command!=null;
        try
        {
            await RunModalAsync(child,parent?.Panel.Sheet,opener,async ()=>
            {
                if(sheet is HelpSheet help && currentHeight!=help.DesiredHeight)
                {
                    // Back is outside the tile-sized viewport until SDL has
                    // applied the new height. Assign focus in the resized tree.
                    help.NextFocus=help.About?"back":"about";
                    currentHeight=help.DesiredHeight;
                    child.FitHeight((int)Math.Ceiling(currentHeight*scale));
                    if(interactive) DialogArea.Place(owner.Handle,child.Handle);
                }
                if(command==null) return false;
                if(command=="cancel" || apply==null) return true;
                child.Enabled=()=>false;
                try
                {
                    sheet.Error="";
                    if(await apply(command,child)) return true;
                }
                catch(OperationCanceledException) { throw; }
                catch(Exception error) { sheet.Error=error.Message; }
                finally { child.Enabled=()=>ReferenceEquals(Modal,child); }
                command=null;
                child.Panel.Layout();
                return false;
            });
            return disposed || workspace.ShellClosed ? "cancel" : command ?? "cancel";
        }
        finally { sheet.Send=_=>{}; }
    }

    internal async Task<string> NoticeAsync(Notice message,string opener,BrowserHost? parent=null)
    {
        var sheet=new NoticeSheet(message,CreationColors){NextFocus=message.Preferred ?? message.Options[0]};
        return message.Resolve(await TransferAsync(sheet,470,384,470,110,opener,parent:parent));
    }

    private Task OperationErrorAsync(string message) =>
        NoticeAsync(new("Ошибка",message,NoticeIcon.Error),Host.Panel.Focused ?? "import");

    private async Task<bool> ReviewReleaseAsync(ProjectAnalysisResult analysis)
    {
        var sheet=new ReleaseSheet(analysis.Findings.Select(f=>
        {
            string location=f.File;
            if(f.Line is {} line) location+=$" · строка {line}";
            if(f.BlockId is {} id) location+=$" · блок {id}";
            return new ReviewFinding(f.Severity switch {
                ProjectDiagnosticSeverity.Error=>FindingLevel.Error,
                ProjectDiagnosticSeverity.Warning=>FindingLevel.Warning,
                _=>FindingLevel.Information },f.Code,location,f.Message);
        }).ToArray(),CreationColors){NextFocus="cancel"};
        return await TransferAsync(sheet,680,480,470,330,"debug.build")=="continue" && sheet.CanBuild;
    }

    private async Task TranslateAsync(ProjectInfo project,IReadOnlyDictionary<string,string> sources,CancellationToken token)
    {
        var session=new TranslationSession(project,token);
        await session.LoadAsync(sources);
        token.ThrowIfCancellationRequested();
        FileTile[] formats=[
            new("TXT",".txt","≡",0xff53647b),new("Markdown",".md","M↓",0xff7166b5),
            new("JSON",".json","{}",0xff916219),new("PDF",".pdf","P",0xffae483f),new("Word",".docx","W",0xff2856ad)];
        var sheet=new TranslationSheet(ProjectTranslations.LanguageLabel(session.Original),session.Languages,formats,CreationColors)
        {
            NextFocus="language",Edit=(i,value)=>session.Rows[i].Draft.Text=value
        };
        void Refresh(bool reset) => sheet.Present(session.Language,ProjectTranslations.LanguageLabel(session.Language),
            session.Rows.Select((r,i)=>new TranslationLine(r.QuotedSource,r.Location,r.Heading,r.Entry.Key,
                new("row/"+i,r.Location,r.Draft.Text,Multiline:true))).ToArray(),reset);
        Refresh(true);
        sheet.Status=session.Status;
        await TransferAsync(sheet,1020,720,760,510,"translations",async (key,child)=>
        {
            token.ThrowIfCancellationRequested();
            switch(key)
            {
                case "select":
                    session.SelectLanguage(sheet.Language.Text);
                    Refresh(true);
                    break;
                case "save":
                    await session.SaveAsync();
                    break;
                case "import":
                    var open=new OpenFileDialog { Filter="Переводы (*.json;*.docx)|*.json;*.docx", InitialDirectory=project.Path };
                    string? path=TransferFile!=null ? TransferFile(key) : open.ShowDialog()==true ? open.FileName : null;
                    if(path==null) return false;
                    await session.ImportAsync(path);
                    Refresh(false);
                    break;
                default:
                    bool translate=key.StartsWith("target/");
                    var format=formats[int.Parse(key.Split('/')[1])];
                    var save=new SaveFileDialog { Filter=format.Title+"|*"+format.Extension,DefaultExt=format.Extension,
                        FileName="texts-"+(translate?session.Language:session.Original)+format.Extension,InitialDirectory=project.Path };
                    string? output=TransferFile!=null ? TransferFile(key) : save.ShowDialog()==true ? save.FileName : null;
                    if(output==null) return false;
                    await session.ExportAsync(output,format.Extension,translate);
                    break;
            }
            sheet.Status=session.Status;
            return false;
        });
    }
}
#endif
