// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.Windows;

namespace KNE;

public partial class GameWindow
{
    private SceneShaderPresenter? shaders;
    private void InitializeShaders()
    {
        shaders = new(project, (FrameworkElement)Content, ResolveShaderTarget,
            error => ShowStartupError(error, "Шейдеры GLSL/HLSL"), ShaderBackgroundLayer, SceneArea, () => SceneRasterScale,
            preferSharedOutput: true, openingTrace: () => OpeningTrace);
        Loaded += async (_, _) => { if (!closed) await shaders.InitializeAsync(); };
    }
    private FrameworkElement? ResolveShaderTarget(CompiledShaderGraph shader) => shader.Target switch
    {
        "background" => ShaderBackgroundLayer,
        "sprite" => CharacterImage,
        "ui" => ShaderUiLayer,
        "screen" when string.Equals(project.Engine.Screens.Screens.FirstOrDefault(screen => screen.Id == runtime.Visuals.OverlayScreen)?.Name.Trim(), shader.Screen.Trim(), StringComparison.OrdinalIgnoreCase) => runtime.Visuals.ScreenLayer == "main" ? MainScriptScreenViewbox : ScriptScreenViewbox,
        "screen" when string.Equals(project.Engine.Screens.Screens.FirstOrDefault(screen => screen.Id == activeScreen)?.Name.Trim(), shader.Screen.Trim(), StringComparison.OrdinalIgnoreCase) => ScreenViewbox,
        "screen" => null,
        _ => SceneArea
    };
}
