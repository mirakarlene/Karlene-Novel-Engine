// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Reflection;
using System.Runtime.InteropServices;
using KNE;
using KNE.Editor.UI;

namespace Kne.EditorRecovery;

internal static partial class Recovery
{
    [DllImport("user32",CharSet=CharSet.Unicode)]
    private static extern nint FindWindowW(string? className,string title);
    [DllImport("user32")]
    private static extern uint GetWindowThreadProcessId(nint hwnd,out uint pid);

    private static void Settings(BrowserPanel panel,Action<string,string?> command,Action drain)
    {
        (int Theme,int Mode) Edit(bool change,bool save)
        {
            command("general.settings",null);
            var sheet=(SettingsSheet)panel.Sheet!;
            sheet.Invoke("next");
            sheet.Invoke("next");
            panel.Layout();
            var theme=sheet.Field<ChoiceValue>("theme");
            var mode=sheet.Field<ChoiceValue>("mode");
            if (change)
            {
                theme.Index=(theme.Index+1)%theme.Options.Length;
                sheet.Changed("theme");
                mode.Index=(mode.Index+1)%mode.Options.Length;
                sheet.Changed("mode");
            }
            sheet.Invoke("next");
            panel.Layout();
            Check(sheet.Page==3,"Settings pages");
            if (save)
            {
                sheet.Invoke("save");
                drain();
                Check(sheet.Status=="Настройки сохранены.",sheet.Status);
            }
            sheet.Invoke("back");
            drain();
            return (theme.Index,mode.Index);
        }
        var original=Edit(false,false);
        var draft=Edit(true,false);
        Check(original.Theme!=draft.Theme && original.Mode!=draft.Mode && Edit(false,false)==original,"Cancelled settings");
        Check(Edit(true,true)==draft && Edit(false,false)==draft && File.Exists(Workspace.PreferencesFile),"Applied settings");
        Console.WriteLine("R14 four pages, theme and accessibility cancel, apply and reopen");
    }

    private static void ImportAndBreak(Workspace app,BrowserPanel panel,string root,string folder)
    {
        const string text="label start:\n    \"Импорт\"\n";
        string input=Path.Combine(root,"input.rpy");
        File.WriteAllText(input,text);
        var converted=ScriptImportConverter.FromPathAsync(input,"imported").GetAwaiter().GetResult();
        var colors=(FormColors)typeof(Workspace).GetProperty("Colors",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(app)!;
        var sheet=new ScriptReviewSheet("input.rpy",text,converted.Code,"",colors){NextFocus="code"};
        string target=Path.Combine(folder,"game","imported.krl");
        panel.Focus("code/"+panel.Code!.Id);
        Check(panel.InCode,"Source must have focus before the modal");
        string previous=panel.Focused!;
        var dialog=typeof(Workspace).GetMethod("Dialog",BindingFlags.Instance|BindingFlags.NonPublic)!;
        string Show(Func<string?> response)=>(string)dialog.Invoke(app,[sheet,800,500,800,500,null,null,response,null])!;
        Check(Show(()=>"cancel")=="cancel" && !File.Exists(target),"Close import review");
        try
        {
            ProjectImport.WriteScriptAsync(folder,target,sheet.Code.Text,new(true)).GetAwaiter().GetResult();
            throw new Exception("Import cancellation expected");
        }
        catch(OperationCanceledException) { }
        Check(!File.Exists(target) && !Directory.EnumerateFiles(Path.GetDirectoryName(target)!,".kne-import-*").Any(),"Import files");

        // Inject elapsed time into the test clock only. The nested SDL dialog
        // must actually open, expire and return to the same draft on its own.
        var clock=(EditorSessionClock)Field(app,"work")!;
        var options=new EditorPreferences{BreakReminders=true,StrictBreak=true,BreakMinutes=60,BreakDuration=5};
        using var stop=new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var observed=Task.Run(()=>
        {
            while(!stop.IsCancellationRequested)
            {
                var hwnd=FindWindowW(null,"Пора сделать перерыв");
                if(hwnd!=0 && GetWindowThreadProcessId(hwnd,out uint pid)!=0 && pid==Environment.ProcessId) return true;
                Thread.Sleep(20);
            }
            return false;
        });
        int step=0;
        string? Reply()
        {
            if (++step==1)
            {
                sheet.Code.Replace("",true);
                sheet.Invoke("save");
                Check(sheet.Error!="","Blank import");
                sheet.Code.Replace(converted.Code,true);
                clock.Advance(TimeSpan.FromHours(1),options);
                clock.Advance(TimeSpan.FromMinutes(5)-TimeSpan.FromSeconds(2),options);
                return null;
            }
            Check(!clock.IsOnBreak && sheet.Code.Text==converted.Code,"Preserved import draft");
            return "save";
        }
        try { Check(Show(Reply)=="save","Retry"); }
        finally { stop.Cancel(); }
        Check(observed.GetAwaiter().GetResult() && panel.InCode && previous==panel.Focused,"Strict break window or focus");
        ProjectImport.WriteScriptAsync(folder,target,sheet.Code.Text,default).GetAwaiter().GetResult();
        Check(File.ReadAllText(target)==converted.Code && File.ReadAllText(input)==text,"Import result");
        // This extra script is outside the player's restricted profile.
        // Remove only this probe's generated file before resuming the game route.
        File.Delete(target);
        Console.WriteLine("R13/R14 conversion, cancellation, invalid input, strict break, focus, retry and save");
    }
}
