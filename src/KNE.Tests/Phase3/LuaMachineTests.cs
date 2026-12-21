// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using Xunit;

namespace KNE.Tests.Phase3;

public sealed class LuaMachineTests
{
    [Fact]
    public void SeparateMachinesKeepUtf8AndReleaseHandlesIndependently()
    {
        using var first = LuaMachine.Create();
        using var second = LuaMachine.Create();
        first["value"] = "Привет 🌙";
        using (var read = first.LoadString("return value", "@глава"))
            Assert.Equal("Привет 🌙", Assert.Single(read.Call()));
        Assert.Null(second["value"]);
        first.Dispose();
        first.Dispose();
        Assert.Throws<ObjectDisposedException>(() => first.DoString("return value", "closed"));
        Assert.Equal("月", Assert.Single(second.DoString("return '月'", "open")));
    }

    [Fact]
    public void InitializationFailureDoesNotPublishPartialMachine()
    {
        var stages = new List<string>();
        Assert.Throws<InvalidOperationException>(() => LuaMachine.Create(stage =>
        {
            stages.Add(stage);
            return stages.Count == 1 ? null : throw new InvalidOperationException("trace");
        }));
        Assert.Equal(2, stages.Count);
        using var next = LuaMachine.Create();
        Assert.Equal("Lua 5.4", next["_VERSION"]);
    }
}
