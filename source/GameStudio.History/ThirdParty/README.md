# Dependency notices

This production history module uses VCDiff 5.0.0 (Apache-2.0), with SharpCompress explicitly
raised to 0.48.0 (MIT) because 0.46.3 has a published advisory. No warning was
suppressed. RecyclableMemoryStream and Newtonsoft.Json are MIT dependencies.
Microsoft runtime/support packages carry their packaged licences/notices.

packages.json records exact restored package versions, declared licences/URLs,
authors/copyright and the notice files copied from their NuGet archives.
VCDiff-LICENSE.txt, SharpCompress-LICENSE.txt and RecyclableMemoryStream-LICENSE.txt
retain upstream licences absent from those package archives. The VCDiff source
version is b4e0311afaaabc267232a5fded729c0e5c0879a4. No upstream source was modified.
SharpCompress licence was retrieved from its 0.48.0 tag; the Microsoft memory-stream
licence was retrieved from upstream master. Package locks pin compiled dependencies.

The project copies/packs these notices under ThirdParty/GameStudio.History,
including when referenced by the native app. The dedicated output path avoids
collisions with other libraries' notice indexes. No upstream source was modified.
