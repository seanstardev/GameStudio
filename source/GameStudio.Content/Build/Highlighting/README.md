# Offline source highlighting

The [Explorer builder](../../../GameStudio.StudioExplorer/build.mjs) embeds the worker string exported by
[worker-source.mjs](worker-source.mjs). Create a dedicated Blob worker and post an
array of objects containing text and language. The response is one transferable
Uint32Array per input, containing sorted start, exclusive end and colour triples.
Offsets are UTF-16 indices into the original string. The five styles are keyword,
string, number, comment and property. Unknown grammars and tokenisation failures
produce empty ranges. The host owns cancellation, timeouts and rendering.
Never run, import or render inspected markup as HTML.

The App build also embeds [the resource viewer](resource-preview.html) with this worker using [resource-preview.mjs](resource-preview.mjs).
The WebView applies CSS highlights to one encoded text node. No resource text enters the script.
Run NativeUi with `--resource-transport` to verify literal source and HTML preview state.

## Dependency maintenance

[PrismJS 1.30.0](https://www.npmjs.com/package/prismjs/v/1.30.0) is vendored under
the [MIT licence](vendor/prism.LICENSE). No runtime downloads or npm install are
needed to build Explorer. In an isolated folder install the pinned package with
scripts disabled. To reproduce vendor/prism.min.js, read these UTF-8 files under
node_modules/prismjs/components in order, trim each, join with LF and end with LF.

    prism-core.min.js
    prism-markup.min.js
    prism-css.min.js
    prism-css-extras.min.js
    prism-clike.min.js
    prism-javascript.min.js
    prism-json.min.js
    prism-typescript.min.js
    prism-python.min.js
    prism-csharp.min.js

On upgrades review those components and their dependencies, copy the package
LICENSE to vendor/prism.LICENSE and update the SHA-256 in worker-source.mjs.
Rebuild Explorer and run the [worker tests](../../../GameStudio.StudioExplorer/.Test/explorer-highlighting.test.mjs).
Run that test file directly with Node and optional paths to mixed HTML resource
files to exercise real local examples. Resources stay outside the build.
