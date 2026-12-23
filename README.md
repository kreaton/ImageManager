# Image Manager

[![Release](https://img.shields.io/github/v/release/kreaton/ImageManager)](https://github.com/kreaton/ImageManager/releases)
[![License: MIT](https://img.shields.io/badge/license-MIT-blue)](LICENSE)
![Windows](https://img.shields.io/badge/platform-Windows-lightgrey)
![.NET 10](https://img.shields.io/badge/.NET-10-lightgrey)
![WPF](https://img.shields.io/badge/UI-WPF-lightgrey)

⭐ If Image Manager earns a place on your machine, [star it on GitHub](https://github.com/kreaton/ImageManager) — it's free, made by one developer, and stars are how other people find it. I'd also be grateful if you <a href="https://www.buymeacoffee.com/phejndorf"><img src="https://img.shields.io/badge/buy%20me%20a%20coffee-FFDD00?style=flat&logo=buymeacoffee&logoColor=black" alt="buy me a coffee ☕" align="top"></a> to show your appreciation.

⬇️ **[Download the installer](https://github.com/kreaton/ImageManager/releases/latest/download/ImageManager-win-Setup.exe)** · [How to install](#install)

<img src="ImageManager.Wpf/Assets/ImageManager-256.png" alt="Image Manager icon" width="96" align="right" />

**Index a folder tree into a SQLite database of files, metadata and places, then find photos on a map, sort them into folders by date, camera or place, find duplicates, and fix dates and extensions.**

Image Manager replaces File Database and ImageArchiver, which are retired, and takes the place lookup and map from GeoLookup. It scans a folder and records every file with the metadata it can read from photos, video, music, PDFs, Office documents and programs. It also records the best date for each photo or video, and where it was taken, as a GeoNames place found from its GPS position. Everything else works from that database, so it is fast even on a slow or large drive.

![Image Manager: a list of photos beside a map of where they were taken and a preview](images/screenshot.png)

<sub>The screenshot uses made-up data.</sub>

## Install

**[Download the installer](https://github.com/kreaton/ImageManager/releases/latest/download/ImageManager-win-Setup.exe)** and run it. If your PC doesn't have the .NET 10 Desktop Runtime yet, the installer adds it.

The installer isn't code-signed and not many people have downloaded it yet, so expect warnings along the way.

The [illustrated install guide](https://kreaton.github.io/WindowsApps/#install) shows each step, and also covers [other blockers](https://kreaton.github.io/WindowsApps/#blocked) such as Smart App Control, antivirus and work PCs.

**You only need to install it once: the app updates itself.** It checks for a newer version each time it starts, downloads it in the background and installs it when you close the app.

To upgrade by hand, run a newer `ImageManager-win-Setup.exe` and answer **Yes** when it asks to replace the existing installation (**No** just starts the version you have). Your settings, place index and databases are kept.

**Coming from Meta File Indexer?** That is what Image Manager was called up to version 1.0.1. It doesn't update itself into Image Manager, because the installer's name changed: install Image Manager once, then uninstall Meta File Indexer in **Settings → Apps**. The first time Image Manager starts it takes over Meta File Indexer's settings, its database (`Documents\MetaFileIndexer.db` stays where it is and is opened as before), and its downloaded GeoNames files, place index and map cache. Old links to `github.com/kreaton/MetaFileIndexer` lead here.

## Quickstart

Sort a photo library into year and month folders in five minutes:

1. Run the installer, and start **Image Manager**. It opens on **Scan**.
2. On **Scan**, **Browse...** to your photo folder, or drop the folder on the page, and click **Scan**. The database goes in the folder as `ImageManager.db`. Wait for the count at the bottom to finish.
3. On **Files**, click **Search** to list everything found. Click a dot on the map or a row to preview a photo.
4. On **Export**, **Browse...** to an empty output folder, keep the pattern `{yyyy}\{mm}` and **Images**, and click **Preview** to see where every photo will go.
5. Click **Export**. Your photos are copied (never moved, unless you tick **Move instead of copy**) into `2021\03`, `2021\04` and so on. Run it again later and only new photos are copied.

Optional: on **Places**, **Download from GeoNames...** and **Load index** before you scan, so photos with GPS get a place name you can filter, sort and export by.

## Getting started

The tabs are along the coloured bar at the top of the window: **Files, Duplicates, Fix, Export, Statistics, SQL, Log, Places, Scan**. Next to them is the name of the database they all work on; click it to change it on **Scan**. The first time, the app opens on **Scan**.

1. **Get place names (optional, once).** On **Places**, choose **Download from GeoNames...** to get the place files: about 12 MB for every town of 1,000+ inhabitants worldwide, and you can add whole countries for every village and hill. Then **Load index**. The first load builds the index in about 2 seconds; later loads read the saved one.
2. **Scan a folder.** On **Scan**, choose a folder (**Browse...**, type it, or drop it anywhere on the page) and **Scan**. Its database is `ImageManager.db` in the folder itself, so choosing the folder again opens it, and moving, renaming or copying the folder takes the database along: the paths in it are updated when you open it at the new place. For a folder that can't be written to, or to keep several folders in one database, type or **Choose...** another place under **Database**; it is remembered for the folder. **In the folder** goes back to the default. A new database is only made when you click **Scan**. Scanning again reads only the files whose size or modified date changed, and drops the rows of files that are gone. **Rescan** in the list does this for a folder already in the database.
3. **Work from the database.** Everything below reads the database, not the disk, so it is quick even on a slow or very large drive.

## What you can do

### Find photos and see where they were taken

On **Files**, filter by name (wildcards such as `IMG_*.jpg`), folder, extensions, kind, size, date, country, region, place, camera, GPS, invalid files, poor image quality or your own SQL condition, then **Search** (or press Enter in any box). The SQL box takes only a condition, the part after WHERE in `SELECT … FROM file_view WHERE …`; **Build...** next to it lists the columns you can use, builds the condition from ticked columns and comparisons, and counts the matches before you search. With a photo selected, the preview shows its quality check under the picture. The **Location** column shows place, region and country together. The **File date** column says *differs* when the best date isn't the file's own modified date, so dates found in the metadata stand out.

Beside the list, a map shows every listed file with a GPS position; click a dot to select its file. Below it is a preview of the selected file; rotate it with the buttons, R or L (for viewing only, the file isn't changed).

- **▾ Map** folds the map away so the preview gets all the room, and opens it again.
- **Map and preview** hides or shows the whole panel.
- **Other screen** moves the map and preview to a window of their own, maximized on your second screen when you have one, with the photo on the left and the map on the right. It keeps following the list; **Dock**, closing it or Esc puts it back.
- **Fullscreen** (F11, or double-click the preview) browses the listed photos from the selected one, or only the selected ones. ←/→ step, R/L rotate the view, Esc closes.

The map uses OpenStreetMap tiles, so it needs an internet connection and the Microsoft Edge WebView2 Runtime that comes with Windows 11.

### Sort all your photos into folders by date, camera or place

On **Export**, choose an output folder and a folder pattern, for example:

| Pattern | Gives |
|---|---|
| `{yyyy}\{mm}` | `2021\03` |
| `{yyyy}\{mm}\{dd}` | `2021\03\14` |
| `{yyyy}\{yyyymmdd}` | `2021\20210314` |
| `{kind}\{yyyy}\{mm}\{location}` | `image\2021\03\Aarhus, Midtjylland, Denmark` |
| `{camera}\{contents}\{yyyy}\{mm}` | `Apple iPhone 12\heif\2021\03` |
| `{country}\{region}\{place}\{yyyy}` | `Denmark\Midtjylland\Aarhus\2021` |

**File names** gives the files new names with the same tokens; the extension is kept, and `{name}` alone keeps the names as they are:

| Pattern | Gives |
|---|---|
| `{date:yyyy-MM-dd HH.mm.ss}` | `2021-03-14 15.09.26.jpg` |
| `[{location} - ]{name}` | `Aarhus, Midtjylland, Denmark - IMG_0412.jpg`, or `IMG_0412.jpg` for a photo without a location |
| `{folder} - {name}` | `Summer holiday - IMG_0412.jpg` |

Then pick which files: **Images** (the default), **Videos**, **Images and videos**, **Files matching the Files filters**, or **All files**. Choose whether the dates come from **the file date** (Explorer's Date modified, the default) or **the best date** (when the photo was taken).

**Preview** lists where every file would go, without writing anything; **Export** copies them (or moves them, with **Move instead of copy**). Files already in the output folder are left alone. Two options, which can be combined, leave files out: **Skip files exported before** leaves out files that the output folder already has (same new name and size), so an export can be repeated and copies only what is new; **Skip duplicates among the files** exports only the first of files with identical contents, whatever their names. Online-only iCloud/OneDrive files are left out by default, since copying them would download them. Files without a value go to a folder of their own, such as `nodate`, `nolocation` or `nocamera`.

### Copy, move or rename a few files

On **Files**, select files (or none, for every file listed) and choose **Copy to...**, **Move to...** or **Rename...**. You can sort them into folders with a pattern and give them new names, such as `{date:yyyy-MM-dd HH.mm.ss} {place}`. Every operation shows its plan first.

### Find and remove duplicates

On **Duplicates**, tick what copies have in common: name, name without extension, size, date taken, camera and/or contents, then **Find**. **Hash probable matches** computes SHA-256 only for files in a group, stores it, and with **contents** ticked narrows the groups to real copies. **Select extra copies** keeps the best one of each group (no problem first, then the earliest date, then the shortest path) and selects the rest, ready to delete to the Recycle Bin or move away. The criteria on **Files** apply here too: only files that fit them are compared with each other, and the groups follow when you change them. Untick **Only files matching the Files filters** to compare every file.

**Photos that look alike** finds resized, re-saved, lightly edited and burst copies that no hash would match. While scanning, **Image quality** also stores each photo's *dHash*: a 64-bit fingerprint saying, for a 9 × 8 gray miniature, whether each cell is brighter than its right neighbour. Photos that look the same differ in only a few bits; the slider sets how many may differ, from 0 (the same fingerprint) to 12. Each group is gathered around its largest photo, which is marked **keep**, so photos that only resemble a neighbour can't be chained together. The fingerprint compares light and dark areas, not content: at a loose setting, unrelated photos with similar composition can land in a group, so look before deleting. Photos scanned before this existed get their fingerprint at the next scan.

Groups are shown as **Thumbnails** (a heading per group, each photo with its size, date and quality problems) or as a **List**. Ctrl- or Shift-click to select several, **Del** to delete, and double-click or Enter to compare a group full screen with the arrow keys.

### Fix wrong dates, wrong extensions and broken files

On **Fix**, choose what to fix and **Preview** to list the files and what would change, then **Apply** to the selected files (or every file listed):

- **Dates**: set the created and modified dates of files to the date taken from their metadata. Handy after a copy or download reset them.
- **Extensions**: rename files whose contents don't fit their extension (a PNG or HEIC named .jpg, say), XMP sidecars included.
- **Invalid files**: list and delete empty, unreadable and cut-off photos and videos. **Check JPEGs now** reads JPEGs to the end to find the cut-off ones.

Tick **only files matching the Files filters** to fix just part of the database.

### See what is on a drive

**Statistics** has an overview, and files by kind, extension, contents, year, month, date source, place and camera, the largest files and folders, and problems. Double-click a place to list its files, or a file or folder to show it in Explorer.

### Ask your own questions

**SQL** runs your own read-only queries on the database, with examples to start from. See [The database](#the-database) for the tables.

### Keep a record

**Log** lists every file changed, moved, renamed or deleted in this session, with the old and new values. **Save...** keeps it as a text file.

## Reference

### Patterns

Copy, move, rename and Export use the same tokens:

| Token | Becomes |
|---|---|
| `{yyyy}` `{yy}` `{mm}` `{dd}` `{yyyymmdd}` | Parts of the date |
| `{date}` `{date:format}` | The date as `yyyyMMdd_HHmmss`, or in any .NET format such as `{date:yyyy-MM-dd HH.mm.ss}` |
| `{place}` `{region}` `{country}` `{location}` | Where it was taken; `{location}` is all three |
| `{camera}` `{kind}` `{contents}` | Camera make and model, kind (image, video...), what the first bytes say the file is (jpeg, heif, png...) |
| `{name}` `{ext}` `{folder}` `{width}` `{height}` | Name without extension, extension, parent folder's name, pixels |
| `{n}` `{n:000}` | A counter |

A part in square brackets is left out when a token in it has no value: `[{place} ]{name}`. Without brackets a word such as `noplace` or `nodate` takes its place. Brackets with no token in them are ordinary characters; `[[{place}]]` puts brackets around the value. In a folder pattern `\` separates folders. A name that is taken gets `_1`, `_2` and so on. A new name without `{ext}` keeps its extension. Moved and renamed files keep their database rows, and so do their XMP sidecars.

### Dates

Each photo or video gets one best date: the earliest plausible date from its EXIF, GPS, IPTC, XMP or QuickTime metadata. Placeholder dates such as 1970-01-01, dates before 1800 and dates in the future don't count. A file with no metadata date falls back to its own created or modified date. Every date found is kept in `file_dates`.

### Scan options

| Option | What it does |
|---|---|
| Add places | Looks up the GeoNames place of every GPS position while scanning (needs the index loaded). Without an index, positions are still stored; **Add missing places** on **Places** does it later. |
| Parallel reads | How many files are read at once. **Auto** asks Windows about the drive: 8 for SSDs and USB disks, 4 for spinning disks. |
| Image quality | On by default. Decodes every photo (JPEG, HEIC, WebP, TIFF) to measure its sharpness, brightness and contrast, and flags blurry, soft, dark, bright, low-contrast, blank and damaged ones. It also stores the fingerprint that **Photos that look alike** on **Duplicates** uses. The **Files** tab shows them in the **Quality**, **Sharpness**, **Brightness** and **Contrast** columns, and **Only poor quality** lists the flagged ones. It reads the whole photo, so a scan takes longer; with it on, a rescan also reads unchanged photos that have no quality yet. The limits are strict on purpose: fog, night shots and soft backgrounds can be flagged without being faulty. |
| Check JPEGs are complete | Reads JPEGs to the end to find cut-off ones. Slower; can also be done later from **Fix**. |
| Store all tags | Also keeps every raw tag found, as name/value rows. |
| Read cloud files | Also opens OneDrive/iCloud/Dropbox placeholders. **This makes the provider download them.** Off by default: placeholders still get their name, size and dates, but aren't previewed. |
| Full rescan | Reads every file again, not only the changed ones. |

## Where things are kept

| What | Where |
|---|---|
| Your databases | `ImageManager.db` in the scanned folder, or wherever you choose; one database can hold several folders |
| Settings | `%APPDATA%\ImageManager\settings.json`. Windows open at the same time share it and the last one closed wins, so the app warns when another is open |
| GeoNames downloads, the place index, the map's browser cache | `%LOCALAPPDATA%\ImageManager.Data` |
| The app itself | `%LOCALAPPDATA%\ImageManager` (the installer's default) |

Uninstalling removes only the app, so the downloads and the index are still there if you install it again. Meta File Indexer, the name before 2.0, kept the data in `%LOCALAPPDATA%\MetaFileIndexer.Data` (and before 0.1.6 in its app folder), and its settings in `%APPDATA%\MetaFileIndexer`; the first start of Image Manager moves the data over and reads those settings.

## The database

| Table | Contents |
|---|---|
| `roots`, `scans` | The scanned folders (with their path relative to the database, when they are in its folder), and one row per scan |
| `files` | Path, name, extension, kind, size, dates (ISO 8601 UTC), attributes, detected content type, problem, best date and its source, SHA-256 |
| `file_dates` | Every date found in a file's metadata, by source |
| `image_meta`, `media_meta`, `document_meta`, `executable_meta` | Typed metadata per kind of file |
| `locations` | GPS position, and the GeoNames place, region and country with its distance |
| `image_quality` | The quality check of a photo: sharpness, brightness, contrast, the share of very dark and very bright pixels, problems (such as `dark, blurry`), decoder warnings, why it couldn't be read, and `dhash`, the 64-bit fingerprint for finding photos that look alike (stored as a signed integer) |
| `tag_names`, `metadata_tags` | Every raw tag, when stored; view: `metadata_tags_view` |

The view `file_view` joins the files with their camera, dimensions, duration, place and quality (`sharpness`, `brightness`, `contrast`, `quality`):

```sql
SELECT country, place, substr(best_date, 1, 4) AS year, COUNT(*) AS photos
FROM file_view WHERE place IS NOT NULL GROUP BY country, place, year ORDER BY photos DESC;
```

## Building

```powershell
dotnet build ImageManager.slnx
dotnet test ImageManager.Tests
```

Every push to `main` builds a new release: `.github/workflows/release.yml` runs the tests, then `ImageManager.Wpf/BuildRelease.ps1`, which publishes the app, packs it with [Velopack](https://velopack.io) and uploads it as a GitHub release. Major.Minor is set in `Directory.Build.props` and the patch counts up from the last release; a `PreReleaseLabel` there (such as `beta`) makes the releases GitHub pre-releases. `.\ImageManager.Wpf\BuildRelease.ps1 -LocalOnly` builds an installer without uploading. The icon is drawn in code: `dotnet run tools/make-icon.cs -- ImageManager.Wpf/Assets`.

Projects: `ImageManager.Core` (scanning, database, geo index, operations; no UI), `ImageManager.Wpf` (the app), `ImageManager.Tests` (xUnit, on generated files and synthetic GeoNames data). `Scanner.RunAsync` is a plain API, so a future watcher or service can keep a database up to date by calling it.

## License & Authorship

This project is distributed under the terms of the [MIT License](LICENSE).

**AI authorship note:** Most of the source code in this repository was generated with AI coding agents (Claude Code), under my direction and review. Purely AI-generated material may not be eligible for copyright protection in some jurisdictions. To the extent any part of this project is protected by copyright, it is licensed under the MIT License, and the license's warranty and liability disclaimers apply to the project as a whole.

<!-- notices:start -->
### Independent development

Image Manager is an independent, personal project developed by Per Hejndorf. It is not affiliated with, endorsed by or sponsored by Microsoft, GeoNames or any other rights holder. Product names and logos are trademarks of their respective owners and are used only to identify the services and tools the project works with.

### Third-party notices and asset provenance

[THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md) lists every third-party library, data source and service the project uses, with version, licence, source and whether it was modified. It also records where the icon and images came from and how they are licensed. Place data © GeoNames, [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/).
<!-- notices:end -->
