// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Diagnostics;
using KNE.Editor.UI;

namespace KNE;

internal sealed partial class Workspace
{
    private void Export()
    {
        var settings=ProjectBuildSettingsStore.Load(Root);
        if (settings.BuildShell!="lidara") throw new InvalidDataException("В «Параметрах проекта» откройте «Релизный билд» и выберите Lidara.UI в поле «Оболочка сборки».");
        var analysis=CheckProject();
        var sheet=new ReleaseSheet(analysis.Findings.Select(f=>
        {
            string location=f.File;
            if(f.Line is {} line) location+=$" · строка {line}";
            if(f.BlockId is {} id) location+=$" · блок {id}";
            return new ReviewFinding(f.Severity switch {
                ProjectDiagnosticSeverity.Error=>FindingLevel.Error,
                ProjectDiagnosticSeverity.Warning=>FindingLevel.Warning,
                _=>FindingLevel.Information },f.Code,location,f.Message);
        }).ToArray(),Colors){NextFocus="cancel"};
        if (Dialog(sheet,680,480,470,330)!="continue" || !sheet.CanBuild) return;
        var project=Current();
        var storage=Storage;
        var build=Run("Сборка релиза…",token=>new GameBuildExporter().BuildReleaseAsync(project,settings,storage,null,token));
        Panel.Status="Релиз собран · "+(build.Package??build.Directory);
        Panel.Layout();
    }

    private void RunProject()
    {
        var settings=ProjectBuildSettingsStore.Load(Root);
        SaveAll();
        if (settings.TestMode=="vm") { Launch(null,false); return; }
        if (settings.BuildShell!="lidara") throw new InvalidDataException("В «Параметрах проекта» откройте «Релизный билд» и выберите Lidara.UI в поле «Оболочка сборки».");
        var project=Current();
        var test=settings with {GameId=settings.GameId==""?Guid.NewGuid().ToString("N"):settings.GameId};
        var build=Run("Сборка тестового EXE…",token=>new GameBuildExporter().BuildAsync(project,test,test.TestPath,true,token:token));
        var start=new ProcessStartInfo(build.Executable) { WorkingDirectory=build.Directory,UseShellExecute=false };
        if (settings.TestMode=="remote_debug") Attach(project,start);
        try
        {
            var process=Process.Start(start)??throw new IOException("Не удалось запустить тестовый EXE.");
            TrackGame(process,standalone:true);
        }
        catch
        {
            if (settings.TestMode=="remote_debug") { CloseDebug(); Mount(); }
            throw;
        }
    }
}
