# GameStudio.Platform

Native system capabilities composed by the host. This netstandard2.0 library
implements Engine's IWorkspaceRecycleBin contract without adding native imports
to Engine or an Avalonia dependency. App references both; Engine never references
Platform. Tests live in .Test and are included in the root solution.

From the repository root:

```text
dotnet build GameStudio.sln -c Release
dotnet run --project source/GameStudio.Platform/.Test/Platform.Tests.csproj -c Release
```

The test recycles a private fixture using the real OS service. Recoverable fixture
items stay in system Trash; it never empties the user's bin. On Windows it checks
the returned Recycle Bin receipt and every file byte. Android refusal checks can
run on Windows; actual mobile trash requires an Android host and provider grants.

DesktopRecycleBin selects Windows COM, macOS Foundation/Objective-C or Linux GIO.
Missing OS services fail; these adapters never permanently delete as a fallback.
The host's separately confirmed Engine operation is described in the deletion guide below. Linux needs the
system GLib/GIO libraries. AndroidDocumentRecycleBin is explicitly constructed with
local-folder to granted content-document mappings; API 37 and provider directory
trash support are required. A future trimmed host must preserve reflected Android
bindings. No Android executable, grant picker or raw-path-to-document mapping is
provided by this library. macOS/Linux/Android runtime behavior remains unverified
on this Windows development machine.

Native contracts:

- [Windows operation flags](https://learn.microsoft.com/en-us/windows/win32/api/shobjidl_core/nf-shobjidl_core-ifileoperation-setoperationflags)
- [Windows PreDelete admission](https://learn.microsoft.com/en-us/windows/win32/api/shobjidl_core/nf-shobjidl_core-ifileoperationprogresssink-predeleteitem)
- [Windows PostDelete receipt](https://learn.microsoft.com/en-us/windows/win32/api/shobjidl_core/nf-shobjidl_core-ifileoperationprogresssink-postdeleteitem)
- [macOS FileManager](https://developer.apple.com/documentation/foundation/filemanager)
- [GIO trash](https://docs.gtk.org/gio/method.File.trash.html)
- [Android DocumentsContract](https://developer.android.com/reference/android/provider/DocumentsContract)
- [Android provider flags](https://developer.android.com/reference/android/provider/DocumentsContract.Document)

See [workspace operations](../GameStudio.Engine/workspace-contract.md) for deletion boundaries and verification status.
