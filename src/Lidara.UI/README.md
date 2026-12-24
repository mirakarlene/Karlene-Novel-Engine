# Lidara.UI.Core

An independent .NET 11 library for hosting a UI view. The current milestone
delivers one immutable empty frame to a synchronous receiver. It does not open
a window, render pixels or require platform, graphics or DI packages.

Create one `UiRoot` per view on its host UI thread. The host owns the receiver.
The initial `TryPresent()` returns true. Subsequent calls return false while
idle. If the receiver throws, the same revision remains pending. Nested
delivery is rejected. Disposal detaches the receiver and is idempotent.
Closing a view during its callback lets that callback finish.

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

Expected console output is `Lidara.UI.Core: frame 1, idle, disposed`. To test a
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
