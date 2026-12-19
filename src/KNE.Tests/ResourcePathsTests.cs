// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.IO;
using Xunit;

namespace KNE.Tests;

public sealed class ResourcePathsTests
{
    [Theory]
    [InlineData(".PNG", false)]
    [InlineData(".Jpg", false)]
    [InlineData(".JpEg", false)]
    [InlineData(".BMP", false)]
    [InlineData(".Gif", false)]
    [InlineData(".WAV", true)]
    [InlineData(".mp3", true)]
    [InlineData(".Wma", true)]
    [InlineData(".m4A", true)]
    public async Task SupportedExtensionsMatchRuntimeAndTextureImport(string extension, bool audio)
    {
        using var fixture = new TempProject();
        string path = fixture.Write("game/resources/кадр 1" + extension, "");
        string relative = "game/resources/./кадр 1" + extension;
        Assert.Equal(audio, ResourcePaths.IsAudioExtension(extension));
        Assert.Equal(!audio, ResourcePaths.IsImageExtension(extension));
        Assert.Equal(path, ResourcePaths.Resolve(fixture.ProjectPath, relative, audio));
        Assert.Throws<ArgumentException>(() => ResourcePaths.Resolve(fixture.ProjectPath, relative, !audio));
        if (audio)
            await Assert.ThrowsAsync<ArgumentException>(() => ProjectScriptFiles.ImportTextureAsync(fixture.ProjectPath, path));
        else
            Assert.Equal("game/resources/кадр 1" + extension, await ProjectScriptFiles.ImportTextureAsync(fixture.ProjectPath, path));
    }

    [Fact]
    public void PickerPatternsPreserveOrderAndKeepSplashFormatsSeparate()
    {
        Assert.Equal("*.png;*.jpg;*.jpeg;*.bmp;*.gif", SceneResourceFilters.ImagePattern);
        Assert.Equal("*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.ico;*.tif;*.tiff", ProjectLifecycleEditor.SplashPattern);
        Assert.Equal("Музыка (*.wav;*.mp3;*.wma;*.m4a)|*.wav;*.mp3;*.wma;*.m4a", SceneResourceFilters.Music);
        foreach (string extension in new[] { ".ICO", ".tif", ".TIFF" })
        {
            Assert.True(ProjectLifecycle.SupportsImage("splash" + extension));
            Assert.False(ResourcePaths.IsImageExtension(extension));
        }
        Assert.Throws<NotSupportedException>(() => ((IList<string>)ResourcePaths.AudioExtensions).Add(".ogg"));
        Assert.Throws<NotSupportedException>(() => ((IList<string>)ResourcePaths.ImageExtensions)[0] = ".svg");
    }

    [Theory]
    [InlineData(false, "image.png", "file.png.exe", "Нужно изображение PNG, JPG, BMP или GIF.")]
    [InlineData(true, "sound.mp3", "voice.ogg", "Нужен WAV, MP3, WMA или M4A.")]
    public void PathPolicyAndErrorOrderArePreserved(bool audio, string name, string unsupported, string message)
    {
        using var fixture = new TempProject();
        string root = fixture.ProjectPath;
        string outside = Path.Combine(fixture.Root, name);
        File.WriteAllBytes(outside, []);
        Assert.Throws<ArgumentException>(() => ResourcePaths.Resolve(root, "../" + name, audio));
        Assert.Throws<ArgumentException>(() => ResourcePaths.Resolve(root, Path.Combine(root, name), audio));
        Assert.Throws<ArgumentException>(() => ResourcePaths.Resolve(root, " ", audio));
        var missing = Assert.Throws<FileNotFoundException>(() => ResourcePaths.Resolve(root, name, audio));
        Assert.Equal(Path.Combine(root, name), missing.FileName);
        Assert.Equal(message, Assert.Throws<ArgumentException>(() => ResourcePaths.Resolve(root, unsupported, audio)).Message);
        fixture.Write(unsupported, "");
        Assert.Equal(message, Assert.Throws<ArgumentException>(() => ResourcePaths.Resolve(root, unsupported, audio)).Message);
    }

    [Fact]
    public async Task AnalyzerReportsMissingBeforeUnsupportedAndAcceptsMixedCaseAudio()
    {
        using var fixture = new TempProject();
        foreach (string name in new[] { "track.WaV", "voice.M4A", "line.WMA", "sound.Mp3", "other.ogg" })
            fixture.Write(name, "");
        fixture.Write("game/scenes/main.krl", """
            function main()
                play_music('track.WaV')
                play_sound('voice.M4A')
                play_sound('line.WMA')
                play_music('sound.Mp3')
                play_sound('other.ogg')
                play_sound('absent.ogg')
            end
            """);
        var result = await ProjectAnalyzer.AnalyzeAsync(fixture.ProjectPath);
        Assert.Equal(2, Assert.Single(result.Findings, f => f.Code == "KNE704").Line);
        Assert.Equal(6, Assert.Single(result.Findings, f => f.Code == "KNE321").Line);
        Assert.Equal(7, Assert.Single(result.Findings, f => f.Code == "KNE302").Line);
    }
}
