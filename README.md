# Jellyfin IAFD

Jellyfin IAFD is a Jellyfin/Emby metadata and image plugin that uses IAFD as its only data source.

## Features

- Searches IAFD using the video title and release date when available.
- Retrieves scene title, synopsis, studio/distributor, release date, cast, directors, and cover art when provided by IAFD.
- Looks up actor photos on IAFD.
- Normalizes actor names using the bundled actor data.

Genres are not currently retrieved from IAFD.

## File naming

Include the scene title in the filename. A release date can also be included, for example:

```text
Scene Title - 2024-01-31.mp4
2024-01-31 - Scene Title.mp4
```

The plugin searches using the full filename-derived title and may retry with the part after a common delimiter (` - `, ` – `, ` — `, or ` | `).

## Build

The renamed plugin has not been published yet. Build it locally with:

```sh
dotnet build Jellyfin.Plugin.IAFD.sln --configuration Release
```

For manual installation, use `Jellyfin.Plugin.IAFD/bin/Release/net8.0/Jellyfin.Plugin.IAFD.dll` and follow the [Jellyfin plugin instructions](https://jellyfin.org/docs/general/server/plugins/index.html).
