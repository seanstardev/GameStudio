# Vendored module tooling

Pinned upstream packages and archive integrity are recorded in packages.json.

- es-module-lexer 3.0.5: minimal asm.js distribution, MIT, from
  https://github.com/guybedford/es-module-lexer. No WASM or network initialization.
- Acorn 8.19.0: ES module parser distribution, MIT, from
  https://github.com/acornjs/acorn. Used only by trusted Studio validation.

License texts are adjacent. Acorn's license is prepended to its shipped module;
the generated standalone lexer factory includes the lexer license. Run
`node source/GameStudio.Content/Build/Shell/build-lexer.mjs` after an intentional pinned lexer update, then build
Studio with `dotnet build GameStudio.sln`. These build-time packages are embedded in the
application; published games need no npm, parser download or dependency server.
Games retain only the small embedded lexer and native browser module loading.
