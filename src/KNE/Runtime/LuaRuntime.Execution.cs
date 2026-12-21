// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.Globalization;
using System.IO;
using System.Text.Json;
using NLua;

namespace KNE;

public sealed partial class LuaRuntime
{
    private bool ExecuteTurn(StoryAction action, StoryExecutionMode mode, PluginInput? liveInput)
    {
        var frame = Story;
        switch (action.Kind)
        {
            case "plugin_input" or "plugin_event_input" when liveInput != null || action.Command != null:
                var input = liveInput ?? JsonSerializer.Deserialize<PluginInput>(action.Command!)
                    ?? throw new InvalidDataException("Пустое событие плагина.");
                PublishPluginInputEvent(input);
                return action.Kind == "plugin_input" && pluginHost!.Api.Input(input);
            case "advance" when frame.CanAdvance:
            case "system_continue" when frame.Kind == "system_save":
                ResumeStory(null);
                break;
            case "text_speed":
                currentDialogueSpeed = DialogueSpeed.Validate(action.Option);
                break;
            case "project_event" when action.Command != null:
                InvokeProjectEvent(JsonSerializer.Deserialize<ProjectLifecycleEvent>(action.Command)
                    ?? throw new InvalidDataException("Не указано событие проекта."));
                break;
            case "choose" when frame.Kind == "choice" && action.Option >= 1 &&
                action.Option <= frame.Options.Count && IsChoiceEnabled(frame, action.Option):
                ResumeStory(action.Option);
                break;
            case "input" when frame.Kind == "input" && action.Command != null:
                SubmitInputCore(action.Command, action.Cancel);
                break;
            case "command" when !string.IsNullOrWhiteSpace(action.Command):
                using (var command = (LuaFunction)lua!["kne_invoke_command"]) command.Call(action.Command);
                break;
            case "trigger" when action.Command != null:
                if (mode == StoryExecutionMode.Replay)
                {
                    var signal = JsonSerializer.Deserialize<TriggerSignal>(action.Command, EngineSettings.JsonOptions)
                        ?? throw new InvalidDataException("Пустое событие сохранения.");
                    signal.Validate();
                    if (!frame.Triggers.Any(trigger => trigger.Matches(signal)))
                        throw new InvalidDataException("Сохранение содержит событие без активного триггера.");
                }
                ResumeStory(null, signal: action.Command);
                break;
            case "tick" when frame.NeedsTick && double.TryParse(action.Command, NumberStyles.Float,
                CultureInfo.InvariantCulture, out double seconds) && double.IsFinite(seconds) && seconds > 0 && seconds <= 60:
                ResumeStory(null, seconds, tick: true);
                break;
            default:
                throw new InvalidDataException("Некорректная последовательность действий в сохранении.");
        }
        return false;
    }
}
