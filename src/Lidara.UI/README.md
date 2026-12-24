# Lidara.UI.Core

An independent .NET 11 library for a retained component tree. The host supplies
a synchronous frame receiver. Frames currently identify revisions only.
No windowing, graphics, layout or DI packages are required.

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

## Build and test

Run from the directory containing `Lidara.UI.slnx` with a stable .NET 11 SDK.

```sh
dotnet restore Lidara.UI.slnx --locked-mode
dotnet build Lidara.UI.slnx -c Release --no-restore
dotnet test Lidara.UI.slnx -c Release --no-build
```

## Run the package-only example

`samples/Minimal` is tracked as solution files so it cannot force package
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
pwsh -NoProfile -File tools/Verify.ps1
```

PowerShell 7.4 or newer is required. The script creates disposable producer,
consumer and publish directories with separate caches. It uses NuGet.org for
the locked test dependencies. Pass `-TestSource` with an absolute feed path to
use an offline mirror instead. Only the local package feed serves the example.
The verifier checks the resolved graph, archive, restored package hash,
published files and rejection cases. It hides the build trees before running
the published application. No packages are uploaded.

Use `-CompareCheckout` after a Release build to compare the original project's
SDK, imports, references and analyzers against the isolated build. Pass
`-Report` with a new JSON path to retain the results outside the temporary tree.

## Licensing

Copyright (c) 2026 Творческая группа Lidara InDev. Distributed under the
[MIT License](LICENSE). The library and example use only the .NET runtime.
No third-party implementation, artwork, fonts or themes are bundled.
The test tools use xUnit and Microsoft.NET.Test.Sdk and are excluded from
the library package. The package includes the license and this README.
