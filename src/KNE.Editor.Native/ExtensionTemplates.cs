// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Text;
using KNE.Editor.UI;
using KNE.Plugins.Sdk;

namespace KNE;

internal sealed partial class Workspace
{
    private void CreateExtension(SettingsBinding binding)
    {
        string? choice=null;
        var language=Dialog(new PluginLanguageSheet(Colors,id=>choice=id,visual:true),360,82,response:()=>choice);
        if (language is not (".cs" or ".lua" or ".vlua")) return;
        if (PickFile(window.Handle,"Создать расширение SDK v2","Исходник|*"+language,"Demo"+language) is not {} path) return;
        var manifest=ExtensionTemplates.Create(path,language,session.Project?.Root);
        if (session.Project!=null && Path.GetDirectoryName(manifest)!.Equals(Path.Combine(Root,"plugins"),StringComparison.OrdinalIgnoreCase))
        {
            // A project manifest resolves its source from the project root.
            // Treating it as a global would both change that base and register it twice.
            ReloadCatalog(binding.Snapshot());
            binding.Sheet.Status="Расширение проекта создано.";
        }
        else binding.UpdateCatalog("addPlugin",manifest);
    }
}

internal static class ExtensionTemplates
{
    internal static string Create(string path,string language,string? project)
    {
        if (language is not (".cs" or ".lua" or ".vlua") || !Path.GetExtension(path).Equals(language,StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Расширение файла должно соответствовать языку.");
        string directory=Path.GetDirectoryName(path)!;
        bool local=project!=null && Path.Combine(PathSafety.NormalizeDirectory(project),"plugins")
            .Equals(directory,StringComparison.OrdinalIgnoreCase);
        var name=Path.GetFileNameWithoutExtension(path);
        string id="plugin_"+Guid.NewGuid().ToString("N");
        string file=Path.ChangeExtension(path,".kneplugin.json");
        using var stream=typeof(ExtensionTemplates).Assembly.GetManifestResourceStream(
            language==".cs"?"Templates.Demo.cs":"Templates.LuaDemo.lua")!;
        using var reader=new StreamReader(stream);
        string source=reader.ReadToEnd();
        if (language==".vlua") source=VisualLuaCompiler.ParseSource(source).Serialize();
        var manifest=new ExtensionManifest(2,id,(local?"plugins/":"")+Path.GetFileName(path),
            [new(id+".tab",ExtensionKind.EditorTab,ViewMode.Declarative){Title=name}])
        {
            Roles=[ExtensionRole.Editor],Name=name,
            Permissions=language==".cs"?[ExtensionPermission.ExecuteCode,ExtensionPermission.UserInterface]:[ExtensionPermission.UserInterface]
        };
        var bytes=manifest.ToUtf8();
        // Never overwrite the existing half of a pair. Publish the declaration
        // last, removing only the files created by this invocation on failure.
        bool created=false,declared=false;
        try
        {
            using (var code=File.Open(path,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            { created=true; code.Write(Encoding.UTF8.GetBytes(source)); }
            using var output=File.Open(file,FileMode.CreateNew,FileAccess.Write,FileShare.None);
            declared=true;
            output.Write(bytes);
        }
        catch
        {
            if (declared) File.Delete(file);
            if (created) File.Delete(path);
            throw;
        }
        return file;
    }
}
