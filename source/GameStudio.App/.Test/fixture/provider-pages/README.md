# Provider page fixtures

qwen-literal.html and qwen-virtual.html are reduced inert structures from the
12 December 2026 captures. Class names and editing/viewer semantics document their
origin; production code does not select by those names. Conversation text, source
payloads, images, links and provider scripts are omitted. Tests supply synthetic
patches. Small fixed test CSS is not Qwen's original layout.

Run the offline regression suite from the checkout root with Node.js 20+
and Chrome. Set CHROME_BIN if Chrome is installed outside its default location.

`node source/GameStudio.App/.Test/check-provider-pages.mjs`

The default suite uses synthetic content. Optional capture and action probes
require a separate local evidence manifest and matching private files. Keep
those out of version control. Never substitute live pages for offline tests.
