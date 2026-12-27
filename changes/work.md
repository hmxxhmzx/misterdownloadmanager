### Changed

- **MDM Lite for Windows** keeps authenticated downloads in Chrome and uses validated parallel ranges when available. Form and browser-generated downloads keep their original response.

- The Windows development build now uses the upstream Rust UI, Chrome native messaging and MDM transfers. Server range refusal is covered by a byte-for-byte regression test.
