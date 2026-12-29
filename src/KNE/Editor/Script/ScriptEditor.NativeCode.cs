// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

#if KNE_LIDARA_HOST
using KNE.Editing;

namespace KNE;

public partial class ScriptEditor
{
    // The existing tab still coordinates saving, close prompts and previews
    // until 9.8b. In SDL the draft and its undo stack belong to CodeBuffer.
    internal bool NativeText { get; set; }
    internal CodeBuffer? Draft { get; private set; }
    internal int? RequestedLine { get; set; }

    internal void SetDraft(CodeBuffer? next)
    {
        if (Draft!=null) Draft.Changed-=DraftChanged;
        Draft=next;
        RequestedLine=null;
        if (next!=null) next.Changed+=DraftChanged;
    }

    private void DraftChanged()
    {
        if (Document is not { IsVisual:false } current || Draft==null) return;
        current.Code=Draft.Text;
        UpdateTitle();
        PreviewRequested?.Invoke(this,EventArgs.Empty);
    }

    internal void ReturnToLegacy()
    {
        NativeText=false;
        if (Draft is not {} draft) return;
        SetDraft(null);
        updating=true;
        try
        {
            CodeEditor.Document=new ICSharpCode.AvalonEdit.Document.TextDocument(draft.Text);
            CodeEditor.Select(draft.Start,draft.End-draft.Start);
            CodeEditor.CaretIndex=draft.Caret;
        }
        finally { updating=false; }
        UpdateTitle();
    }

    internal async Task CodeCommandAsync(string command)
    {
        if (Document is not { IsVisual:false } document || saving) return;
        switch (command)
        {
            case "save": await SaveAsync(); break;
            case "preview": RunRequested?.Invoke(this,EventArgs.Empty); break;
            case "test": TestSceneRequested?.Invoke(this,EventArgs.Empty); break;
            case "main": MainSceneRequested?.Invoke(this,EventArgs.Empty); break;
            case "external": ExternalEditorRequested?.Invoke(this,EventArgs.Empty); break;
            case "convert" when ScriptDocument.IsLuaPath(document.FilePath):
                await ConvertDocumentAsync(document);
                break;
        }
    }
}
#endif
