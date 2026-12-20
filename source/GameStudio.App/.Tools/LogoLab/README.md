# Game Studio icon lab

Run ../view-icons.cmd for Windows previews. The PowerShell host uses WebView2
from the local NuGet cache and installed runtime. Its window, taskbar and tray
icon update with the selected design. Check the overflow menu for the tray icon.
Closing the window removes it.

Source SVG follows ../../Assets/game-studio.svg on disk. Save edits in your
vector editor to refresh the preview. Open SVG loads another local file once.
Studio SVG returns to the watched master. The browser fallback needs both
IconLab.html and IconLab.js. Use Open SVG there to load or refresh artwork.

Select a size to inspect physical pixels. Windows scale changes the simulated
contexts. Set as reference freezes a comparison. Copy variant creates an
editable alternative. Use Scale from 96 px for the Studio window preview. Browser
rasterisation may differ from SkiaSharp, Avalonia and Windows. The on-disk ICO
is a separate comparison and only changes when regenerated.

Export PNG at the selected size, ICO at all nine sizes or SVG for exploration.
Raster options such as pixel letters and resampling do not carry into the
scalable export. Keep the named layers and transform required by StudioBranding
when editing the master. The lab never overwrites Studio assets automatically.

Use Compare against to preview the selected SVG as a Graphite window icon
or an index.html icon, or inspect the actual ICO on disk. Open SVG substitutes
a trial source for the SVG previews. Editing a preset brings its controls to
the top. Return to Source SVG for the comparison panel.

Inspect game HTML reads the first MiB of a Studio export, looking for the
publisher's embedded SVG link before the bundle. It never runs the game.
The publisher uses the optional host/favicon.svg entry inside the game
catalog. It embeds no default icon if the entry is absent. There is no
separate game icon setting in the lab.

The App build automatically regenerates the EXE icon when needed.
See ../../Assets/README.md for build details. The Content build embeds the
master directly in the offline editor. Run IconLab.ps1 -Check in Windows
PowerShell with STA for a hidden two-variant smoke test.
