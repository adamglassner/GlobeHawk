/*
 * Builds GlobeHawk's World holidays data from the World Holidays Map page.
 *
 *   node tools/holidays/build_holidays.js
 *
 * Reads tools/holidays/source/World_Holidays_Map.html, runs the page's own holiday logic (explainers, faith
 * detection, public / religious / observance sorting and the extra observances per country) so the app shows
 * exactly what the page shows, and writes src/GlobeHawk.Desktop/Assets/Holidays/holidays.json.gz.
 * Flags are rendered separately by tools/holidays/make_flags.py.
 */
const fs = require("fs");
const path = require("path");
const zlib = require("zlib");
const vm = require("vm");

const root = path.resolve(__dirname, "..", "..");
const html = fs.readFileSync(path.join(__dirname, "source", "World_Holidays_Map.html"), "utf8");
const lines = html.split("\n");

// 1. The embedded data (window.WORLD_DATA), base64 in a <script src="data:..."> tag.
const dataLine = lines.find(l => l.startsWith('<script src="data:application/javascript;base64,'));
const dataJs = Buffer.from(dataLine.replace(/^<script src="data:application\/javascript;base64,/, "").replace(/"><\/script>.*$/s, ""), "base64").toString("utf8");

// 2. The script blocks.
const scripts = [];
const rx = /<script>([\s\S]*?)<\/script>/g;
let m;
while ((m = rx.exec(html))) scripts.push(m[1]);
const tzInfoScript = scripts.find(s => s.includes("window.WH_TZ={") && s.includes("window.WH_INFO=(function"));
const mainScript = scripts.find(s => s.includes("var EXTRA_INFO={"));
if (!tzInfoScript || !mainScript) throw new Error("Couldn't find the page's scripts");

// 3. The pure logic from the main script: from EXTRA_INFO up to the map code (no DOM in between).
const start = mainScript.indexOf("var EXTRA_INFO={");
const end = mainScript.indexOf("/* ---- Map ---- */");
const logic = mainScript.slice(start, end);

const sandbox = { window: {}, console };
vm.createContext(sandbox);
vm.runInContext(dataJs, sandbox);
vm.runInContext(tzInfoScript, sandbox);
vm.runInContext(`
  var normName = function(s){ return (s||"").toLowerCase().replace(/\\(.*?\\)/g,"").replace(/[’‘]/g,"'").replace(/\\s+/g," ").trim(); };
  ${logic}
  window.__api = { getInfo: getInfo, getReligion: getReligion, classify: classify, buildExtras: buildExtras, RELIGIONS: RELIGIONS };
`, sandbox);
const api = sandbox.window.__api;
const DATA = sandbox.window.WORLD_DATA;
const TZ = sandbox.window.WH_TZ;

// Corrections. The page's country facts come from Natural Earth, which gives France and Norway a placeholder country
// code, so the page lists them as "unrecognized territories" with no capital, continent, languages or currency (and
// so without Europe's observances). Fix them before running the page's logic.
const FIXES = {
  FR: { capital: "Paris", continent: "Europe", region: "Western Europe", langs: ["French"], currency: "Euro (EUR · €)", status: "UN member state", group: "recognized" },
  NO: { capital: "Oslo", continent: "Europe", region: "Northern Europe", langs: ["Norwegian Nynorsk", "Norwegian Bokmål", "Sami"], currency: "Norwegian krone (NOK · kr)", status: "UN member state", group: "recognized" },
};
for (const [key, fix] of Object.entries(FIXES)) {
  if (!DATA.info[key]) throw new Error("No " + key + " to fix");
  Object.assign(DATA.info[key], fix);
}

// 4. Faith colors from the page's CSS (light first, then dark).
const faithColors = {};
for (const [, cls, body] of html.matchAll(/\.(rel-[a-z]+)\{(--rel-solid:[^}]*)\}/g)) {
  const v = {};
  for (const [, k, c] of body.matchAll(/--rel-([a-z-]+):(#[0-9a-fA-F]{6})/g)) v[k] = c;
  (faithColors[cls] = faithColors[cls] || []).push(v);
}
const faithKeyByCls = {};
const faiths = {};
for (const [key, r] of Object.entries(api.RELIGIONS)) {
  faithKeyByCls[r.cls] = key;
  const [light, dark] = faithColors[r.cls] || [];
  if (!light || !dark) throw new Error("No colors for " + r.cls);
  faiths[key] = { label: r.label, symbol: r.symbol, light, dark };
}

// 5. Countries, holidays and explainers.
const explainers = [];
const explainerIndex = new Map();
function explainer(name, countryName) {
  const info = api.getInfo(name, countryName) || {};
  const e = { type: info.type || "Observance", about: info.about || "", traditions: info.traditions || "", history: info.history || "" };
  const k = JSON.stringify(e);
  if (!explainerIndex.has(k)) { explainerIndex.set(k, explainers.length); explainers.push(e); }
  return explainerIndex.get(k);
}
function holiday(h, inf) {
  const rel = api.getReligion(h.n, inf.name);
  const out = { d: h.d, n: h.n, x: explainer(h.n, inf.name) };
  if (h.l && h.l !== h.n) out.l = h.l;
  if (rel) out.f = faithKeyByCls[rel.cls];
  return out;
}

const shapesByKey = {};
for (const f of DATA.geo.features) {
  const g = f.geometry;
  const polys = g.type === "Polygon" ? [g.coordinates] : g.type === "MultiPolygon" ? g.coordinates : [];
  const list = (shapesByKey[f.properties.key] = shapesByKey[f.properties.key] || []);
  for (const poly of polys) for (const ring of poly) list.push(ring.flat());
}

const keys = Object.keys(DATA.info).sort((a, b) => DATA.info[a].name.localeCompare(DATA.info[b].name));
const countries = keys.map(key => {
  const inf = DATA.info[key];
  const all = (DATA.holidays[inf.code] || DATA.holidays[key] || []).slice().sort((a, b) => (a.d < b.d ? -1 : 1));
  const pub = [], rel = [];
  all.forEach(h => (api.classify(h.n) === "religious" ? rel : pub).push(h));
  const extras = api.buildExtras(key, inf, all);
  return {
    key, code: inf.code, name: inf.name, capital: inf.capital || null, pop: inf.pop == null ? null : inf.pop,
    continent: inf.continent, region: inf.region || null, langs: inf.langs || [], currency: inf.currency || null,
    status: inf.status, group: inf.group, zones: TZ[key] || TZ[inf.code] || [],
    shapes: shapesByKey[key] || [],
    public: pub.map(h => holiday(h, inf)),
    religious: rel.map(h => holiday(h, inf)),
    observances: extras.map(h => holiday(h, inf)),
  };
});

const footer = html.match(/<footer>([\s\S]*?)<br>/)[1].replace(/<[^>]+>/g, "").replace(/&amp;/g, "&").replace(/\s+/g, " ").trim();

const out = { year: DATA.year, fetched: DATA.fetched, notes: footer, faiths, explainers, countries };
const json = JSON.stringify(out);
const dest = path.join(root, "src", "GlobeHawk.Desktop", "Assets", "Holidays", "holidays.json.gz");
fs.mkdirSync(path.dirname(dest), { recursive: true });
fs.writeFileSync(dest, zlib.gzipSync(Buffer.from(json, "utf8"), { level: 9 }));
const n = countries.reduce((s, c) => s + c.public.length + c.religious.length + c.observances.length, 0);
console.log(`${countries.length} places, ${n} holidays, ${explainers.length} explainers, ${Object.keys(faiths).length} faiths`);
console.log(`${dest}: ${(json.length / 1e6).toFixed(2)} MB of JSON, ${(fs.statSync(dest).size / 1e3).toFixed(0)} KB gzipped`);
