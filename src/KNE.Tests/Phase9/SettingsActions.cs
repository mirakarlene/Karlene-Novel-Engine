// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

#if KNE_LIDARA_PLAYTEST
using System.IO;
using Microsoft.Win32;
using KNE.Editor.UI;

namespace KNE.Tests.Phase9;

internal sealed partial class SettingsBinding
{
    private readonly PluginDraft plugins;
    internal Func<string[]?>? PickPlugins { get; init; }
    internal Func<string,string?>? NewPluginPath { get; init; }
    internal Func<Task<bool>>? ConfirmReload { get; init; }

    private void ReadPlugins()
    {
        var paths=plugins.Paths;
        var selected=plugins.Index;
        var entries = paths.Select(path=>owner.DescribePlugin(path,plugins.IsDisabled(path))).ToArray();
        var rows = entries.Select(p=>new PluginRow(p.Name,p.Path,p.Status,p.Summary,0xff000000|(uint)p.Rgb)).ToArray();
        var item = (uint)selected < entries.Length ? entries[selected] : null;
        var meta = item?.Metadata;
        var d = meta?.Declarations;
        var exists = File.Exists(item?.Path);
        var off = item != null && plugins.IsDisabled(item.Path);
        var permissions = d?.Permissions switch
        {
            null => "Не указаны",
            PluginPermission.None => "Нет",
            { } flags => string.Join("\n",PluginDeclarations.PermissionLabels
                .Where(e=>flags.HasFlag(e.Permission)).Select(e=>"• "+e.Label))
        };
        var version = PluginDeclarations.CurrentKneVersion;
        string status = paths.Count == 0 ? "Плагины не подключены. Добавьте файл .lua или .cs." :
            $"Подключено файлов: {paths.Count}." + (owner.ChangedPlugins(Snapshot()) ? " Есть несохранённые изменения." : "");
        Sheet.Plugins = new(rows,selected,status,item?.Name ?? "Выберите плагин",
            item == null ? [] : [("Автор",meta?.Author ?? ""),("Дата создания",meta?.CreatedAt ?? ""),
             ("Язык программирования",item == null ? "" : Path.GetExtension(item.Path).Equals(".lua",StringComparison.OrdinalIgnoreCase) ? "Lua" : "C#"),
             ("Версия плагина",d?.Version ?? "Не указана"),("Версия KNE при создании",d?.CreatedWithKne ?? "Не указана"),
             ("",d?.HasCompatibilityRange != true ? "" : d.IsCompatible ? $"Совместим с KNE {version}" : $"KNE {version} вне диапазона совместимости"),
             ("Инструкция по использованию",meta?.Readme ?? ""),("Лицензия",meta?.License ?? ""),
             ("Запрашиваемые права",permissions),("",item?.Detail == item?.Path ? "" : item?.Detail ?? "")],
            exists,exists && !off,exists,off ? "Включить" : "Отключить");
    }

    internal async Task ExecuteAsync(string action)
    {
        if (action.StartsWith("browse/"))
        {
            string key = action[7..];
            var field = Sheet.Field<TextValue>(key);
            if (!field.Enabled) return;
            if (key is "soundFile" or "editor")
            {
                var file = new OpenFileDialog { Filter = key == "editor" ? "Программы (*.exe)|*.exe" : "Звук WAV (*.wav)|*.wav" };
                if (file.ShowDialog(owner)==true) field.Replace(file.FileName);
            }
            else
            {
                var folder = new OpenFolderDialog();
                if (folder.ShowDialog(owner)==true) field.Replace(folder.FolderName);
            }
            return;
        }
        string? path = plugins.Selected;
        Sheet.Status = "";
        if (action.StartsWith("plugin/")) plugins.Select(int.Parse(action.AsSpan(7)));
        else if (action == "addPlugin")
        {
            if(PickPlugins!=null) plugins.Add(PickPlugins()??[]);
            else
            {
                var file = new OpenFileDialog { Multiselect = true,Filter = "Плагины KNE (*.lua;*.cs)|*.lua;*.cs|Lua (*.lua)|*.lua|C# (*.cs)|*.cs" };
                if(file.ShowDialog()==true) plugins.Add(file.FileNames);
            }
        }
        else if(action=="toggle") plugins.Toggle();
        else if(action is "removeCard" or "removePlugin") plugins.Remove();
        else Sheet.Status = await owner.SettingsActionAsync(action,Snapshot(),path,p=>plugins.Add([p]),NewPluginPath,ConfirmReload);
        ReadPlugins();
    }
}
#endif
