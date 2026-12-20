# Game Studio identity

`game-studio.svg` is the editable GS master. Its Graphite disc and light
outlined letters have no font dependency. The EXE, PNG and offline editor
use the plain SVG colours. All nine ICO frames use the same geometry.
Render each frame to a 2x raster before reducing it with Lanczos3. A direct
SVG resize can bypass the filter. The portable PNG uses the 256 px frame.
StudioIconRasterizer applies the same sampling policy to live themed windows.

StudioBranding reads the named disc and monogram on each palette change.
Keep their fill and data-theme-fill attributes, the disc centre and radius,
and the letter-g and letter-s paths with individual six-value matrix
transforms. Graphite uses fill. Other palettes use data-theme-fill as their
colour inputs.

Build GameStudio.App after editing the master. GenerateStudioIcons runs when a
master or GameStudio.Build changes, or a PNG or ICO is missing. SkiaSharp
renders the fixed disc and letter geometry. The generator shares the
Lanczos reduction code with Studio's window icons. The tool restores via NuGet.
Windows can cache icons for pinned shortcuts.

The Content build embeds the SVG in the offline editor's tab and toolbar.
Published games can provide their own host/favicon.svg in the game catalog.
See the [icon lab](../.Tools/LogoLab/README.md) to compare these renderings.
