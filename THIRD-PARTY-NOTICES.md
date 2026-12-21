# Third-party notices

**Meta File Indexer** is © 2026 Per Hejndorf and is licensed under the [MIT License](LICENSE), except where stated below. Licence texts and copyright notices are kept by the upstream projects at the *Source* links.

_Last reviewed: 2026-12-15._

| Library | Version | Licence | Source | Modified |
|---|---|---|---|---|
| MetadataExtractor | 2.10.0 | Apache-2.0 | [NuGet](https://www.nuget.org/packages/MetadataExtractor/2.10.0) · [source](https://github.com/drewnoakes/metadata-extractor-dotnet) | No |
| TagLibSharp | 2.3.0 | LGPL-2.1 | [NuGet](https://www.nuget.org/packages/TagLibSharp/2.3.0) · [source](https://github.com/mono/taglib-sharp) | No |
| Magick.NET-Q8-AnyCPU (includes ImageMagick and its delegate libraries, such as libheif and libde265) | 15.1.2 | Apache-2.0 | [NuGet](https://www.nuget.org/packages/Magick.NET-Q8-AnyCPU/15.1.2) · [source](https://github.com/dlemstra/Magick.NET) · [ImageMagick License](https://imagemagick.org/script/license.php) | No |
| PdfPig | 0.1.16 | Apache-2.0 | [NuGet](https://www.nuget.org/packages/PdfPig/0.1.16) · [source](https://github.com/UglyToad/PdfPig) | No |
| Microsoft.Data.Sqlite | 11.0.1 | MIT | [NuGet](https://www.nuget.org/packages/Microsoft.Data.Sqlite/11.0.1) | No |
| NGeoNamesCore | 1.7.1 | MIT | [NuGet](https://www.nuget.org/packages/NGeoNamesCore/1.7.1) · [source](https://github.com/Hypnotoad08/NGeoNamesCore) (fork of [NGeoNames](https://github.com/RobThree/NGeoNames)) | No |
| Microsoft.Web.WebView2 | 1.0.4370.26 | BSD-3-Clause-style (Microsoft WebView2 SDK licence) | [NuGet](https://www.nuget.org/packages/Microsoft.Web.WebView2/1.0.4370.26) · [source](https://aka.ms/webview) | No |
| Leaflet (vendored in `MetaFileIndexer.Wpf/Map`) | 1.9.4 | BSD-2-Clause (see `Map/LICENSE`) | [Leaflet/Leaflet](https://github.com/Leaflet/Leaflet) | No |
| Velopack | 1.3.39-g8d2844f | MIT | [NuGet](https://www.nuget.org/packages/Velopack/1.3.39-g8d2844f) · [source](https://github.com/velopack/velopack) | No |

TagLibSharp is used unmodified as a separate, dynamically linked assembly (`TagLibSharp.dll`), which LGPL-2.1 allows in an MIT-licensed application; it can be replaced with another build of the same version.

Transitive dependencies (SQLitePCLRaw, XmpCore, KdTree, Magick.NET.Core and others) are pulled in by the libraries above and are used unmodified. Meta File Indexer uses its own k-d tree for place lookups.

## Data

| Data | Use | Licence | Source |
|---|---|---|---|
| GeoNames data dumps | Place names, positions, regions and countries, downloaded at the user's request into `%LOCALAPPDATA%\MetaFileIndexer.Data\GeoData`, and the place names stored with each located file | [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/), © GeoNames | [www.geonames.org](https://www.geonames.org) · [download.geonames.org/export/dump](https://download.geonames.org/export/dump/) |
| OpenStreetMap tiles | Background map of the Files tab, loaded at run time | Map data © OpenStreetMap contributors, ODbL 1.0; tiles subject to the OSMF Tile Usage Policy | [www.openstreetmap.org](https://www.openstreetmap.org/copyright) |

No GeoNames data is included in this repository or the installer.

## Icons and images

| Asset(s) | Origin | Licence |
|---|---|---|
| `MetaFileIndexer.Wpf/Assets/MetaFileIndexer.ico`, `MetaFileIndexer-256.png` | Drawn in code by `tools/make-icon.cs` (WPF shapes), written for this project with an AI coding agent under the author's direction | MIT (as part of this project) |
| `MetaFileIndexer.Wpf/Map/images/marker-icon-2x.png`, `marker-icon.png`, `marker-shadow.png` | Leaflet 1.9.4 marker and control images | BSD-2-Clause (Leaflet) |
| `MetaFileIndexer.Wpf/Assets/bmc-button.png` | Buy Me a Coffee's official yellow button from their brand assets, resized by the author to 256 × 72 px; links to the author's own Buy Me a Coffee page | Buy Me a Coffee brand asset, used as they provide it for creators' links; not covered by this project's MIT License |

## Trademarks

Microsoft, Windows, .NET and other Microsoft product names are trademarks of the Microsoft group of companies. GeoNames and OpenStreetMap are trademarks of their owners. Buy Me a Coffee and its cup logo are trademarks of Buy Me a Coffee. All other product names, logos and brands mentioned in this repository are the property of their respective owners. They are used only to identify the services and tools this project works with, and their use does not imply endorsement.
