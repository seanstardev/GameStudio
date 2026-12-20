# GameStudio.Core

Portable C# processing for Studio, targeting .NET Standard 2.0. This assembly has
no Avalonia, WebView2, browser, clipboard, filesystem or application-startup dependency.
The host supplies inputs and owns IO, UI dispatch and service lifetimes.

ResourceResponse separately owns exact Resource bookends, metadata/inline parsing
and single-pass live-template rendering. It does not accept patches or perform IO.


## Current extraction

`Response/PatchResponse.cs` owns complete, exact response-marker extraction and
transport newline/BOM normalization. WithoutSummary excludes only an optional
trailing GAMESTUDIO_DIFF_SUMMARY: label after the final REPLACE terminator or V4A End Patch marker when
computing edit identity. It never strips summary-like source inside a replacement. Avalonia's import and clipboard parsers consume
this implementation through a project reference; there is no second native copy.
Returned candidates are immutable and retain source whitespace. Caller-owned scan
budgets, prompt exclusion, binding ownership and canonical validation remain intact.
Seventeen distinct candidates retain the existing overflow sentinel for the host's
sixteen-candidate acceptance limit.

Patch parsing/matching, container reconstruction, module/offline checks and
transactional project/history storage now belong to ProjectEngine. Avalonia hosts
that engine; the browser wrapper transports game messages and presents the game.
Core continues to own response extraction and instruction composition without
a native dependency.


## Build and tests

InstructionExamples learns minimal marked examples from the current Complete
format example section and older supplied Format example/bookend sections.
Current examples take precedence over legacy headings quoted in a task. Both
format examples are embedded with the shared template; changing their section
structure requires coordinated tests/builds.

From the repository root:

```text
dotnet build GameStudio.sln -c Release
dotnet run --project source/GameStudio.Core/.Test/Core.Tests.csproj -c Release
dotnet run --project source/GameStudio.App/.Test/Test.csproj -c Release -- --listening
```

The library's tests run on the installed .NET 10 runtime; the library itself compiles
against .NET Standard 2.0. Tests cover exact routing, incomplete/malformed wrappers,
regex-significant IDs, CRLF and indentation preservation, duplicate/overflow handling,
immutable results, input guards and actual assembly target/dependency metadata.
The integrated solution contains the library, its checks and the Avalonia application.
The native service and Windows clipboard harnesses reference the library directly.

Normal outputs stay in each owning project's bin/obj. Test evidence and temporary
delivery packages may use an isolated workspace; these are not build prerequisites.

PatchFormat.Default is the portable API fallback (v4a), not the Studio feature switch.
Studio explicitly resolves its saved per-agent Default, V4A, Aider or opt-in Aider Explicit preference
through AgentDiffFormats in GameStudio.App. The application default remains Aider.
Compose uses one shared template and only the selected syntax fragment. Embedded resources are built from the same source/GameStudio.Content/Data/Agent/Patch/*.txt inputs for portable composition tests; native Project posting reads those files freshly from the selected Studio root. Neither format requires changing game handbooks. Both inbound parsers remain enabled for in-flight replies and existing history; the default controls new instructions, not stored data.

InstructionExamples reads designated example/bookend sections from the same
embedded project-prompt.txt and patch-format resources, optionally adding
the current supplied instruction text. It returns minimal marked bodies only;
the native host owns hashing, invalid-only comparison, logging and warning
policy. This does not add a second patch validator. Native posting still reads
external request documents freshly; the embedded template supplies standard
examples when manually starting a listener without a new upload.


## Aider marker recognition

Response/AiderSyntax.cs shares the pinned upstream delimiter predicates between
summary identity/framing and Engine parsing; Core is not a second patch engine.
This small Apache-2.0 adaptation ships its own
[license](ThirdParty/Aider-Core-LICENSE.txt) and
[notice](ThirdParty/Aider-Core-NOTICE.txt), including for standalone Core consumers.
The filenames are distinct from Engine's notices to avoid publish-path collisions.


## Aider Explicit — 12 December 2026

Check the
opt-in format header, logical-line arrays, original response location maps, shared
composition, unchanged matching/safety and isolated verification. No agent is enabled
automatically. Source exports and game APIs are unchanged.
