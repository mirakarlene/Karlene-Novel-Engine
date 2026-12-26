// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Collections.Immutable;
using KNE;
using KNE.Graphics.Abstractions;
using KNE.Rendering;
using Xunit;

namespace Kne.GraphicsPrototype.Tests;

public sealed class ProjectShaderTests
{
    private const string Root = "game/a.kneshader", Child = "game/b.kneshader";
    private static readonly SceneSnapshot Active = SceneSnapshot.Empty with { Shaders = [Root] };
    private static readonly SceneResources Resources = SceneResources.Empty with { Project = "test", Revision = 8 };
    private readonly ProjectShaderCache cache = new();

    private const string Container = """
        {"Version":1,"IsShader":true,"Nodes":[
          {"Id":"include","Kind":"ShaderContainer","Path":"game/b.kneshader","Shader":{}},
          {"Id":"output","Kind":"ShaderOutput","Shader":{"Inputs":{"Color":{"Node":"include"}}}}
        ]}
        """;
    private const string Scalar = """
        {"Version":1,"IsShader":true,"Nodes":[
          {"Id":"amount","Kind":"ShaderFloat","Shader":{"Values":{"x":0.5,"min":0,"max":1}}},
          {"Id":"output","Kind":"ShaderOutput","Shader":{"Inputs":{"Color":{"Node":"amount"}}}}
        ]}
        """;
    private static readonly ImmutableDictionary<string,string> Files =
        ImmutableDictionary<string,string>.Empty.Add(Root,Container).Add(Child,Scalar);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task FirstEffectChecksIncludesAndRebindsAfterEmptyScenes(bool edit)
    {
        var (prepared, initial) = await ProjectShaderCache.PrepareFirstAsync(Resources, Root, Files, default);
        Assert.Empty(prepared.Prepare(Resources, SceneSnapshot.Empty, Files).Kernels);
        var files = edit ? Files.SetItem(Child, Scalar.Replace("0.5","0.1")) : Files;
        var actual = Assert.Single(prepared.Prepare(Resources with { Revision = 9 }, Active, files).Kernels);
        var expected = Assert.Single(initial.Kernels);
        Assert.Equal(9, actual.Key.Revision);
        if (edit) Assert.NotEqual(expected.Key.Id, actual.Key.Id);
        else Assert.Same(expected.Code, actual.Code);
    }

    [Fact]
    public async Task AbortedPreparationDoesNotPublish()
    {
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            ProjectShaderCache.PrepareFirstAsync(Resources, Root, Files, new CancellationToken(true)));
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            ProjectShaderCache.PrepareFirstAsync(Resources, Root, Files.Remove(Child), default));
    }

    [Fact]
    public void IdentityAndSuppressionDoNotRequestGpuPrograms()
    {
        Assert.Empty(cache.Prepare(Resources,SceneSnapshot.Empty,Files.Clear()).Kernels);
        var hidden = Active with { ShaderSuppressions = ["main"] };
        Assert.Empty(cache.Prepare(Resources,hidden,Files.Clear()).Resources.Programs);
        var identity = cache.Prepare(Resources,Active,Files.SetItem(Child,ShaderCompiler.Create().Serialize()));
        Assert.True(identity.Resources.Programs[Root].Identity);
        Assert.Empty(identity.Kernels);
    }

    [Fact]
    public void UniformRebindDoesNotInvalidateCodeButIncludedContentDoes()
    {
        var first = cache.Prepare(Resources,Active,Files);
        double[] value = [.75];
        var second = cache.Prepare(Resources with { Revision = 9 },Active,Files.Add("untouched","unused"),
            overrides:new Dictionary<string,double[]> { [Child+"::amount"] = value });
        value[0] = 0;
        var program = Assert.Single(second.Kernels);
        Assert.Same(Assert.Single(first.Kernels).Code,program.Code);
        Assert.Equal(first.Kernels[0].Key with { Revision = 9 },program.Key);
        Assert.Equal(.75,Assert.Single(Assert.Single(second.Resources.Programs[Root].Parameters).Values));
        var edited = cache.Prepare(Resources,Active,Files.SetItem(Child,Scalar.Replace("0.5","0.1")));
        Assert.NotEqual(program.Key.Id,Assert.Single(edited.Kernels).Key.Id);
        Assert.Equal(.1,Assert.Single(Assert.Single(edited.Resources.Programs[Root].Parameters).Values));
    }

    [Theory]
    [InlineData(-.1)]
    [InlineData(1.1)]
    [InlineData(double.NaN)]
    public void RejectsInvalidBindings(double value)
    {
        var error = Assert.Throws<InvalidDataException>(() => cache.Prepare(Resources,Active,Files,
            overrides:new Dictionary<string,double[]> { [Child+"::amount"] = [value] }));
        Assert.Contains(Child+"::amount",error.Message);
    }

    [Fact]
    public void InvalidNestedSourceNamesTheGraphAndKeepsTheOldSnapshot()
    {
        var first = cache.Prepare(Resources,Active,Files);
        foreach (var broken in new[] { Files.Remove(Child), Files.SetItem(Child,"{"), Files.SetItem(Child,Container),
            Files.SetItem(Child,Scalar.Replace("\"Node\":\"amount\"","\"Node\":\"missing\"")) })
        {
            var failure = Assert.Throws<InvalidDataException>(() => cache.Prepare(Resources,Active,broken));
            Assert.Contains(Root,failure.Message);
            Assert.Contains(Child,failure.Message);
        }
        Assert.Same(first.Kernels[0].Code,cache.Prepare(Resources,Active,Files).Kernels[0].Code);
    }

    [Fact]
    public void LegacyGlslStillBakesConstantsAndActivationStaysOutOfTheKernel()
    {
        var graph = GraphDocument.Parse(Scalar);
        graph.Nodes.Add(new() { Id = "action", Kind = ScriptNodeKind.IncludeLua, Path = "game/activate.lua",
            Category = CommandCatalog.Category(ScriptNodeKind.IncludeLua)! });
        var legacy = ShaderCompiler.Compile(graph,Root);
        var kernel = ShaderCompiler.CompileKernel(graph,Root);
        Assert.Equal(legacy.Glsl,kernel.Graph.Glsl);
        Assert.Contains("return vec4(0.5)",legacy.Glsl);
        Assert.Contains("kneArg0",kernel.Functions);
        Assert.Contains("game/activate.lua",legacy.ActivationScript);
        Assert.Equal(legacy.ActivationScript,kernel.Graph.ActivationScript);
        Assert.DoesNotContain("activate.lua",kernel.Functions);
    }
}
