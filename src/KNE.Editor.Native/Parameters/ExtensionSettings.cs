// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

#if KNE_NATIVE_EDITOR
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using KNE.Editor.UI;
using KNE.Plugins.Sdk;

namespace KNE;

internal sealed partial class SettingsBinding
{
    private readonly List<string> manifests=[];
    private readonly HashSet<string> disabled=new(StringComparer.OrdinalIgnoreCase);
    private int selected=-1;
    internal string? SelectedManifest => selected<0 ? null : manifests[selected];

    private static ExtensionManifest ReadCard(string path)
    {
        if (!Path.IsPathFullyQualified(path) || !path.EndsWith(".kneplugin.json",StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Выберите .kneplugin.json SDK v2.");
        PathSafety.RejectLinks(path);
        using var stream=File.OpenRead(path);
        if (stream.Length>ExtensionManifest.MaximumBytes) throw new InvalidDataException("Манифест больше 64 КиБ.");
        var data=new byte[(int)stream.Length];
        stream.ReadExactly(data);
        var m=ExtensionManifest.Parse(data.AsSpan().StartsWith(Encoding.UTF8.Preamble) ? data.AsSpan(Encoding.UTF8.Preamble.Length) : data);
        if (!m.Roles.Contains(ExtensionRole.Editor) || m.LoadOnDemand)
            throw new InvalidDataException("Глобальному расширению нужна роль Editor без отложенной загрузки.");
        return m;
    }

    internal string SourcePath()
    {
        var path=SelectedManifest!;
        var source=ReadCard(path).Source;
        foreach (var part in source.Split('/','\\')) PathSafety.ValidateFileName(part);
        return PathSafety.ResolveRelative(Path.GetDirectoryName(path)!,source);
    }

    internal void UpdateCatalog(string action,string? path=null)
    {
        if (path!=null)
        {
            _=ReadCard(path);
            int index=manifests.FindIndex(p=>p.Equals(path,StringComparison.OrdinalIgnoreCase));
            if (index<0)
            {
                if (manifests.Count>=64) throw new InvalidDataException("Не более 64 манифестов.");
                manifests.Add(path);
                index=manifests.Count-1;
            }
            selected=index;
        }
        else if (action.StartsWith("plugin/")) selected=int.Parse(action.AsSpan(7));
        else if (SelectedManifest is {} current)
        {
            if (action=="toggle" && !disabled.Remove(current)) disabled.Add(current);
            if (action is "removePlugin" or "removeCard")
            {
                disabled.Remove(current);
                manifests.RemoveAt(selected);
                selected=Math.Min(selected,manifests.Count-1);
            }
        }
        ReadPlugins();
    }

    private void ReadPlugins()
    {
        // A catalog card is data only. Do not initialize NLua, Roslyn or
        // a component simply because a user selected a manifest.
        var rows=new List<PluginRow>();
        var details=new List<(string,string)>();
        bool valid=false;
        for (int i=0;i<manifests.Count;i++)
        {
            var path=manifests[i];
            try
            {
                var m=ReadCard(path);
                bool off=disabled.Contains(path);
                rows.Add(new(m.Name??m.Id,path,off?"Отключено":"SDK v2",m.Source,off?0xff999999:0xff68c997));
                if (i!=selected) continue;
                valid=true;
                details.AddRange([("ID",m.Id),("Автор",m.Author??""),("Версия",m.Version??""),
                    ("Исходник",m.Source),("Роли",string.Join(", ",m.Roles)),("Права",string.Join(", ",m.Permissions)),
                    ("Регистрации",string.Join("\n",m.Contributions.Select(c=>c.Title??c.Id))),
                    ("Описание",m.Readme??m.ReadmeFile??""),("Лицензия",m.License??m.LicenseFile??"")]);
            }
            catch(Exception e) when (e is IOException or InvalidDataException or ArgumentException or UnauthorizedAccessException or JsonException)
            {
                rows.Add(new(Path.GetFileName(path),path,"Недоступно",e.Message,0xffff7070));
                if (i==selected) details.Add(("Ошибка",e.Message));
            }
        }
        bool offNow=SelectedManifest!=null && disabled.Contains(SelectedManifest);
        Sheet.Plugins=new(rows.ToArray(),selected,rows.Count==0?"Выберите манифест .kneplugin.json.":$"Манифестов: {rows.Count}",
            selected<0?"Выберите расширение":rows[selected].Name,details.ToArray(),valid,valid&&!offNow,valid&&!offNow,
            offNow?"Включить":"Отключить");
    }
}

internal sealed partial class Workspace
{
    private void ReloadCatalog(UserSettings settings)
    {
        if (session.Project!=null) ConnectExtensions(Root,settings);
        else if (settings.ActiveApplicationPlugins.Any())
        {
            // Validate and ask on first connection. Global modules execute
            // in the actual project's policy scope when the project opens.
            var review=ExtensionCatalog.Inspect(ProfileRoot,ExtensionRole.Editor,settings.PluginSandboxMode,
                b=>ScriptProtection.Decode(b),settings.ActiveApplicationPlugins,includeProject:false);
            Approve(ProfileRoot,review);
        }
    }

    private bool CatalogAction(SettingsBinding binding,string action)
    {
        if (action=="addPlugin")
        {
            if (PickFile(window.Handle,"Добавить расширение","SDK v2|*.kneplugin.json") is {} path)
                binding.UpdateCatalog(action,path);
        }
        else if (action=="createPlugin") CreateExtension(binding);
        else if (action=="source") Process.Start(EditorLauncher.CreateStartInfo(preferences.EditorPath,binding.SourcePath()))?.Dispose();
        else if (action is "reload" or "reloadAll") ReloadCatalog(binding.Snapshot());
        else if (action=="test" && binding.SelectedManifest is {} manifest)
        {
            var root=session.Project?.Root??ProfileRoot;
            var review=ExtensionCatalog.Inspect(root,ExtensionRole.Editor,binding.Snapshot().PluginSandboxMode,
                b=>ScriptProtection.Decode(b),[manifest],includeProject:false);
            Approve(root,review);
            Run("Проверка расширения",async ct=>{await using var trial=await review.StartAsync(ct); return true;});
            binding.Sheet.Status="Расширение SDK v2 проверено.";
        }
        else if (action.StartsWith("plugin/") || action is "toggle" or "removePlugin" or "removeCard")
            binding.UpdateCatalog(action);
        else return false;
        return true;
    }
}
#endif
