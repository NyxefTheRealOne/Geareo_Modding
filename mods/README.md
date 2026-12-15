# Mod repository

Create a folder under `mods` named after the mod ID. Keep the mod’s source, artwork, and demo files inside that folder. Upload a versioned ZIP with `mod.json`, the entry DLL, and runtime files at its root. Place a landscape PNG cover in the same folder as the ZIP. A 480 × 290 image works well in the menu.

Add the mod’s ID, display name, version, creator, short description, ZIP filename, its SHA-256 digest, and optional cover filename to [catalog.json](catalog.json). Keep the ZIP below 32 MiB and the cover below 1 MiB. On Windows, get a ZIP’s digest with `Get-FileHash -Algorithm SHA256 <zip>`.

Commit the ZIP, cover, and catalog entry to `main` together. The game reads the catalog each time a player opens **Mod repo** or selects **Refresh**.
