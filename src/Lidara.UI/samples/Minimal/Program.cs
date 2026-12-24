// SPDX-FileCopyrightText: 2026 Творческая группа Lidara InDev
// SPDX-License-Identifier: MIT

using Lidara.UI.Core;

var output = new Output();
using (var root = new UiRoot(output))
{
    if (!root.TryPresent() || root.TryPresent() || output.Frames != 1)
        throw new InvalidOperationException("Expected one empty frame followed by idle.");
}
Console.WriteLine("Lidara.UI.Core: frame 1, idle, disposed");

sealed class Output : IFrameReceiver
{
    public int Frames { get; private set; }

    public void Receive(UiFrame frame)
    {
        if (frame.Revision != 1) throw new InvalidOperationException("Unexpected first revision.");
        Frames++;
    }
}
