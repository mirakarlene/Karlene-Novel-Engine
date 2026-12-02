// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.IO;
using System.Windows.Media;

namespace KNE;

/// <summary>A folder or file in the current directory of the embedded project browser.</summary>
internal sealed record ProjectBrowserEntry(string Name, string RelativePath, ProjectFile? File)
{
    internal bool IsDirectory => File == null;
    public string DisplayName => Name;
    public string PathLabel => RelativePath;
    public string Kind => File?.FileType ?? "Папка";
    public ProjectFile? ProjectFile => File;
    public string OpenAction => IsDirectory ? "Открыть" : "Редактировать";
    public ImageSource? Icon => WindowsFileIcons.Get(Path.GetExtension(Name), IsDirectory);
}
