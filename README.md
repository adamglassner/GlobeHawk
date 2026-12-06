<p align="center"><img src="assets/globehawk-256.png" width="128" alt="GlobeHawk icon"></p>

# GlobeHawk

A free Earth and maps app for Windows from **Bytehawk Studio**, part of the Hawk suite. It's meant to do the job of Google Earth and Google Maps in one app: a 3D globe you can fly around with tours and projects, and a flat map with search, directions, places nearby, Street View, layers and offline maps. It uses Bytehawk's Hawkline look (the same left sidebar as GuardHawk, LedgerHawk, NoteHawk and the other Hawk apps).

> **Preview (0.2.0).** Earth and Maps work on a simplified, built-in world (hand-drawn coastlines, 80 cities and 27 sample places), so you can spin the globe, pan and zoom the map, search, fly to places and play tours. **World holidays** is fully working, with real country borders and every 2026 holiday. Real imagery, street maps, directions, Street View and the rest are marked **coming soon**.

## What's in the shell

- **Hawkline sidebar:** New (lists, projects, tours, KML), search, Home, Earth, Maps, Saved, World holidays, Directions, Explore nearby, Street View, Tours & stories, Projects, Layers & imagery, Measure & draw, Timeline, Offline maps, your saved lists, light/dark mode and Settings.
- **Earth:** a 3D globe in space with stars and a glowing atmosphere. Drag to spin it (the spot you grab stays under the mouse), scroll to zoom at the pointer, double-click to fly in, arrow keys and +/− too. Smooth fly-to flights that pull back for long trips. Search, a **Tours** tab with three guided tours (play, pause, next, previous) and a **Places** tab; a place card for the selected pin; map styles (satellite look, clean, terrain), grid lines (G), "I'm feeling lucky", reset view (R), and a status bar with the point under the mouse and the camera altitude.
- **Maps:** a Web Mercator world map that wraps around the date line, like Google Maps: a left panel with search, Directions and category chips, your saved lists (with straight-line distances between trip stops) and the place card; Default, Satellite and Terrain styles from the Layers button (L), zoom, a scale bar in miles and kilometers and the point under the mouse.
- **Saved:** sample lists (Favorites, Want to go, a road trip through the American West and Wonders of the world), each with a mini map, its places, **Open in Maps** and **Fly it on Earth**.
- **World holidays:** every 2026 public holiday, religious holiday and observance for 242 countries and territories. A world map (or the globe) with real borders: hover for names, click for details. Search, filter by recognition and continent, and browse the country list with flags. Each place shows its flag, status, live local time in every time zone, capital, population, region, languages, currency and next official holiday, then its holidays in three sections (public, religious, other observances), color-coded by faith with a color key; click any holiday for what it celebrates, its traditions and its history.
- **Home:** a slowly turning globe, quick actions, the tours, saved lists, what's in this preview and what's coming.
- **Earth and Maps share one camera,** so switching between them keeps your place, and GlobeHawk reopens where you left off.
- A "coming soon" page for every planned section, listing what it will do.
- Light and dark mode.

### Shortcuts

| Key | Does |
|---|---|
| Ctrl+F | Search places |
| Ctrl+1 / Ctrl+2 / Ctrl+3 / Ctrl+4 | Earth / Maps / Saved / World holidays |
| G | Grid lines (Earth), or switch Map / Globe (World holidays) |
| Drag, mouse wheel, double-click | Spin or pan, zoom at the pointer, fly in |
| Arrow keys, + / − | Pan, zoom |
| R | Reset the globe (Earth) |
| L | Switch between Default and Satellite (Maps) |
| Esc | Close the place card or stop a tour |
| Ctrl+, | Settings |

## Planned

- Real satellite and aerial imagery, 3D terrain and 3D buildings, historical imagery
- Street maps with roads, buildings and labels at every zoom level, and search for any address or business
- Directions by car, transit, walking, biking and plane, with live traffic and turn-by-turn navigation
- Explore nearby: restaurants, coffee, hotels, gas, EV charging and things to do
- Street View, Voyager-style tours and your own tours, Projects with placemarks, paths and shapes (KML/KMZ)
- Measure distance, area and elevation; layers for borders, traffic, transit, biking, weather and air quality
- A private Timeline of places you've been, kept only on your own devices, and offline maps

## Run it

- **Installer:** `GlobeHawk-<version>-Setup.exe` from Releases (or through the Bytehawk Studio Launcher).
- **From source:** install the [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0), then double-click `run.bat`.
- **Build the exe, zip and installer:** `.\build.ps1` (needs Inno Setup 6: `winget install JRSoftware.InnoSetup`).

## Project layout

| Path | What |
|---|---|
| `src/GlobeHawk.Desktop` | WPF (.NET 8) app |
| `src/GlobeHawk.Desktop/Models` | Geography math (`Geo`, `Camera`), the built-in world (`WorldData`), holiday data (`HolidayData`), sample places, lists and tours, sidebar sections, icon names |
| `src/GlobeHawk.Desktop/Views` | `GlobeCanvas` (the 3D globe) and `MapCanvas` (the flat map) on a shared `GeoCanvas`; `CountryLayer` (country borders); the Home, Earth, Maps, Saved, World holidays and "coming soon" pages |
| `src/GlobeHawk.Desktop/Services` | Settings, theme, self-test and screenshots (used by CI) |
| `installer/GlobeHawk.iss` | Inno Setup installer |
| `tools/` | Icon, icon-font, world-outline and installer-image generators |
| `tools/holidays/` | World holidays: the source page, `build_holidays.js` (makes `Assets/Holidays/holidays.json.gz` with Node by running the page's own holiday logic) and `make_flags.py` (flag images) |

## Releasing

Change `<Version>` in `src/GlobeHawk.Desktop/GlobeHawk.Desktop.csproj` and push to `main`. GitHub Actions builds the app, runs the self-test and the installer test, takes screenshots, and publishes GitHub Release `v<version>` with the Setup .exe and a portable zip. The Bytehawk Studio Launcher installs and updates GlobeHawk from that release.

## Data

World holidays: 2026 public holidays from [Nager.Date](https://date.nager.at), with gaps filled from the open-source *holidays* library and curated lists for Somaliland and Northern Cyprus; country facts from the mledoze/countries dataset and Natural Earth; time zones from the IANA database; map data © [OpenStreetMap contributors](https://www.openstreetmap.org/copyright). Flags from [flag-icons](https://github.com/lipis/flag-icons) (MIT, license in `Assets/Holidays/Flags`).

© 2026 Bytehawk Studio
