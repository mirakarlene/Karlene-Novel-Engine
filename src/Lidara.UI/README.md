# Lidara.UI

An independent .NET 11 retained component tree. Lidara.UI.Core measures and
places components and submits immutable commands to a synchronous receiver.
Lidara.UI.Skia paints them onto a host surface. Lidara.UI.Platform.Windows
bridges input and UI Automation on the host's HWND.

## Controls and Windows example

`Lidara.UI.Controls` targets net11.0 and references only Core. It supplies
panels, labels, buttons, binary toggles, editable fields, single choice,
scroll views, virtual lists, remaining-time indicators and modal scopes.
Install matching versions of all modules. Local builds use `0.5.0-local`.
Rebuild existing clients because the public frame records gained fields.

```csharp
var list = new UiListState(0, -1);

void Build()
{
    var ui = new UiControls(UiTheme.Light);
    root.SetContent(ui.Panel("body", new(UiFlow.Column, Gap: 8), ui.Theme.Canvas,
        ui.Label("heading", "Catalog"),
        ui.VirtualList("records", "Records", 10000, 8,
            i => new($"record-{i}", $"Record {i:D5}"),
            list, next => { list = next; Build(); })));
}
```

Supply translated strings and keep keys independent of the current text.
The host owns the editor, filtered index, selection and time source. Rebind
after a change and present the new frame. Reusing the key and editor preserves
the caret and focus across a theme change. The field callback runs only when
committed text changes. Use `new UiEditor(singleLine: true, password: true)`
for a protected single line. Unwrapped text scrolls to the caret. Custom
receivers must subtract `UiDraw.TextOffset` from the text origin inside the
unchanged clip.

- A virtual list requests at most one page of fixed-height rows and uses one
  keyboard stop. Use arrows, Home, End and Page Up/Down to move selection.
  Wheel and UIA scrolling move the viewport independently. Recompute the
  selected index by model key when filtering. Use a page height of
  `page * rowHeight + 4` DIP. Size rows for single-line captions.
- A scroll view takes a measured extent in DIP. A timer receives a remaining
  interval from the host. A modal must be the last child of an overlay.
  Remove it on dismissal. If acceptance changes focus, present the pending
  focus frame before publishing the automation snapshot.
- The Windows adapter exposes Toggle, Selection, SelectionItem, Scroll
  and read-only RangeValue in addition to Invoke and Value. Only visible
  virtual rows have providers. Scroll to the row before querying it.

From this directory on Windows, run the two-column sample or its checks.

```powershell
dotnet run --project samples/Controls -c Release
dotnet run --project samples/Controls -c Release -- --check
dotnet run --project samples/Controls -c Release -- --capture artifacts/controls
```

The [sample](samples/Controls/View.cs) filters records by number. Choose a
record, change the language or palette and confirm in the same window.
Confirmation starts a one-minute countdown. Use synthetic input only.
The example does not persist or transmit the fields. Its Windows Forms host
owns the window and raster surface. All visible controls use Lidara.UI.

## Tree lifetime

Create a `UiRoot` per view and use it on the host's UI thread. The host owns
the receiver. Describe the next state with immutable values and stable keys.

```csharp
var row = UiElement.Create<Row, string>("customer-42", "Name");
root.SetContent(row);
root.TryPresent();

sealed class Row : UiComponent<string>
{
    public string Draft { get; set; } = "";
}
```

- A component survives a reorder under the same parent if its exact type and
  ordinal key match. Duplicate sibling keys fail during description creation.
  The description copies child arrays. The caller owns parameter immutability.
- Initial binding and parameter changes invoke `OnParametersChanged`. Equality
  uses `EqualityComparer<T>.Default`. Use identity equality for replaceable
  event sources. Register disposables with `TrackSubscription`. They are
  released in reverse order before rebinding and on removal.
- `SetContent(null)` removes the tree. `ReplaceDocument` also cancels the old
  `DocumentLifetime` and starts a fresh generation even for identical content.
  Descendants detach first. Use `OnDetached` to clear custom references.
  If binding throws, the tree is cleared. Cleanup errors are aggregated.
- Capture `Version` before starting an asynchronous operation. Return to the
  host thread and call `SetContentIfCurrent` with that token. A closed view,
  foreign token or changed generation or revision drops the result.
- `Visit` walks the current tree in pre-order. Edits from traversal, binding or
  frame callbacks wait in FIFO order until the pass finishes. A failed visit
  or delivery discards queued edits. Closing the root takes precedence.
- `TryPresent` delivers the latest revision once, starting with revision 1
  for an empty root. It returns false while idle. Failed delivery leaves the
  frame pending. Nested traversal and delivery are rejected. `Statistics`
  reports instance, binding, subscription and rejected-update counts.
- Dispose the root to cancel pending work and detach its tree and receiver.
  Disposal is idempotent and lets an active traversal finish.

## Layout and output

Call `SetViewport(new UiViewport(pixelWidth, pixelHeight, dpi))` on the UI
thread. With no viewport the root retains the original revision-only behavior.
A fixed logical canvas can be passed as the fourth argument for centered,
aspect-preserving projection. Without one the client area uses DIPs.

Override `Describe()` on a component. It runs after parameter binding. Return
a `UiVisual` containing layout, placement, semantics and paint. Dimensions
are logical units. Use stable keys for local IDs and image lookup.

```csharp
sealed class Caption : UiComponent<string>
{
    protected override UiVisual Describe() => new(
        Layout: new(Height: 40, Padding: 6),
        Semantics: new("text", Parameters),
        Text: new(Parameters, 18, 0xff202030));
}
```

- A row or column stacks children with a gap. On the stacking axis an
  unspecified size uses measured content. The cross axis stretches. Overlay
  children stretch on both axes unless sized explicitly. Fixed sizes can
  overflow. Every ancestor clips children to its inner rectangle.
- ScrollRow and ScrollColumn clamp the offset against the full content
  extent. Translation and uniform zoom apply after placement. Stacks use
  the original slot, so a translation can overlap a sibling.
- The accepted `LastPresented` snapshot contains nodes in paint order.
  Its commands refer to node indices. The rectangle `Visible` is in physical
  pixels. Right and bottom edges are excluded. `Hit` searches back to front
  among enabled nodes with hit testing enabled. Roles and actions describe
  intent only. The host owns delivery of input and accessibility events.
- Use `SetViewport(default)` to suspend and clear old hit regions. On target
  loss call `InvalidateSurface()`, then retry on the replacement. An exception
  from the receiver leaves the revision pending. Do not present a partially
  painted surface. The host must clear or redraw the underlying content.
- Set `UiText.Wrap` for line wrapping. `IUiTextMetrics.Shape` returns the same
  immutable layout used by glyph commands, hit testing, selection and caret
  positioning. A metrics-only implementation supports static labels only.
  Text offsets are UTF-16. Grapheme boundaries define legal editing stops.
  Glyph advances within a ligature are divided among its graphemes.

## Input and automation

Keep one `UiEditor` per retained field. Supply it with the text style via
`UiVisual.Editor`. Use a fresh editor when ownership changes. Its `Value`
contains committed text. IME previews stay separate until committed.

```csharp
sealed class Field : UiComponent<string>
{
    public UiEditor Draft { get; } = new();
    protected override UiVisual Describe() => new(
        Layout: new(Height: 80, Padding: 4),
        Semantics: new(Name: Parameters), HitTest: true,
        Text: new("", 18, 0xff202030, Wrap: true), Editor: Draft,
        FocusColor: 0xff224466);
}
```

- Send pointer positions in physical client pixels to `root.Input`. Use
  `Press`, `Drag`, `Release` and `CancelPress`. Forward physical key commands
  via `Key`, committed strings via `Text` and interim strings via `Compose`.
  Pass null to cancel a composition. Present after edits.
- Give buttons role `button`, a name and hit testing. Set `FocusColor` for a
  visible focus outline. Mark modal scope roots with `UiSemantics.Modal`.
  Subscribe to `Invoked` and `Dismissed` by live node ID. Do not retain an
  ID across document changes. The host owns focus activation and dismissal.
- Construct a protected field with `new UiEditor(password: true)`. Its
  display, commands and caret use one bullet per grapheme. Passwords disable
  history, copying, cutting and UIA Value. Never use secrets as accessible
  names, IDs, placeholders or diagnostics. Drafts remain managed strings.
- On Windows, create one `WindowsBridge` on the STA thread per HWND.
  Provide an asynchronous post callback and a repaint callback. Forward
  messages through `Handle` before default processing. Use its result for
  handled messages. Call `Publish` after submitting a frame, moving the
  window or invalidating the target. Dispose before destroying the HWND.
  The net11.0 Windows adapter uses UIAutomationCore and the native Unicode
  clipboard. It requires Windows at run time. Only the test client and the
  sample host use WindowsDesktop.
- The [Windows probe](tests/Lidara.UI.WindowsProbe/Probe.cs) is a host
  example. It uses the system ICU resolver for mixed direction runs. Without
  a resolver Skia handles basic LTR, RTL and numeric runs. Only one host
  typeface is used. Missing characters can display the font's missing glyph.

```powershell
dotnet run --project tests/Lidara.UI.WindowsProbe -c Release
dotnet run --project tests/Lidara.UI.WindowsProbe -c Release -- --interactive
dotnet run --project tests/Lidara.UI.WindowsProbe -c Release -- --capture artifacts/screens
```

The automated Windows probe starts a second process that inspects only its
test HWND. Manual mode keeps the window open for system IME and screen-reader
testing. Use synthetic data there. The clipboard test in Core uses a stand-in.

## SkiaSharp adapter

```csharp
using var receiver = new SkiaReceiver(() => currentSurface, key => images[key]);
using var view = new UiRoot(receiver, receiver);
view.SetViewport(new UiViewport(width, height, dpi));
view.SetContent(UiElement.Create<Caption, string>("title", "Lidara.UI"));
view.TryPresent();
```

The host supplies a borrowed SkiaSharp surface covering the full viewport.
The receiver uses physical pixel coordinates and restores the canvas state.
The host owns the images, surface, device and presentation. The adapter does
not create a window, upload textures, read pixels back or swap buffers.

## Build and test

Run from the directory containing `Lidara.UI.slnx` with a stable .NET 11 SDK.

```sh
dotnet restore Lidara.UI.slnx --locked-mode
dotnet build Lidara.UI.slnx -c Release --no-restore
dotnet test Lidara.UI.slnx -c Release --no-build
```

## Run the package-only example

The samples are tracked as solution files so they cannot force package
restore before the local package exists. The example uses its own feed and
package cache. The package ID and prerelease version are local working names.

```sh
dotnet pack src/Lidara.UI.Core -c Release --no-build -o samples/Minimal/feed
dotnet restore samples/Minimal/Minimal.csproj
dotnet publish samples/Minimal/Minimal.csproj -c Release --no-restore -o artifacts/app
dotnet artifacts/app/Minimal.dll
```

Expected console output is `Lidara.UI.Core: frame 1, reorder, idle, document replaced, disposed`. To test a
repacked version without a cached package, use the verification script below.

## Verify isolated builds

```sh
pwsh -NoProfile -File tools/Verify.ps1 -WindowsProbe
```

PowerShell 7.4 or newer is required. The script creates disposable producer,
consumer and publish directories with separate caches. It uses NuGet.org for
the locked test, SkiaSharp and HarfBuzzSharp dependencies. Pass `-TestSource` with an absolute feed path to
use an offline mirror instead. Each example has its own new local feed. The verifier
copies the locked graphics and text archives into the second feed, checks
the published applications and runs the Skia example at four viewport sizes.
The Skia example accepts an optional directory for PNG diagnostics.
The verifier checks the resolved graph, archive, restored package hash,
published files and rejection cases. It hides the build trees before running
the published application. No packages are uploaded.

Use `-WindowsProbe` on an interactive Windows desktop to run the published
UI Automation probe and the controls sample from local packages. Use `-CompareCheckout` after a Release build to compare the original project's
SDK, imports, references and analyzers against the isolated build. Pass
`-Report` with a new JSON path to retain the results outside the temporary tree.

## Licensing

Copyright (c) 2026 Творческая группа Lidara InDev. Distributed under the
[MIT License](LICENSE). Core and Minimal use the .NET runtime only. The Skia
adapter depends on SkiaSharp 3.119.4 and HarfBuzzSharp 8.3.1.3 (MIT). Its example publishes the upstream
license and native third-party notices. The NuGet packages contain no bundled
fonts, artwork or third-party binaries. The controls example uses Segoe UI supplied by Windows. Native execution has been tested on Windows x64.
The test tools use xUnit and Microsoft.NET.Test.Sdk and are excluded from
the library package. All packages include the license and this README.
