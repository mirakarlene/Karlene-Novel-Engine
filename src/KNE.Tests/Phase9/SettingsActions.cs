// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

#if KNE_LIDARA_PLAYTEST
using System.IO;
using Microsoft.Win32;
using KNE.Editor.UI;

namespace KNE.Tests.Phase9;

internal sealed partial class SettingsBinding
{
    private readonly List<string> paths;
    private readonly HashSet<string> disabled;
    private int selected = -1;

    private void ReadPlugins()
    {
        var entries = paths.Select(path=>owner.DescribePlugin(path,disabled.Contains(path))).ToArray();
        var rows = entries.Select(p=>new PluginRow(p.Name,p.Path,p.Status,p.Summary,0xff000000|(uint)p.Rgb)).ToArray();
        var item = (uint)selected < entries.Length ? entries[selected] : null;
        var meta = item?.Metadata;
        var d = meta?.Declarations;
        var exists = File.Exists(item?.Path);
        var off = item != null && disabled.Contains(item.Path);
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

    private void Add(IEnumerable<string> files)
    {
        // Validate the entire selection before editing even one row.
        var next = paths.Concat(files.Select(ApplicationPluginFiles.Validate)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (next.Length > ApplicationPluginFiles.MaximumCount) throw new ArgumentException("Можно подключить не более 64 плагинов KNE.");
        paths.Clear();
        paths.AddRange(next);
        selected = paths.Count-1;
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
        string? path = paths.ElementAtOrDefault(selected);
        Sheet.Status = "";
        if (action.StartsWith("plugin/")) selected = int.Parse(action.AsSpan(7));
        else if (action == "addPlugin")
        {
            var file = new OpenFileDialog { Multiselect = true,Filter = "Плагины KNE (*.lua;*.cs)|*.lua;*.cs|Lua (*.lua)|*.lua|C# (*.cs)|*.cs" };
            if (file.ShowDialog(owner)==true) Add(file.FileNames);
        }
        else if (action == "toggle" && path != null)
        {
            if (!disabled.Remove(path)) disabled.Add(path);
        }
        else if (action is "removeCard" or "removePlugin" && path != null)
        {
            disabled.Remove(path);
            paths.RemoveAt(selected);
            selected = paths.Count > 0 ? 0 : -1;
        }
        else Sheet.Status = await owner.SettingsActionAsync(action,Snapshot(),path,p=>Add([p]));
        ReadPlugins();
    }
}
#endif
