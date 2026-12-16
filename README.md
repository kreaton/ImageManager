# Meta File Indexer

[![Release](https://img.shields.io/github/v/release/kreaton/MetaFileIndexer?include_prereleases)](https://github.com/kreaton/MetaFileIndexer/releases)
[![License: MIT](https://img.shields.io/badge/license-MIT-blue)](LICENSE)
![Windows](https://img.shields.io/badge/platform-Windows-lightgrey)
![.NET 10](https://img.shields.io/badge/.NET-10-lightgrey)
![WPF](https://img.shields.io/badge/UI-WPF-lightgrey)

<img src="MetaFileIndexer.Wpf/Assets/MetaFileIndexer-256.png" alt="Meta File Indexer icon" width="96" align="right" />

**Index a folder tree into a SQLite database of files, metadata and places, then find duplicates, fix dates and extensions, and sort, copy, move and rename files from it.**

Meta File Indexer replaces File Database and ImageArchiver, which are retired, and takes the place lookup and map from GeoLookup. It scans a folder and records every file with the metadata it can read from photos, video, music, PDFs, Office documents and programs. It also records the best date for each photo or video, and where it was taken, as a GeoNames place found from its GPS position. Everything else works from that database, so it is fast even on a slow or large drive.

## Install

**[Download the installer](https://github.com/kreaton/MetaFileIndexer/releases)**: open the newest release and run `MetaFileIndexer-win-Setup.exe`. If your PC doesn't have the .NET 10 Desktop Runtime yet, the installer adds it. Meta File Indexer is in beta, so its releases are GitHub pre-releases.

The installer isn't code-signed, so Windows may warn you about it. To continue, choose **More info → Run anyway**. The app updates itself in the background; the ⓘ button on the top bar has **Check for updates**. To upgrade by hand, run a newer `MetaFileIndexer-win-Setup.exe` and answer **Yes** when it asks to replace the existing installation (**No** just starts the version you have). Your settings, place index and databases are kept.

## How to use it

The tabs are along the coloured bar at the top of the window, next to the name of the database they all work on: click the name to type another path or **Choose...** a file (a new name creates an empty database).

1. **Places** (optional, once): choose **Download** to get the GeoNames place files (about 12 MB for every town of 1,000+ inhabitants worldwide; you can add whole countries for more detail), then **Load index**. The first load builds the index, about 2 seconds; later loads read the saved one.
2. **Scan**: choose a folder and **Scan**. One database can hold several folders. Scanning again reads only files whose size or modified date changed and removes the rows of files that are gone; **Rescan** in the list does this for a folder already in the database.
3. Work from the database:

| Tab | What it does |
|---|---|
| **Files** | Filter by name (wildcards), folder, extensions, kind, size, date, country, region, place, camera, GPS or problems, or with your own SQL condition. The **File date** column says *differs* when the best date isn't the file's own modified date, so dates found in the metadata stand out. Open, show in Explorer, export CSV, delete (to the Recycle Bin), copy, move or bulk rename the selected or all listed files. Beside the list, a map shows every listed file with a GPS position (click a dot to select its file) above a preview of the selected one (rotate it with the buttons, R or L, for viewing only). **Other screen** moves the map and preview to a window of their own, maximized on your second screen when you have one, with the photo on the left and the map on the right; it keeps following the list, and **Dock** (or closing it, or Esc) puts it back. **Fullscreen** (F11, or double-click the preview) browses the listed photos from there, or only the selected ones; ←/→ step, R/L rotate the view, Esc closes. |
| **Duplicates** | Group files by the same name, name without extension, size, date taken, camera and/or contents. **Hash probable matches** computes SHA-256 only for files in a group, stores it in the database and narrows the groups to real copies. **Select extra copies** keeps the best one of each group: no problem first, then the earliest date, then the shortest path. |
| **Fix** | **Dates**: set the created and modified dates of files to the date from their metadata. **Extensions**: rename files whose contents don't match their extension (a PNG named .jpg, say), sidecars included. **Invalid**: list and remove empty, unreadable and cut-off photos and videos. |
| **Statistics** | Overview, extensions, contents, by year and month, date sources, places, cameras, largest files and folders, problems. Double-click a place to list its files. |
| **Places** | The GeoNames files and index, and **Add places** for positions scanned before an index was loaded, or again after changing it. |
| **SQL** | Your own queries on the database, with examples. |

Copy, move and rename use patterns: `{date:yyyy}\{date:MM}` sorts into year and month folders, and `{date:yyyy-MM-dd HH.mm.ss} {place}` names files by when and where they were taken. The tokens are `{name} {ext} {date} {date:format} {n} {n:000} {place} {region} {country} {camera} {folder} {kind} {width} {height}`. Every operation shows its plan first. Taken names get `_1`, `_2`, and files already copied are skipped, so a copy can be repeated. Moved and renamed files keep their database rows, and so do their XMP sidecars.

The map uses OpenStreetMap tiles, so it needs an internet connection, and the Microsoft Edge WebView2 Runtime that comes with Windows 11. Online-only cloud files aren't previewed unless **Read cloud files** is ticked, since showing them would download them.

### Dates

Each photo or video gets one best date: the earliest plausible date from its EXIF, GPS, IPTC, XMP or QuickTime metadata. Placeholder dates such as 1970-01-01, dates before 1800 and dates in the future don't count. A file with no metadata date falls back to its own created or modified date. Every date found is kept in `file_dates`.

### Scan options

| Option | What it does |
|---|---|
| Add places | Looks up the GeoNames place of every GPS position while scanning (needs the index loaded). Without an index, positions are still stored. |
| Parallel reads | How many files are read at once. **Auto** asks Windows about the drive: 8 for SSDs and USB disks, 4 for spinning disks. |
| Check JPEGs are complete | Reads JPEGs to the end to find cut-off ones. Slower; can also be done later from **Fix**. |
| Store all tags | Also keeps every raw tag found, as name/value rows. |
| Read cloud files | Also opens OneDrive/iCloud/Dropbox placeholders. **This makes the provider download them.** Off by default: placeholders still get their name, size and dates. |

## Where things are kept

| What | Where |
|---|---|
| Your databases | Wherever you choose; one database can hold several folders |
| Settings | `%APPDATA%\MetaFileIndexer\settings.json` |
| GeoNames downloads, the place index, the map's browser cache | `%LOCALAPPDATA%\MetaFileIndexer.Data` |
| The app itself | `%LOCALAPPDATA%\MetaFileIndexer` (the installer's default) |

Uninstalling removes only the app, so the downloads and the index are still there if you install it again. Versions before 0.1.6 kept the data in the app's folder; the first start of a newer version moves it.

## The database

| Table | Contents |
|---|---|
| `roots`, `scans` | The scanned folders, and one row per scan |
| `files` | Path, name, extension, kind, size, dates (ISO 8601 UTC), attributes, detected content type, problem, best date and its source, SHA-256 |
| `file_dates` | Every date found in a file's metadata, by source |
| `image_meta`, `media_meta`, `document_meta`, `executable_meta` | Typed metadata per kind of file |
| `locations` | GPS position, and the GeoNames place, region and country with its distance |
| `tag_names`, `metadata_tags` | Every raw tag, when stored; view: `metadata_tags_view` |

The view `file_view` joins the files with their camera, dimensions, duration and place:

```sql
SELECT country, place, substr(best_date, 1, 4) AS year, COUNT(*) AS photos
FROM file_view WHERE place IS NOT NULL GROUP BY country, place, year ORDER BY photos DESC;
```

## Building

```powershell
dotnet build MetaFileIndexer.slnx
dotnet test MetaFileIndexer.Tests
```

Every push to `main` builds a new release: `.github/workflows/release.yml` runs the tests, then `MetaFileIndexer.Wpf/BuildRelease.ps1`, which publishes the app, packs it with [Velopack](https://velopack.io) and uploads it as a GitHub pre-release. `.\MetaFileIndexer.Wpf\BuildRelease.ps1 -LocalOnly` builds an installer without uploading. The icon is drawn in code: `dotnet run tools/make-icon.cs -- MetaFileIndexer.Wpf/Assets`.

Projects: `MetaFileIndexer.Core` (scanning, database, geo index, operations; no UI), `MetaFileIndexer.Wpf` (the app), `MetaFileIndexer.Tests` (xUnit, on generated files and synthetic GeoNames data). `Scanner.RunAsync` is a plain API, so a future watcher or service can keep a database up to date by calling it.

## License & Authorship

This project is distributed under the terms of the [MIT License](LICENSE).

**AI authorship note:** Most of the source code in this repository was generated with AI coding agents (Claude Code), under my direction and review. Purely AI-generated material may not be eligible for copyright protection in some jurisdictions. To the extent any part of this project is protected by copyright, it is licensed under the MIT License, and the license's warranty and liability disclaimers apply to the project as a whole.

<!-- notices:start -->
### Independent development

Meta File Indexer is an independent, personal project developed by Per Hejndorf. It is not affiliated with, endorsed by or sponsored by Microsoft, GeoNames or any other rights holder. Product names and logos are trademarks of their respective owners and are used only to identify the services and tools the project works with.

### Third-party notices and asset provenance

[THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md) lists every third-party library, data source and service the project uses, with version, licence, source and whether it was modified. It also records where the icon and images came from and how they are licensed. Place data © GeoNames, [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/).
<!-- notices:end -->
