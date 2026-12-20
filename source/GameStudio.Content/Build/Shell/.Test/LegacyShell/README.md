# Frozen JavaScript backend oracle

This is the pre-retirement generated wrapper captured on 30 November 2026.
It is test evidence only and is never shipped or loaded by Avalonia. The legacy
browser acceptance suite exercises its old JS backend independently. The current
wrapper is covered by thin-wrapper-browser.mjs and the native engine fixtures.

The maintained old JS parser/store sources remain available for parity vectors,
legacy regression and build-support tests. They are not in studio/build.mjs and
are not a browser-only Studio saving fallback. Do not restore them to production
to make a historical test pass. Game runtime loaders are a different responsibility.
