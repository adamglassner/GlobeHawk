# Changelog

## 0.7.0 (2026-12-16)

- **Download offline maps by name:** Offline maps › Download a city, state or country. Search any town, city, county, state, province or country (or use the quick picks), see how many images and roughly how much space, and download its NASA satellite imagery, night lights, borders and place names. Detail adapts to the size: down to neighborhood level for borders and names in a town, coarser for a whole country (up to 15,000 images per download). Satellite imagery is at most city-level detail (NASA's limit).
- **Your downloaded areas:** a list with Show on the map, Update and Remove.
- Street maps still can't be bulk-downloaded under OpenStreetMap's rules; browsing an area while online keeps its streets.

## 0.6.1 (2026-12-16)

- **Save directions as a trip:** Directions › Save as a trip keeps the stops and how you're traveling (with the time and distance as its note) in Saved; Get directions for this trip brings the same route back.
- **Print directions:** a page with the trip, leave and arrive times, a map of the route and every numbered turn.
- **Send to mobile** button in Directions (coming soon: it will send directions to the GlobeHawk mobile app).

## 0.6.0 (2026-12-16)

- **Home, Work and labeled places:** set Home and Work and label any place with your own name (Parents' house, Gym, School…). Label from a place card's Save menu, by right-clicking the map or globe (Label this spot: Home, Work or a name), or by typing an address in Saved › Labeled.
- Labels have their own icons on every map, come first in search ("hom", "par"; an empty search box lists them), are one-click stops in Directions, name nearby visits in Timeline, show as a chip on place cards, and add "Directions home" to Home.
- Manage them in Saved › Labeled: Directions, change the address, move to where you are or the middle of the map, rename, copy the address, remove. Kept on this PC with your lists; Start over clears them.

## 0.5.0 (2026-12-16)

Every "coming soon" now works (part 3).

- **Your own lists:** Saved is now yours, kept on this PC (starting from the sample lists): Save any place to one or more lists from its card, new list (Ctrl+N), rename, delete, take places out, make a list a trip or a tour, import from KML/KMZ/GPX, share as KML/KMZ/GPX or text. The sidebar and Home follow your lists.
- **Street View:** Mapillary street-level photos with a free key (forward/back along the sequence, nearby photos, a small map to move around); otherwise photos taken nearby from Wikimedia Commons. Street View buttons on Earth, Maps, place cards and Home.
- **Place photos** on place cards from Wikimedia Commons, with author and license.
- **Projects:** draw placemarks, paths and shapes; name, describe, color; lengths and areas; open and save KML, KMZ and GPX (Ctrl+O); fly a project on Earth; turn its placemarks into a list.
- **Tours & stories:** make your own tours from lists, projects or places; reorder, rename, delete, export; your tours also appear on Earth's Tours tab.
- **Timeline:** import Google Maps Timeline (new on-device Timeline.json and old Takeout files) and GPX tracks, check in with "I'm here now", browse by day on the map, export a day, delete history. Private to this PC.
- **Offline maps:** Work offline; save NASA imagery, night lights, borders and labels for the area on screen or the whole world; see and delete saved maps.
- **Sharing and printing:** links to views and places, save or copy a picture, print (Ctrl+P). **Add a missing place** opens OpenStreetMap's editor where you're looking.
- **Settings:** theme, miles or kilometers, start page, place photos, location fallback, back up, start over, About and credits.

## 0.4.0 (2026-12-16)

Directions, Explore nearby, My location and Measure & draw (part 2 of turning every "coming soon" into a working feature).

- **Directions works** (was coming soon): Drive, Walk, Bike or Fly with any number of stops; up to three routes with time, distance, main roads and arrival; every turn listed and clickable; reverse, add and remove stops; copy the directions; fly the route on Earth (the route is drawn on the globe too). Start it from the Directions button, the sidebar, a place card, right-click "Directions from/to here", or "Get directions for this trip" on a saved trip. Transit says why it isn't available and points to the Transit map.
- **Explore nearby works:** twelve categories around the middle of the map, nearest first, with pins, place cards, hours, phone and website; Search this area after moving the map. The category chips on Maps and a place card's Nearby button open it.
- **My location** on Earth and Maps: Windows location with a blue dot and accuracy circle, or a rough guess from your internet address when Windows location is off.
- **Measure & draw works:** distance and area on the map and the globe, undo, clear, copy, and elevation with climb, descent and a profile.
- New turn, swap, undo and delete icons.

## 0.3.0 (2026-12-15)

Real maps, imagery and search (part 1 of turning every "coming soon" into a working feature).

- **Real maps on Earth and Maps:** Streets (OpenStreetMap), Satellite (NASA Blue Marble; Satellite HD with a free MapTiler key), Yesterday's clouds (NASA VIIRS), Night lights (NASA Black Marble), Terrain, Transit and Biking. The globe reprojects the imagery onto the sphere; lower-detail tiles fill in while sharper ones load.
- **Overlays:** borders, roads and place names over satellite; live traffic with a free TomTom key; wildfires with a free NASA FIRMS map key.
- **Layers & imagery works** (was coming soon): pick the style for Earth and Maps, switch overlays, paste free keys with "Get a free key" links, see and clear downloaded maps.
- **Search for anything:** addresses, businesses, parks and towns from OpenStreetMap appear under the sample places as you type; Enter goes to the first result.
- **Right-click What's here?** on the globe and the map, plus copy coordinates, center here and zoom in here. Place cards link to OpenStreetMap.
- Maps you look at are cached on your PC (they reopen fast and show offline); each map shows its credit line. Without the internet, the built-in world is drawn instead.

## 0.2.0 (2026-12-06)

World holidays now works (it was "coming soon"): every 2026 public holiday, religious holiday and observance for 242 countries and territories and every faith.

- A world map with real country borders, or the globe (switch with Map / Globe or G): hover for a country's name, click it for its details; drag, scroll and double-click to zoom; Reset.
- Search by country name, filter by recognition (all places, recognized, unrecognized & territories) and continent; places that don't match fade out on the map and drop out of the list. The country list below the map has every place with its flag.
- Each place shows its flag, recognition status, continent, live local time in each of its time zones (updating every second, with your own time), capital, population, region, languages and currency, and its next official holiday.
- Holidays in three sections: public holidays, religious holidays and other observances (celebrated but not days off). Faith holidays carry their religion's symbol and color (Christian, Islam, Jewish, Hindu, Buddhist, Sikh, Jain, Shinto, Wicca & Pagan, Taoist & Chinese folk, Bahá'í, Zoroastrian, Rastafari, Indigenous, Confucian, Latter-day Saint) with a color key. Click any holiday for what it celebrates, its traditions and its history.
- France and Norway are listed correctly (recognized, in Europe, with their capital, languages, currency and Europe's observances); the source data had them as unrecognized territories with no facts.
- World holidays is now right under Saved in the sidebar (Ctrl+4), on Home's quick actions and in "In this preview".

## 0.1.0 (2026-12-05)

First preview: the GlobeHawk shell in Bytehawk's Hawkline style, Google Earth and Google Maps in one app.

- Hawkline sidebar: New, search, Home, Earth, Maps, Saved, Directions, Explore nearby, Street View, Tours & stories, Projects, Layers & imagery, Measure & draw, World holidays, Timeline, Offline maps, your saved lists, light/dark mode and Settings.
- Earth: a 3D globe with stars and an atmosphere that you can spin, zoom at the pointer and fly around, with search, three guided tours, a Places tab, place cards, map styles, grid lines, "I'm feeling lucky" and a status bar with coordinates and camera altitude.
- Maps: a wrapping Web Mercator world map with a Google Maps-style panel (search, Directions, categories, saved lists and place cards), Default, Satellite and Terrain styles, zoom and a scale bar in miles and kilometers.
- Saved: four sample lists with mini maps, Open in Maps and Fly it on Earth.
- Home: a turning globe, quick actions, tours, saved lists, what's in this preview and what's coming.
- A built-in simplified world (coastlines, 80 cities, sea and continent names) and 27 sample places. Imagery, street maps, directions, Street View and the rest are marked coming soon.
