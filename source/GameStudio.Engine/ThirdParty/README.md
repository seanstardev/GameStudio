# Third-party notices

Keep these notices with redistributed library binaries and generated runtime
assets. The package lock is the resolved dependency authority; do not substitute
the audit's earlier candidate graph for the actual restored graph.

- Aider SEARCH/REPLACE at pinned revision 5dc9490bb35f9729ef2c95d00a19ccd30c26339c:
  Apache-2.0. [Licence](Aider-LICENSE.txt), [adaptation notice](Aider-NOTICE.txt).
  C# source adaptation; no added runtime or native dependency.
- OpenAI Codex V4A parser/matcher/updater adaptation at pinned commit 494c43b0c53d946a7e9ea7226116413fa5b74af5:
  Apache-2.0. [Licence](Codex-LICENSE.txt), [provenance, modifications and upstream notice](Codex-NOTICE.txt).
  This is source adapted into C#, not a native binary or added runtime dependency.
- System.Text.Json 11.0.1 and the .NET support packages resolved in
  [packages.lock.json](../packages.lock.json): MIT; copyright Microsoft Corporation,
  .NET Foundation and contributors. [Retained licence](DotNet-LICENSE.txt) and
  [System.Text.Json package notices](System.Text.Json-NOTICES.txt).
- The emitted JavaScript loader includes the existing es-module-lexer runtime;
  copyright Guy Bedford, MIT. [Retained licence](es-module-lexer.LICENSE).
  The loader's provenance and refresh tool are described in the
  [library README](../README.md). The trusted Host uses the bundled Acorn parser for static validation.

## Offline JavaScript formatter

[fracturedjsonjs 5.1.0](../Library/vendor/fracturedjsonjs-5.1.0.mjs), MIT,
copyright 2024 Jesse Brooke. [Retained licence](FracturedJsonJs-LICENSE.txt).
Host library only. No dependency on npm at runtime. To reproduce from a
temporary directory, unpack the npm archive below, then use esbuild 0.25.12
with the indicated flags and copy the output and package/LICENSE to their
respective locations. Use the same release as the native formatter and rerun
the comparison suites before upgrading.

~~~text
npm pack fracturedjsonjs@5.1.0 --ignore-scripts
tar -xf fracturedjsonjs-5.1.0.tgz
esbuild package/dist/index.js --bundle --platform=browser --format=esm --target=es2020 --minify --banner:js="/*! fracturedjsonjs 5.1.0 | MIT | Copyright (c) 2024 Jesse Brooke | See ../../ThirdParty/FracturedJsonJs-LICENSE.txt */" --outfile=fracturedjsonjs-5.1.0.mjs
~~~

Archive SHA-256 E2A23539A10C3C6267AA02EFFB511A631BD4AE62B9ABD17435D811E40F89281F.
Bundle SHA-256 94906F6E8ADFC8FADDBED9459C5A1240866B931ABC728F3237FF02D61DFF85EB.

## Native packages

NuGet supplies the packages and their expression-based licence metadata. These
copies preserve redistribution notices alongside source; no new package licence
or project licence is created here. No OS-native package assets are intended.
