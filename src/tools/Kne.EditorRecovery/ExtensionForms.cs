// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using KNE;
using KNE.Editor.UI;
using KNE.Graphics.Typography;
using KNE.UI.Adapter;
using KNE.Plugins.Sdk;
using Lidara.UI.Core;

namespace Kne.EditorRecovery;

internal static partial class Recovery
{
    private static void ExportExtensions(string sample,string target,string mode)
    {
        var project=ProjectLoader.LoadProjectAsync(Path.GetFullPath(sample)).GetAwaiter().GetResult();
        var profile=new ProjectBuildSettings
        {
            BuildShell="lidara",GameId=Guid.NewGuid().ToString("N"),ReleaseMode=mode,
            SaveLocation=mode=="single_file"?"local":"appdata"
        };
        using var limit=new CancellationTokenSource(TimeSpan.FromMinutes(8));
        var exporter=new GameBuildExporter();
        GameBuildResult Publish()=>exporter.BuildAsync(project,profile,Path.GetFullPath(target),
            token:limit.Token).GetAwaiter().GetResult();
        var result=Publish();
        if (!File.Exists(result.Executable)) throw new FileNotFoundException(result.Executable);
        var folder=Path.GetDirectoryName(result.Executable)!;
        if (mode=="portable")
        {
            // Rebuilding must preserve the local installation without leaking
            // the owner's saves into the distributable archive.
            string marker=Path.Combine(Directory.CreateDirectory(Path.Combine(folder,"saves")).FullName,"owner.txt");
            using(var owner=new StreamWriter(new FileStream(marker,FileMode.CreateNew,FileAccess.Write)))
                owner.Write(profile.GameId);
            result=Publish();
            if(File.ReadAllText(marker)!=profile.GameId) throw new InvalidDataException("Lost portable save");
        }
        foreach(var name in new[]{"LICENSE","LICENSE-EXCEPTION","LICENSE-Lidara.UI","KNE-Runtime-Source.zip"})
            if(!File.Exists(Path.Combine(result.Directory,"runtime-source",name))) throw new FileNotFoundException(name);
        if(mode=="single_file")
        {
            if(Directory.GetFiles(folder).Length!=1 || result.Package!=null) throw new InvalidDataException("Single-file layout");
            Console.WriteLine("SDK v2 export OK "+result.Executable);
            return;
        }
        using var zip=System.IO.Compression.ZipFile.OpenRead(result.Package!);
        foreach (var file in Directory.GetFiles(Path.Combine(sample,"plugins")))
        {
            var entry=zip.GetEntry("project/plugins/"+Path.GetFileName(file));
            if (entry==null || entry.Length==0) throw new InvalidDataException("Missing extension "+file);
            if(Path.GetExtension(file) is ".lua" or ".cs")
            {
                using var input=entry.Open();
                Span<byte> header=new byte[8];
                input.ReadExactly(header);
                if(header.SequenceEqual("KNESRC01"u8)!=project.Engine.Security.EncryptScripts)
                    throw new InvalidDataException("Extension protection mismatch "+entry.FullName);
            }
        }
        foreach(var file in new[]{"KNE.Plugins.Host.dll","KNE.Plugins.Sdk.dll","KNE.Plugins.Sdk.Lidara.dll"})
            if(zip.GetEntry(file)==null) throw new InvalidDataException("Missing "+file);
        if (zip.Entries.Any(e=>e.Name is "owner.txt" or "KNE.Plugins.Contracts.dll" or "KNE.dll" or "PresentationFramework.dll"
            or "PresentationCore.dll" or "ICSharpCode.AvalonEdit.dll" or "System.Xaml.dll" || e.Name.EndsWith(".grant")))
            throw new InvalidDataException("Unexpected legacy host or grant in export");
        Console.WriteLine("SDK v2 export OK "+result.Executable);
    }

    // Use real fonts and retained controls, with no HWND or desktop input.
    private static void ExtensionForms()
    {
        var temp=Directory.CreateTempSubdirectory("kne-templates-");
        try
        {
            var paths=new List<string>();
            foreach (var language in new[]{".lua",".vlua",".cs"})
            {
                string source=Path.Combine(temp.FullName,"Demo"+language[1..]+language);
                paths.Add(ExtensionTemplates.Create(source,language,null));
            }
            var catalog=ExtensionCatalog.Inspect(temp.FullName,ExtensionRole.Editor,"trusted",b=>b,paths);
            ExtensionCatalog.AuthorizeAsync([catalog],new(temp.FullName,"test"),(_,_)=>Task.FromResult(true),false)
                .GetAwaiter().GetResult();
            var session=catalog.StartAsync().GetAwaiter().GetResult();
            try
            {
                if (session.EditorRegistrations.Count()!=3) throw new Exception("Registration count");
                foreach (var item in session.EditorRegistrations)
                    if (!session.DescribeAsync(item.Id,default).GetAwaiter().GetResult().Any(v=>v.Kind==ViewItemKind.Action))
                        throw new Exception("Missing button in "+item.Id);
            }
            finally { session.DisposeAsync().AsTask().GetAwaiter().GetResult(); }
            using var fonts=new TextEngine(Environment.GetFolderPath(Environment.SpecialFolder.Fonts));
            var metrics=new UiDrawing(fonts,"Segoe UI","ru");
            foreach (var (w,h) in new[]{(1100,700),(1500,950)})
            {
                using var panel=new BrowserPanel(new(),metrics,_=>{});
                var binding=new SettingsBinding(new UserSettings { ApplicationPlugins=paths },"",_=>{},"Vulkan");
                binding.Sheet.SelectPage(3);
                binding.UpdateCatalog("plugin/1");
                panel.Resize(new(w,h),binding.Sheet);
                foreach(var key in new[]{"addPlugin","createPlugin","toggle","test","plugin/1"}) Require(key);
                var sheet=new NoticeSheet(new("Расширение SDK v2",new string('Я',560),
                    NoticeIcon.Question,NoticeButtons.YesNo,"no"),binding.Sheet.Colors,true){NextFocus="no"};
                panel.Resize(new(520,300),sheet);
                Require("yes"); Require("no");
                if(panel.Focused!="no") throw new Exception("Denial focus: "+panel.Focused);
                panel.Key(UiKey.Tab,true);
                if(panel.Focused!="yes") throw new Exception("Reverse Tab: "+panel.Focused);
                panel.Key(UiKey.Tab);
                if(panel.Focused!="no") throw new Exception("Tab");
                panel.Resize(new(360,82),new PluginLanguageSheet(binding.Sheet.Colors,_=>{},true));
                foreach(var key in new[]{".cs",".lua",".vlua"}) Require(key);
                void Require(string key)
                {
                    var node=panel.Frame.Nodes.Single(n=>n.Key==key);
                    if (node.Visible.IsEmpty || node.Semantics.Role!=(key.StartsWith("plugin/")?"row":"button") || string.IsNullOrEmpty(node.Semantics.Name))
                        throw new Exception("Missing accessible button "+key);
                }
            }
            Console.WriteLine("SDK v2 templates, catalog, consent and keyboard OK");
        }
        finally { temp.Delete(true); }
    }
}
