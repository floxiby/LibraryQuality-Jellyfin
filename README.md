# Library Quality

A native Jellyfin administrator plugin for auditing library metadata and safely maintaining tags, studios, and metadata locks.

[Documentation complète en français](README.fr.md) · [Releases](https://github.com/floxiby/LibraryQuality-Jellyfin/releases)

## Compatibility

Jellyfin Server 12.4.0 (.NET 10). No JavaScript Injector, external database access, or third-party metadata API required by the plugin.

## Installation

1. Open the Jellyfin administrator Dashboard, then Plugins / Repositories.
2. Add a repository named **Library Quality** using this URL:

   ```text
   https://raw.githubusercontent.com/floxiby/LibraryQuality-Jellyfin/main/manifest.json
   ```
3. Install Library Quality from the plugin catalog and restart the server.

For manual installation and upgrading from Tag Cleaner or Metadata Manager, follow the [French documentation](README.fr.md). The historical plugin GUID and backup paths remain unchanged. Stop Jellyfin and copy the old configuration XML to the new assembly-based filename before restarting, as described in the French documentation.

## Features

- Read-only quality analysis: missing images, title, synopsis, dates, genres, studios and external IDs; possible language issues, contradictions and duplicates.
- Per-media-type and per-library check profiles, filters, CSV exports, persistent ignored findings and a weighted global score.
- Tag inventory, canonical spelling, whitelist, merges and cleanup.
- Metadata lock policies, studio maintenance for series, and tag propagation from collections.
- Preflight plans, confirmation for sensitive changes, access-tag protection, cancellation, backups, history and restoration.
- Optional scheduled maintenance, disabled by default, and complete configuration export/import.

The quality scan is manual and never changes metadata. Language and duplicate detection are heuristic. Reports count findings rather than affected media. A medium with only warnings contributes 90%, a medium with an active anomaly contributes 0%, and a medium without penalizing findings contributes 100%. Multiple findings are not accumulated within one medium.

The administration interface is currently in French.

## Development

```sh
node ui/build.cjs --check
dotnet restore TagCleaner.csproj
dotnet build TagCleaner.csproj -c Release --no-restore
dotnet run --project tests/Integration.csproj -c Release
npm ci
npm test
```

Edit interface sources in `ui/`, then regenerate the embedded page using `node ui/build.cjs`. Commit both the sources and generated `config.html`.

## Safety and limitations

Back up Jellyfin before running maintenance. Review the simulation when uncertain. Backups protect affected fields, not the whole server. The plugin cannot prevent external Jellyfin tasks or other plugins from changing items concurrently. The checks are not a physical media or image-file integrity test. See [validation notes](VALIDATION.md).

Author: **floxiby**.

License: GNU GPL v3.0.
