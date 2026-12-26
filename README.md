# Image Organizer

[![Release](https://img.shields.io/github/v/release/kreaton/ImageOrganizer)](https://github.com/kreaton/ImageOrganizer/releases)
[![License: MIT](https://img.shields.io/badge/license-MIT-blue)](LICENSE)
![Windows](https://img.shields.io/badge/platform-Windows-lightgrey)
![.NET 10](https://img.shields.io/badge/.NET-10-lightgrey)
![WPF](https://img.shields.io/badge/UI-WPF-lightgrey)

⭐ If Image Organizer earns a place on your machine, [star it on GitHub](https://github.com/kreaton/ImageOrganizer) — it's free, made by one developer, and stars are how other people find it. I'd also be grateful if you <a href="https://www.buymeacoffee.com/phejndorf"><img src="https://img.shields.io/badge/buy%20me%20a%20coffee-FFDD00?style=flat&logo=buymeacoffee&logoColor=black" alt="buy me a coffee ☕" align="top"></a> to show your appreciation.

⬇️ **[Download the installer](https://github.com/kreaton/ImageOrganizer/releases/latest/download/ImageOrganizer-win-Setup.exe)** · [How to install](#install)

<img src="ImageOrganizer.Wpf/Assets/ImageOrganizer-256.png" alt="Image Organizer icon" width="96" align="right" />

**Index a folder tree into a SQLite database of files, metadata and places, then find photos on a map, sort them into folders by date, camera or place, find duplicates, and fix dates and extensions.**

Image Organizer replaces File Database and ImageArchiver, which are retired, and takes the place lookup and map from GeoLookup. It scans a folder and records every file with the metadata it can read from photos, video, music, PDFs, Office documents and programs. It also records the best date for each photo or video, and where it was taken, as a GeoNames place found from its GPS position. Everything else works from that database, so it is fast even on a slow or large drive.

![Image Organizer: a list of photos beside a map of where they were taken and a preview](images/screenshot.png)

<sub>The screenshot uses made-up data.</sub>

## Install

**[Download the installer](https://github.com/kreaton/ImageOrganizer/releases/latest/download/ImageOrganizer-win-Setup.exe)** and run it. If your PC doesn't have the .NET 10 Desktop Runtime yet, the installer adds it.

The installer isn't code-signed and not many people have downloaded it yet, so expect warnings along the way.

The [illustrated install guide](https://kreaton.github.io/WindowsApps/#install) shows each step, and also covers [other blockers](https://kreaton.github.io/WindowsApps/#blocked) such as Smart App Control, antivirus and work PCs.

**You only need to install it once: the app updates itself.** It checks for a newer version each time it starts, downloads it in the background and installs it when you close the app.

To upgrade by hand, run a newer `ImageOrganizer-win-Setup.exe` and answer **Yes** when it asks to replace the existing installation (**No** just starts the version you have). Your settings, place index and databases are kept.

**Coming from Image Manager or Meta File Indexer?** Those are what Image Organizer was called in versions 2.0 and up to 1.0.1. They don't turn into Image Organizer by updating, because the installer's name changed: close the old app, install Image Organizer once, then uninstall the old one in **Settings → Apps**. The first time Image Organizer starts it takes over the old app's settings, its downloaded GeoNames files, place index and map cache. Databases by the old names, `ImageManager.db` and `MetaFileIndexer.db`, stay where they are and are opened as before. Old links to `github.com/kreaton/ImageManager` and `github.com/kreaton/MetaFileIndexer` lead here.

## Quickstart

Sort a photo library into year and month folders in five minutes:

1. Run the installer, and start **Image Organizer**. It opens on **Scan**.
2. On **Scan**, **Browse...** to your photo folder, or drop the folder on the page, and click **Scan**. The database goes in the folder as `ImageOrganizer.db`. Wait for the count at the bottom to finish.
3. On **Files**, click **Search** to list everything found. Click a dot on the map or a row to preview a photo.
4. On **Export**, **Browse...** to an empty output folder, keep the folder pattern `{yyyy}\{mm}` and **Images**, and click **Preview** to see where every photo will go.
5. Click **Export**. Your photos are copied (never moved, unless you tick **Move instead of copy**) into `2021\03`, `2021\04` and so on. Run it again later and only new photos are copied.

Optional: on **Places**, **Download from GeoNames...** and **Load index** before you scan, so photos with GPS get a place name you can filter, sort and export by.

[The panes](#the-panes) explains everything else, one pane at a time.

## The panes

The panes are the words along the coloured bar at the top. After them comes the name of the open database, which every pane works on; click it to change it on **Scan**. A new user needs three of them: **Scan** to read a folder, **Files** to look around, and **Export** to sort.

| Pane | What it is for | Changes files? |
|---|---|---|
| [Files](#files) | Find photos and other files, see them on a map, copy, move, rename or delete them | Only with the buttons below the list |
| [Duplicates](#duplicates) | Find copies and photos that look alike, and remove the extra ones | Only when you delete or move |
| [Fix](#fix) | Correct file dates and wrong extensions, find broken photos and videos | Only with the button after **Select all** |
| [Export](#export) | Copy or move a whole library into folders by date, camera or place | Writes to the output folder; the originals stay, unless you choose to move them |
| [Statistics](#statistics) | See what is on a drive | No |
| [SQL](#sql) | Ask your own questions | No |
| [Log](#log) | See what was changed in this session | No |
| [Places](#places) | Get the place names for GPS positions | No |
| [Scan](#scan) | Read folders into a database | No; it writes only the database |

Everything but a scan works from the database, not the disk, so it is quick even on a slow or very large drive. Deleting always goes to the Recycle Bin and asks first. The line at the bottom of the window shows the progress of whatever is running, with **Cancel**.

### Files

![The Files pane](images/screenshot.png)

Fill in any of the boxes at the top and choose **Search**, or press Enter in a box. Empty boxes don't count, so **Search** on its own lists everything (at most 100,000 files). **Clear** empties the boxes.

| Box | Finds |
|---|---|
| Name | Part of the name, or a pattern such as `IMG_*.jpg` |
| Folder, Folder in | Part of the folder's path; one of the scanned folders |
| Extensions, Kinds | Files with any of the values: tick them in the list, or type them, such as `jpg jpeg heic`. **All except those ticked**, or `not jpg jpeg heic`, finds everything else |
| Date | The [best date](#dates): when a photo or video was taken. Click a year, then a month or day to narrow it, or type a period: `2001`, `2001-03`, `2001-2005`, or `2001-` for that year and later |
| Camera | One of the cameras in the database, **Any**, or *(none)* for files without a camera |
| Size, Country, Region, Place, GPS | What they say |
| Quality | Photos by their [quality check](#scan). Pick a preset such as **Good**, **Very blurry** or **Damaged**, tick the problems to find (any of them fits), and set limits for sharpness, brightness and contrast with the sliders or by typing. It counts the files that fit as you go |
| SQL | Anything else, as the part after WHERE in `SELECT … FROM file_view WHERE …`. **Build...** makes it for you from ticked columns, and counts the matches |

These criteria can also limit what **Duplicates**, **Fix** and **Export** work on.

**The list.** **Select all**, next to **Search**, selects every file listed, so you can Ctrl-click the few to leave out. Double-click or Enter opens a file, Del deletes, Ctrl+C copies the paths, and you can drag files out to another program. **File date** says *differs* when the best date isn't the file's own modified date, so dates found in the metadata stand out.

**The buttons below** work on the selected files, or on every file listed when none is selected. **Copy to...**, **Move to...** and **Rename...** open a window where you can sort the files into folders and give them new names with [patterns](#patterns), such as `{date:yyyy-MM-dd HH.mm.ss} {place}`. It shows what happens to each file before anything is done. **Export CSV...** saves the list for Excel.

**The preview and map** beside the list show the selected photo, with its quality check, and where the listed files were taken. Click a dot to select its file.

- **Map**, below the photo, folds the map away so the preview gets all the room.
- The buttons under the photo rotate it (also R and L; the file isn't changed), move the preview and map to a window of their own, on your second screen when you have one, and show the photo full screen.
- Full screen (also F11, or click the photo) browses the listed photos, or only the selected ones when there are several. ←/→ step, R/L rotate, Esc closes.
- **Preview and map**, below the list, hides or shows it all.

The map uses OpenStreetMap tiles, so it needs an internet connection and the Microsoft Edge WebView2 Runtime that comes with Windows 11.

### Duplicates

![The Duplicates pane, with groups of photos that look alike](images/duplicates.png)

Choose one of two ways to look, and **Find**.

**Copies with the same** name, name without extension, size, date taken, camera or contents: tick what they must have in common. All but the last are found at once, but are only probable copies. To be certain, choose **Hash probable matches**, which reads the files in the groups found, stores a SHA-256 of each and then shows only those with the same **contents**.

**Photos that look alike** finds resized, re-saved, lightly edited and burst copies, which no hash would match. The slider sets how different they may be, from the same fingerprint to 12 of its 64 bits. The fingerprint (*dHash*) records whether each cell of a tiny gray version of the photo is brighter than its neighbour. It compares light and dark areas, not what is in the photo, so at a loose setting unrelated photos can land in a group: look before deleting. It is made by a scan with **Image quality** on.

**Only files matching the Files filters** is ticked at first: only files that fit the criteria on **Files** are compared with each other, and the groups follow when you change them.

The photo marked **keep** in each group is the one suggested to stay. Among copies that is one without a problem, then the one with the earliest date, then the one with the shortest path; among look-alikes it is the largest. **Select extra copies** selects all the others, ready for **Delete** or **Move to...**. You are warned if no copy of a file would be left.

Show the groups as **Thumbnails** or as a **List**. In thumbnails, Ctrl- or Shift-click selects several, Del deletes, and the arrow keys go from photo to photo in a group.

**The preview and map** beside the groups work as they do on [Files](#files), and show the photo selected. Full screen (F11, or click the photo; in thumbnails also double-click or Enter) goes through the photos of its group with ←/→, or through the selected ones when there are several. The photo you stop at is then the one selected.

### Fix

![The Fix pane, listing files whose dates differ from when they were taken](images/fix.png)

Choose what to fix and **Preview**, which lists the files and what would change. **Select all** selects the whole list, so you can Ctrl-click the few to leave out. The button after it then does it, to the selected files or to all of them when none is selected.

| Choice | What it does |
|---|---|
| Dates | Sets a file's created and modified dates to its [best date](#dates), for instance after a copy or download reset them. Tick **also files dated only by the file system** to include files without a date in their metadata: both dates are then set to the earlier of the two |
| Extensions | Renames files whose contents don't fit their extension, such as a PNG or HEIC named .jpg, together with an XMP sidecar |
| Invalid files | Finds photos and videos that are empty, unreadable or cut off, and deletes them. **Check JPEGs now** reads the JPEGs to the end to find the cut-off ones, unless the scan did |

The contents of a file are never changed. The earlier dates and names are kept only in the **Log**, so save it if you may want them back. **Only files matching the Files filters** is ticked at first, as on **Duplicates**: the list has only files that fit the criteria on **Files**, and follows when you change them.

### Export

![The Export pane, showing where every photo will go](images/export.png)

Copies (or moves) a whole library into an **Output folder**, in **Folders** made from a [pattern](#patterns):

| Folders | Gives |
|---|---|
| `{yyyy}\{mm}` | `2021\03` |
| `{yyyy}\{mm}\{dd}` | `2021\03\14` |
| `{yyyy}\{yyyymmdd}` | `2021\20210314` |
| `{kind}\{yyyy}\{mm}\{location}` | `image\2021\03\Aarhus, Midtjylland, Denmark` |
| `{camera}\{contents}\{yyyy}\{mm}` | `Apple iPhone 12\heif\2021\03` |
| `{country}\{region}\{place}\{yyyy}` | `Denmark\Midtjylland\Aarhus\2021` |

**File names** gives the files new names in the same way. The extension is kept, and `{name}` alone keeps the names as they are:

| File names | Gives |
|---|---|
| `{date:yyyy-MM-dd HH.mm.ss}` | `2021-03-14 15.09.26.jpg` |
| `[{location} - ]{name}` | `Aarhus, Midtjylland, Denmark - IMG_0412.jpg`, or `IMG_0412.jpg` for a photo without a location |
| `{folder} - {name}` | `Summer holiday - IMG_0412.jpg` |

| Option | What it does |
|---|---|
| Dates from | The dates in the patterns: **the file date** (Explorer's Date modified) or **the best date** (when the photo was taken) |
| Files | **Images**, **Videos**, **Images and videos**, **Files matching the Files filters** or **All files** |
| Leave out online-only cloud files | On at first, since copying iCloud and OneDrive placeholders downloads them |
| Move instead of copy | The files leave their folders. Those moved out of every scanned folder leave the database too |
| Skip files exported before | Leaves out files that the output folder already has, with the same new name and size, so you can repeat an export and copy only what is new |
| Skip duplicates among the files | Of files with identical contents, exports only the first, whatever their names. It has to read files of the same size, so **Preview** can take a while |
| Give copies their best date | Sets the created and modified dates of the copies to when the photo was taken |

**Preview** lists where every file would go, without writing anything. **Export** then does it, after asking. If you changed something since the preview, the criteria on **Files** included, it plans again first and asks with the new number of files. Files already in the output folder are left alone.

### Statistics

![The Statistics pane](images/statistics.png)

An overview, and files by extension, contents, year, month, date source, place and camera, the largest files and folders, and problems. Choose one scanned folder at the top, or all of them. Double-click a place to list its files on **Files**, or a file or folder to show it in Explorer.

### SQL

![The SQL pane](images/sql.png)

Your own queries on the database, run with Ctrl+Enter. The drop-down has examples to start from, and [The database](#the-database) lists the tables. Queries are read-only, so they can't damage anything.

### Log

![The Log pane](images/log.png)

Every scan, and every file changed, moved, renamed or deleted in this session, with the old and new values. It is gone when you close the app: **Save...** keeps it as a text file.

### Places

![The Places pane](images/places.png)

Turns GPS positions into names, such as *Aarhus, Midtjylland, Denmark*, from [GeoNames](https://www.geonames.org) files. The lookup happens on your own PC. You need to do this only once:

1. **Download from GeoNames...** gets the files: about 12 MB for every town of 1,000+ inhabitants worldwide. You can add whole countries, for every village and hill there.
2. **Load index**. The first time it is built, in about 2 seconds; later the saved one is read. With **Load at start** the app does it for you.
3. Scan with **Add places** on, or choose **Add missing places** for files that are already in the database.

| Button or option | What it does |
|---|---|
| Add files..., Add folder..., Remove | Use GeoNames files you already have; the list shows the sources in priority order |
| Rebuild index | Builds the index again from the files |
| Nearest populated place | Uses towns and villages. Without it, the nearest of anything: a hill, a lake, a church |
| Redo all places | Looks up every position again, for instance after adding a country |

### Scan

![The Scan pane](images/scan.png)

Choose a **Folder** (**Browse...**, type it, or drop it anywhere on the page) and **Scan**. The app opens here the first time. Scanning again reads only the files whose size or modified date changed, and drops those that are gone. If a folder can't be read this time, what the database has of it is kept.

**Database** is where the result goes: `ImageOrganizer.db` in the folder itself. Choosing the folder again opens it, and moving, renaming or copying the folder takes the database along: the paths in it are updated when you open it at the new place. For a folder that can't be written to, or to keep several folders in one database, type or **Choose...** another place; it is remembered for the folder. **In the folder** goes back to the default. A new database is made only when you click **Scan**.

| Option | What it does |
|---|---|
| Parallel reads | How many files are read at once. **Auto** asks Windows about the drive: 8 for SSDs and USB disks, 4 for spinning disks |
| Add places | Looks up the place of every GPS position (needs the index from **Places**). Without it positions are still stored, and **Places** can add the names later |
| Hidden and system files | On at first. Includes files and folders marked hidden or system |
| Image quality | On at first. Decodes every photo (JPEG, HEIC, WebP, TIFF) to measure its sharpness, brightness and contrast, and flags blurry, soft, dark, bright, low-contrast, blank and damaged ones. Also makes the fingerprint for **Photos that look alike**. It reads the whole photo, so a scan takes longer; a rescan also reads unchanged photos that have no quality yet. The limits are strict on purpose: fog, night shots and soft backgrounds can be flagged without being faulty |
| Check JPEGs are complete | Reads JPEGs to the end to find cut-off ones. Slower; **Fix** can also do it later |
| Store all tags | Also keeps every raw tag found, as name/value rows. Makes the database much larger |
| Read cloud files | Also opens OneDrive, iCloud and Dropbox placeholders. **This makes the provider download them.** Off at first: placeholders still get their name, size and dates, but aren't previewed |
| Full rescan | Reads every file again, not only the changed ones |

**Folders in the database** lists what has been scanned. **Rescan** brings the selected folder up to date. **Folder moved...** is for a folder you moved or renamed while its database is somewhere else: choose where it is now, and the paths in the database are updated without a scan (seconds, even for 200,000 files). Other scanned folders that went along are updated too, and nothing changes if the files aren't there. **Remove from database** forgets it; its files stay where they are.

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

## Where things are kept

| What | Where |
|---|---|
| Your databases | `ImageOrganizer.db` in the scanned folder, or wherever you choose; one database can hold several folders |
| Settings | `%APPDATA%\ImageOrganizer\settings.json`. Windows open at the same time share it and the last one closed wins, so the app warns when another is open |
| GeoNames downloads, the place index, the map's browser cache | `%LOCALAPPDATA%\ImageOrganizer.Data` |
| The app itself | `%LOCALAPPDATA%\ImageOrganizer` (the installer's default) |

Uninstalling removes only the app, so the downloads and the index are still there if you install it again. Under its earlier names the app kept the data in `%LOCALAPPDATA%\ImageManager.Data` (2.0) and `%LOCALAPPDATA%\MetaFileIndexer.Data` (before 0.1.6 in its app folder), and its settings in `%APPDATA%\ImageManager` and `%APPDATA%\MetaFileIndexer`; the first start of Image Organizer moves the data over and reads the newest of those settings.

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

The date picker comes from [Kreaton.DatePickers](https://github.com/kreaton/DatePickers) on GitHub Packages, which wants a GitHub sign-in also for public packages. Do this once per PC, in PowerShell and with your own user name:

```powershell
gh auth refresh -h github.com -s read:packages
dotnet nuget add source https://nuget.pkg.github.com/kreaton/index.json --name kreaton --username USER --password (gh auth token)
```

Then:

```powershell
dotnet build ImageOrganizer.slnx
dotnet test ImageOrganizer.Tests
```

Pull requests are built and tested by `.github/workflows/pull-request.yml`. Every push to `main` builds a new release: `.github/workflows/release.yml` runs the tests, then `ImageOrganizer.Wpf/BuildRelease.ps1`, which publishes the app, packs it with [Velopack](https://velopack.io) and uploads it as a GitHub release. Major.Minor is set in `Directory.Build.props` and the patch counts up from the last release; a `PreReleaseLabel` there (such as `beta`) makes the releases GitHub pre-releases. `.\ImageOrganizer.Wpf\BuildRelease.ps1 -LocalOnly` builds an installer without uploading. The icon is drawn in code: `dotnet run tools/make-icon.cs -- ImageOrganizer.Wpf/Assets`.

Projects: `ImageOrganizer.Core` (scanning, database, geo index, operations; no UI), `ImageOrganizer.Wpf` (the app; panes are being moved out of the main window into `Panes`), `ImageOrganizer.Tests` (xUnit, on generated files and synthetic GeoNames data). `Scanner.RunAsync` is a plain API, so a future watcher or service can keep a database up to date by calling it.

## License & Authorship

This project is distributed under the terms of the [MIT License](LICENSE).

**AI authorship note:** Most of the source code in this repository was generated with AI coding agents (Claude Code), under my direction and review. Purely AI-generated material may not be eligible for copyright protection in some jurisdictions. To the extent any part of this project is protected by copyright, it is licensed under the MIT License, and the license's warranty and liability disclaimers apply to the project as a whole.

<!-- notices:start -->
### Independent development

Image Organizer is an independent, personal project developed by Per Hejndorf. It is not affiliated with, endorsed by or sponsored by Microsoft, GeoNames or any other rights holder. Product names and logos are trademarks of their respective owners and are used only to identify the services and tools the project works with.

### Third-party notices and asset provenance

[THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md) lists every third-party library, data source and service the project uses, with version, licence, source and whether it was modified. It also records where the icon and images came from and how they are licensed. Place data © GeoNames, [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/).
<!-- notices:end -->
