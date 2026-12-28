// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

#if KNE_LIDARA_PLAYTEST
using System.IO;
using Xunit;

namespace KNE.Tests;

public sealed class PluginDraftTests
{
    [Fact]
    public void SelectionValidationAndRemovalNeverEditProfileOrDeleteFiles()
    {
        using var temp=new TempProject();
        string a=temp.Write("first.lua","-- first"), b=temp.Write("second.lua","-- second");
        string c=temp.Write("third.lua","-- third");
        var profile=new UserSettings { ApplicationPlugins=[a,b],DisabledApplicationPlugins=[b] };
        var draft=new PluginDraft(profile);
        draft.Select(1);
        Assert.Throws<FileNotFoundException>(()=>draft.Add([c,Path.Combine(temp.Root,"missing.lua")]));
        Assert.Equal(new[]{a,b},draft.Paths);
        Assert.Equal(b,draft.Selected);
        draft.Add([a,c,a]);
        Assert.Equal(new[]{a,b,c},draft.Paths);
        Assert.Equal(a,draft.Selected);
        draft.Toggle();
        Assert.True(draft.IsDisabled(a));
        draft.Remove();
        Assert.Equal(b,draft.Selected);
        draft.Remove();
        Assert.Equal(c,draft.Selected);
        draft.Remove();
        Assert.Null(draft.Selected);
        Assert.Empty(draft.Disabled);
        Assert.Equal(new[]{a,b},profile.ApplicationPlugins);
        Assert.Equal(b,Assert.Single(profile.DisabledApplicationPlugins));
        Assert.All(new[]{a,b,c},path=>Assert.True(File.Exists(path)));
    }
}
#endif
