# Mod repository

Create a folder under `mods` named after the mod ID. Upload a versioned ZIP with `mod.json`, the entry DLL, and any runtime files at its root. Place a landscape PNG cover in the same GitHub folder as the ZIP. A 480 × 290 image works well in the menu.

Add an entry to [catalog.json](catalog.json) with the mod ID, display name, version, creator, description, ZIP filename, its SHA-256 digest, and the optional PNG filename. Use the same ID and version in the catalog and manifest. On Windows, get a ZIP’s digest with `Get-FileHash -Algorithm SHA256 <zip>`. Keep the ZIP below 32 MiB and the cover below 1 MiB.

Commit the ZIP, cover, and catalog entry to `main` together. The game reads the catalog each time a player opens **Mod repo** or selects **Refresh**.
