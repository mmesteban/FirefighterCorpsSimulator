import maplibregl, { type CanvasSource, type GeoJSONSource, type MapMouseEvent } from "maplibre-gl";
import "maplibre-gl/dist/maplibre-gl.css";
import "./style.css";

import { api, ApiError, FireState, type CellRef, type Fuel, type GeoPoint, type Grid, type Stats, type TerrainSource, type Weather } from "./api";
import { BASEMAP_LAYERS, basemapStyle, type Basemap } from "./basemap";
import { FireFrame } from "./frame";
import { cellAt, checkGridRequest, gridQuad, previewQuad, type Quad } from "./geo";
import { GridRenderer, type BaseLayer } from "./render";
import { AsciiOverlay, ASCII_TEXT_MIN_CELL_PX } from "./asciiOverlay";
import type { CameraPreset, Projection, TerrainView } from "./view3d/TerrainView";

// ---------- DOM helpers ----------

const $ = <T extends HTMLElement = HTMLElement>(id: string) => document.getElementById(id) as T;
const num = (id: string) => Number($<HTMLInputElement>(id).value);

const els = {
  modeHint: $("mode-hint"),
  lat: $<HTMLInputElement>("lat"),
  lon: $<HTMLInputElement>("lon"),
  areaInfo: $("area-info"),
  generate: $<HTMLButtonElement>("generate"),
  gridStatus: $("grid-status"),
  windArrow: $("wind-arrow"),
  ignitionInfo: $("ignition-info"),
  start: $<HTMLButtonElement>("start"),
  play: $<HTMLButtonElement>("play"),
  step: $<HTMLButtonElement>("step"),
  reset: $<HTMLButtonElement>("reset"),
  stats: $("stats"),
  layer: $<HTMLSelectElement>("layer"),
  basemap: $<HTMLSelectElement>("basemap"),
  hillshade: $<HTMLInputElement>("hillshade"),
  opacity: $<HTMLInputElement>("opacity"),
  legend: $("legend"),
  hoverInfo: $("hover-info"),
  attribution: $("attribution"),
  tabMap: $<HTMLButtonElement>("tab-map"),
  tab3d: $<HTMLButtonElement>("tab-3d"),
  mapContainer: $("map"),
  view3dContainer: $("view3d"),
  view3dControls: $("view3d-controls"),
  exaggeration: $<HTMLInputElement>("exaggeration"),
  exaggerationValue: $("exaggeration-value"),
  projection: $<HTMLSelectElement>("projection"),
  contours: $<HTMLInputElement>("contours"),
  contourInterval: $("contour-interval"),
  smoke: $<HTMLInputElement>("smoke"),
  ascii: $<HTMLInputElement>("ascii"),
  asciiHint: $("ascii-hint"),
  smokeRow: $("smoke-row"),
};

function setStatus(el: HTMLElement, text: string, kind: "" | "ok" | "error" = "") {
  el.textContent = text;
  el.className = el.className.replace(/\b(ok|error)\b/g, "").trim() + (kind ? ` ${kind}` : "");
}

const errorText = (e: unknown) => (e instanceof ApiError || e instanceof Error ? e.message : String(e));

function formatDuration(seconds: number): string {
  const m = Math.round(seconds / 60);
  return m < 60 ? `${m} min` : `${Math.floor(m / 60)} h ${String(m % 60).padStart(2, "0")} min`;
}

// ---------- State ----------

type ClickMode = "area" | "ignite";
type ActiveView = "map" | "3d";

const state = {
  fuels: [] as Fuel[],
  center: { latitude: 40.75, longitude: -4.03 } as GeoPoint,
  grid: null as Grid | null,
  renderer: null as GridRenderer | null,
  sim: null as { id: string; frame: FireFrame; weather: Weather } | null,
  pending: new Set<number>(),
  playing: false,
  busy: false,
  clickMode: "area" as ClickMode,
  generateAbort: null as AbortController | null,
  activeView: "map" as ActiveView,
  view: null as TerrainView | null,
};

// ---------- Map ----------

const map = new maplibregl.Map({
  container: "map",
  style: basemapStyle(),
  center: [state.center.longitude, state.center.latitude],
  zoom: 11,
  attributionControl: { compact: false },
  // Keep the 2D map strictly planar and north-up: no tilt, no rotation (the 3D tab is for that).
  // The disabled handlers block every rotate/tilt gesture (mouse, touch, keyboard); maxPitch is a backstop.
  maxPitch: 0,
  pitchWithRotate: false,
  dragRotate: false,
  touchPitch: false,
});
map.touchZoomRotate.disableRotation();
map.keyboard.disableRotation();
map.addControl(new maplibregl.NavigationControl({ showCompass: false }), "top-right");
map.addControl(new maplibregl.ScaleControl({ unit: "metric" }), "bottom-right");
map.doubleClickZoom.disable();

const centerMarker = new maplibregl.Marker({ color: "#ff7a1a" });

const emptyPolygon = (quad?: Quad): GeoJSON.Feature => ({
  type: "Feature",
  properties: {},
  geometry: { type: "Polygon", coordinates: quad ? [[...quad, quad[0]]] : [] },
});

map.on("load", () => {
  map.addSource("preview", { type: "geojson", data: emptyPolygon() });
  map.addLayer({ id: "preview-fill", type: "fill", source: "preview", paint: { "fill-color": "#ff7a1a", "fill-opacity": 0.08 } });
  map.addLayer({ id: "preview-line", type: "line", source: "preview", paint: { "line-color": "#ff7a1a", "line-width": 2, "line-dasharray": [2, 1] } });
  updatePreview();
});

// ASCII mode text on the 2D map. While it draws text it covers the grid, so the raster layer
// underneath (the zoomed-out pixel preview) is hidden; it shows again below the size threshold.
const asciiOverlay = new AsciiOverlay(map, () => updateGridLayerOpacity());

/** Raster layer opacity: the slider value, or 0 while the ASCII text overlay covers it. */
function gridLayerOpacity(): number {
  return asciiOverlay.textVisible ? 0 : Number(els.opacity.value);
}

function updateGridLayerOpacity() {
  if (map.getLayer("grid")) map.setPaintProperty("grid", "raster-opacity", gridLayerOpacity());
  asciiOverlay.setOpacity(Number(els.opacity.value));
}

function showGridOnMap(renderer: GridRenderer, quad: Quad) {
  if (map.getLayer("grid")) map.removeLayer("grid");
  if (map.getSource("grid")) map.removeSource("grid");
  map.addSource("grid", { type: "canvas", canvas: renderer.canvas, coordinates: quad, animate: false });
  map.addLayer(
    {
      id: "grid",
      type: "raster",
      source: "grid",
      paint: { "raster-opacity": gridLayerOpacity(), "raster-resampling": "nearest", "raster-fade-duration": 0 },
    },
    "preview-fill",
  );
}

function redraw() {
  if (!state.renderer || !state.grid) return;
  // The 3D view is lit, so baked-in hillshade would shade the relief twice.
  const hillshade = els.hillshade.checked && state.activeView === "map";
  state.renderer.draw(state.sim?.frame ?? null, els.layer.value as BaseLayer, hillshade, state.pending);
  const source = map.getSource("grid") as CanvasSource | undefined;
  if (source) {
    // play() + pause() re-uploads the canvas once without animating every frame.
    source.play();
    source.pause();
  }

  // ASCII mode: the same per-cell table feeds the 2D text overlay and the 3D shader.
  const cells = state.renderer.asciiCells;
  const chars = state.renderer.glyphs.chars;
  const grid = state.grid;
  asciiOverlay.setData(cells ? { quad: gridQuad(grid), width: grid.width, height: grid.height, cells, chars } : null);
  asciiOverlay.setEnabled(!!cells && state.activeView === "map");
  if (cells) state.view?.setAsciiCells(cells, chars);

  state.view?.setFire(state.sim?.frame.states ?? null);
  state.view?.textureChanged();
}

// ---------- 3D view ----------

/** Loads three.js on first use (code-split) and shows the current grid in it. */
async function ensureView(): Promise<TerrainView> {
  if (!state.view) {
    const { TerrainView } = await import("./view3d/TerrainView");
    state.view = new TerrainView(els.view3dContainer);
    state.view.setExaggeration(Number(els.exaggeration.value));
    state.view.setContoursVisible(els.contours.checked);
    state.view.setSmokeVisible(els.smoke.checked);
    state.view.setSmokeRunning(state.playing);
    wire3dPointer(state.view);
  }
  if (state.grid && state.renderer && state.view.gridId !== state.grid.id) {
    state.view.setGrid(state.grid, state.renderer.surfaceCanvas);
    updateContourLabel();
  }
  state.view.setAscii(state.renderer?.asciiMode ?? false);
  updateWindsock();
  return state.view;
}

async function switchView(view: ActiveView) {
  if (view === "3d" && !state.grid) return;
  state.activeView = view;
  els.tabMap.classList.toggle("active", view === "map");
  els.tab3d.classList.toggle("active", view === "3d");
  els.tabMap.setAttribute("aria-selected", String(view === "map"));
  els.tab3d.setAttribute("aria-selected", String(view === "3d"));
  els.mapContainer.hidden = view !== "map";
  els.view3dContainer.hidden = view !== "3d";
  els.view3dControls.hidden = view !== "3d";
  els.smokeRow.hidden = view !== "3d";

  if (view === "3d") {
    try {
      const v = await ensureView();
      v.setVisible(true);
    } catch (e) {
      setStatus(els.gridStatus, `3D view unavailable: ${errorText(e)}`, "error");
      return switchView("map");
    }
  } else {
    state.view?.setVisible(false);
    map.resize();
  }
  setClickMode(state.clickMode);
  redraw();
}

/** Clicks (not drags) on the 3D surface act like map clicks; hovering shows cell info. */
function wire3dPointer(view: TerrainView) {
  const canvas = view.canvas;
  let down: { x: number; y: number } | null = null;
  let hoverQueued = false;
  let lastMove: PointerEvent | null = null;

  canvas.addEventListener("pointerdown", (e) => {
    down = e.button === 0 ? { x: e.clientX, y: e.clientY } : null;
  });
  canvas.addEventListener("pointerup", (e) => {
    if (!down || e.button !== 0) return;
    const moved = Math.hypot(e.clientX - down.x, e.clientY - down.y);
    down = null;
    if (moved > 4) return; // that was an orbit/pan drag
    if (state.clickMode === "area") {
      els.modeHint.textContent = "In 3D, choose “Place fire” to click cells; select a new area on the Map tab.";
      return;
    }
    const cell = view.pickCell(e.clientX, e.clientY);
    if (cell) void handleCellClick(cell);
  });
  canvas.addEventListener("pointermove", (e) => {
    lastMove = e;
    if (hoverQueued || e.buttons !== 0) return; // skip picking while dragging
    hoverQueued = true;
    requestAnimationFrame(() => {
      hoverQueued = false;
      if (!lastMove) return;
      const cell = view.pickCell(lastMove.clientX, lastMove.clientY);
      els.hoverInfo.textContent = cell ? describeCell(cell) : "";
    });
  });
  canvas.addEventListener("pointerleave", () => (els.hoverInfo.textContent = ""));
}

// ---------- Area selection ----------

function readArea() {
  return {
    latitude: num("lat"),
    longitude: num("lon"),
    width: num("width"),
    height: num("height"),
    cellSizeMeters: num("cell"),
    source: $<HTMLSelectElement>("source").value as TerrainSource,
  };
}

function updatePreview() {
  const a = readArea();
  const error = checkGridRequest(a.width, a.height, a.cellSizeMeters);
  const valid = !error && Number.isFinite(a.latitude) && Number.isFinite(a.longitude) && Math.abs(a.latitude) <= 85;
  els.generate.disabled = !valid;

  if (error) {
    setStatus(els.areaInfo, error, "error");
  } else {
    const km = (n: number) => ((n * a.cellSizeMeters) / 1000).toFixed(n * a.cellSizeMeters < 10_000 ? 2 : 1);
    const notes: string[] = [];
    if (a.cellSizeMeters < 30) notes.push("finer than the 30 m elevation data (interpolated)");
    if (a.cellSizeMeters < 10) notes.push("finer than the 10 m vegetation data (blocky)");
    els.areaInfo.innerHTML =
      `${km(a.width)} × ${km(a.height)} km · ${(a.width * a.height).toLocaleString()} cells` +
      (notes.length ? `<br><span class="warn">Cells ${notes.join("; ")}.</span>` : "");
    els.areaInfo.classList.remove("error");
  }

  if (!valid || !map.isStyleLoaded()) return;
  state.center = { latitude: a.latitude, longitude: a.longitude };
  centerMarker.setLngLat([a.longitude, a.latitude]).addTo(map);
  const quad = previewQuad(state.center, a.width, a.height, a.cellSizeMeters);
  (map.getSource("preview") as GeoJSONSource | undefined)?.setData(emptyPolygon(quad));
}

function setCenter(p: GeoPoint) {
  els.lat.value = p.latitude.toFixed(5);
  els.lon.value = p.longitude.toFixed(5);
  updatePreview();
}

async function generateGrid() {
  const params = readArea();
  state.generateAbort?.abort();
  const abort = new AbortController();
  state.generateAbort = abort;

  stopPlaying();
  els.generate.disabled = true;
  setStatus(els.gridStatus, params.source === "Copernicus" ? "Downloading terrain data…" : "Generating…");
  const started = performance.now();

  try {
    if (state.fuels.length === 0) state.fuels = await api.fuels(); // API may have been down at page load
    const grid = await api.createGrid(params, abort.signal);
    await discardSimulation();
    state.grid = grid;
    state.pending.clear();
    state.renderer = new GridRenderer(grid, state.fuels);
    state.renderer.setAscii(els.ascii.checked);
    updateAsciiHint();
    showGridOnMap(state.renderer, gridQuad(grid));
    state.view?.setGrid(grid, state.renderer.surfaceCanvas);
    updateContourLabel();
    els.tab3d.disabled = false;
    els.tab3d.title = "";
    redraw();

    const secs = ((performance.now() - started) / 1000).toFixed(1);
    const heights = `${Math.round(grid.minHeight)}–${Math.round(grid.maxHeight)} m`;
    setStatus(els.gridStatus, `Grid ready in ${secs} s · ${grid.width}×${grid.height} · heights ${heights}`, "ok");
    renderLegend(grid);
    els.attribution.innerHTML = grid.attribution.map((a) => `<p>${escapeHtml(a)}</p>`).join("");
    (map.getSource("preview") as GeoJSONSource).setData(emptyPolygon());
    map.fitBounds(
      [
        [Math.min(grid.bounds.northWest.longitude, grid.bounds.southWest.longitude), grid.bounds.southWest.latitude],
        [Math.max(grid.bounds.northEast.longitude, grid.bounds.southEast.longitude), grid.bounds.northEast.latitude],
      ],
      { padding: 40, duration: 600 },
    );
    setClickMode("ignite");
    updateFireControls();
  } catch (e) {
    if (abort.signal.aborted) return;
    setStatus(els.gridStatus, errorText(e), "error");
  } finally {
    if (state.generateAbort === abort) state.generateAbort = null;
    els.generate.disabled = false;
  }
}

function renderLegend(grid: Grid) {
  const byId = new Map(state.fuels.map((f) => [f.id.toLowerCase(), f]));
  const counts = new Map<number, number>();
  for (const f of grid.fuel) counts.set(f, (counts.get(f) ?? 0) + 1);
  const total = grid.fuel.length;

  const fuelItems = grid.fuelLegend.map((id, i) => {
    const fuel = byId.get(id.toLowerCase());
    const pct = (((counts.get(i) ?? 0) / total) * 100).toFixed(0);
    return `<li><span class="swatch" style="background:${fuel?.color ?? "#f0f"}"></span>${escapeHtml(fuel?.displayName ?? id)} ${pct}%</li>`;
  });
  const fireItems = [
    ["#ff9a20", "Burning"],
    ["#ffaa28", "Heating"],
    ["#28241f", "Burned"],
    ["#ffffff", "Ignition point"],
  ].map(([c, label]) => `<li><span class="swatch" style="background:${c}"></span>${label}</li>`);
  els.legend.innerHTML = [...fuelItems, ...fireItems].join("");
}

const escapeHtml = (s: string) => s.replace(/[&<>"]/g, (c) => ({ "&": "&amp;", "<": "&lt;", ">": "&gt;", '"': "&quot;" })[c]!);

// ---------- Fire ----------

function readWeather(): Weather {
  return {
    windFromDegrees: num("wind-dir"),
    windSpeedKmh: num("wind-speed"),
    temperatureCelsius: num("temp"),
    humidityPercent: num("humidity"),
  };
}

function updateWindArrow() {
  // The glyph points east (compass 90°). It shows where the wind blows TO: from + 180.
  els.windArrow.style.transform = `rotate(${num("wind-dir") + 180 - 90}deg)`;
}

function setClickMode(mode: ClickMode) {
  state.clickMode = mode;
  document.querySelectorAll<HTMLInputElement>('input[name="click-mode"]').forEach((r) => (r.checked = r.value === mode));
  els.modeHint.textContent =
    mode === "area"
      ? "Click the map to choose the centre of the area."
      : state.sim
        ? "Click inside the grid to start new fires."
        : "Click inside the grid to add or remove ignition points.";
}

function updateFireControls() {
  const hasSim = state.sim !== null;
  state.view?.setSmokeRunning(state.playing); // smoke freezes while the simulation is paused
  els.start.disabled = !state.grid || hasSim || state.pending.size === 0 || state.busy;
  els.play.disabled = !hasSim;
  els.step.disabled = !hasSim || state.playing || state.busy;
  els.reset.disabled = !hasSim;
  els.play.textContent = state.playing ? "⏸ Pause" : "▶ Play";
  if (!hasSim)
    els.ignitionInfo.textContent = state.grid
      ? state.pending.size
        ? `${state.pending.size} ignition point${state.pending.size > 1 ? "s" : ""}. Press Start.`
        : "Switch to “Place fire” and click inside the grid."
      : "Generate a grid first.";
}

function renderStats(stats: Stats | null, tick: number, elapsedSeconds: number) {
  if (!stats) {
    els.stats.innerHTML = "";
    return;
  }
  const rows: [string, string][] = [
    ["Tick", `${tick} (${formatDuration(elapsedSeconds)})`],
    ["Burning", stats.burning.toLocaleString()],
    ["Heating", stats.heating.toLocaleString()],
    ["Burned", `${stats.burned.toLocaleString()} cells · ${stats.burnedAreaHectares.toFixed(1)} ha`],
  ];
  els.stats.innerHTML = rows.map(([k, v]) => `<dt>${k}</dt><dd>${v}</dd>`).join("");
}

async function startSimulation() {
  if (!state.grid || state.pending.size === 0) return;
  state.busy = true;
  updateFireControls();
  try {
    const w = state.grid.width;
    const ignitions: CellRef[] = [...state.pending].map((i) => ({ x: i % w, y: Math.floor(i / w) }));
    const snapshot = await api.createSimulation(state.grid.id, readWeather(), ignitions);
    state.sim = { id: snapshot.id, frame: FireFrame.fromSnapshot(snapshot.frame, snapshot.tick), weather: snapshot.weather };
    updateWindsock();
    state.pending.clear();
    renderStats(snapshot.stats, snapshot.tick, snapshot.elapsedSeconds);
    els.ignitionInfo.textContent = "Fire started. Play or Step to advance; click the grid to add fires.";
    setClickMode("ignite");
    redraw();
  } catch (e) {
    setStatus(els.ignitionInfo, errorText(e), "error");
  } finally {
    state.busy = false;
    updateFireControls();
  }
}

async function resync() {
  if (!state.sim) return;
  const snapshot = await api.getSimulation(state.sim.id);
  state.sim.frame = FireFrame.fromSnapshot(snapshot.frame, snapshot.tick);
  renderStats(snapshot.stats, snapshot.tick, snapshot.elapsedSeconds);
}

/** Advances the simulation once. Returns false when the fire has gone out. */
async function advance(): Promise<boolean> {
  if (!state.sim) return false;
  const ticks = Math.min(100, Math.max(1, Math.round(num("ticks")) || 1));
  const delta = await api.step(state.sim.id, ticks);
  if (!state.sim.frame.apply(delta)) await resync();
  else renderStats(delta.stats, delta.tick, delta.elapsedSeconds);
  redraw();
  if (!delta.fireActive && delta.stats.burning === 0) {
    els.ignitionInfo.textContent = `The fire is out after ${formatDuration(delta.elapsedSeconds)}.`;
    return false;
  }
  return true;
}

async function playLoop() {
  while (state.playing && state.sim) {
    const started = performance.now();
    try {
      if (!(await advance())) break;
    } catch (e) {
      setStatus(els.ignitionInfo, errorText(e), "error");
      if (e instanceof ApiError && e.status === 404) state.sim = null; // expired on the server
      break;
    }
    const wait = Math.max(0, num("delay") - (performance.now() - started));
    await new Promise((r) => setTimeout(r, wait));
  }
  stopPlaying();
}

function stopPlaying() {
  state.playing = false;
  updateFireControls();
}

async function stepOnce() {
  state.busy = true;
  updateFireControls();
  try {
    await advance();
  } catch (e) {
    setStatus(els.ignitionInfo, errorText(e), "error");
  } finally {
    state.busy = false;
    updateFireControls();
  }
}

async function discardSimulation() {
  stopPlaying();
  if (state.sim) {
    const id = state.sim.id;
    state.sim = null;
    api.deleteSimulation(id).catch(() => {}); // best effort: the server also expires idle sessions
  }
  updateWindsock();
  renderStats(null, 0, 0);
}

async function resetSimulation() {
  await discardSimulation();
  setClickMode("ignite");
  updateFireControls();
  redraw();
}

/** Ignition click on a cell, from the map or the 3D view. */
async function handleCellClick(cell: CellRef) {
  const grid = state.grid!;
  const index = cell.y * grid.width + cell.x;

  if (!state.sim) {
    if (state.pending.has(index)) state.pending.delete(index);
    else {
      const fuel = state.fuels.find((f) => f.id.toLowerCase() === grid.fuelLegend[grid.fuel[index]].toLowerCase());
      if (fuel && !fuel.burnable) {
        els.ignitionInfo.textContent = `${fuel.displayName} does not burn. Pick another cell.`;
        return;
      }
      state.pending.add(index);
    }
    updateFireControls();
    redraw();
    return;
  }

  try {
    const delta = await api.ignite(state.sim.id, [cell]);
    if (!state.sim.frame.apply(delta)) await resync();
    else renderStats(delta.stats, delta.tick, delta.elapsedSeconds);
    if (delta.ignored?.length) els.ignitionInfo.textContent = "That cell cannot burn (non-burnable or already burned).";
    redraw();
  } catch (e) {
    setStatus(els.ignitionInfo, errorText(e), "error");
  }
}

// ---------- Hover ----------

const STATE_NAMES = Object.fromEntries(Object.entries(FireState).map(([k, v]) => [v, k])) as Record<number, string>;

function onHover(e: MapMouseEvent) {
  const grid = state.grid;
  const cell = grid ? cellAt(grid, { latitude: e.lngLat.lat, longitude: e.lngLat.lng }) : null;
  els.hoverInfo.textContent = cell ? describeCell(cell) : "";
}

/** One-line description of a cell for the hover info (shared by the map and the 3D view). */
function describeCell(cell: CellRef): string {
  const grid = state.grid!;
  const i = cell.y * grid.width + cell.x;
  const fuelId = grid.fuelLegend[grid.fuel[i]];
  const fuelName = state.fuels.find((f) => f.id.toLowerCase() === fuelId.toLowerCase())?.displayName ?? fuelId;
  let text = `Cell ${cell.x}, ${cell.y} · ${fuelName} · ${grid.heights[i].toFixed(0)} m`;
  if (state.sim) {
    const s = state.sim.frame.states[i];
    text += ` · ${STATE_NAMES[s]}`;
    if (state.sim.frame.heat[i] > 0) text += ` (heat ${state.sim.frame.heat[i].toFixed(1)})`;
    text += ` · moisture ${(state.sim.frame.moisture[i] * 35).toFixed(1)} %`; // normalised → FMC %
  }
  return text;
}

// ---------- Wind sock, contours ----------

/** The wind sock shows the running simulation's weather, or the Weather inputs before Start. */
function updateWindsock() {
  if (!state.view) return;
  const w = state.sim?.weather ?? readWeather();
  if (Number.isFinite(w.windFromDegrees) && Number.isFinite(w.windSpeedKmh))
    state.view.setWind(w.windFromDegrees, Math.max(0, w.windSpeedKmh));
}

function updateContourLabel() {
  const interval = state.view?.contourInterval ?? 0;
  els.contourInterval.textContent = interval ? `every ${interval} m (bold: ${interval * 5} m)` : "";
}

// ---------- Keyboard shortcuts (same keys as the console app) ----------

/**
 * Cycle order: the console's ConsoleRenderer.CycleOrder with Fire and Vegetation merged into one
 * Vegetation view (F stays as an alias of V, as in the console).
 */
const LAYER_CYCLE: BaseLayer[] = ["vegetation", "height", "moisture", "heat"];
const LAYER_KEYS: Record<string, BaseLayer> = { v: "vegetation", f: "vegetation", h: "height", m: "moisture", t: "heat" };

function setLayer(layer: BaseLayer) {
  if (els.layer.value === layer) return;
  els.layer.value = layer;
  onLayerChanged();
}

/**
 * ASCII mode: the map's raster layer switches to the pixel preview canvas (shown when zoomed out),
 * the text overlay takes over when zoomed in, and the 3D surface swaps to its shader material.
 */
function onAsciiChanged() {
  updateAsciiHint();
  const renderer = state.renderer;
  if (!renderer || !state.grid) return;
  renderer.setAscii(els.ascii.checked);
  showGridOnMap(renderer, gridQuad(state.grid));
  state.view?.setAscii(renderer.asciiMode);
  redraw(); // paints the new canvas / ASCII table and hands it to both views
}

function updateAsciiHint() {
  els.asciiHint.textContent = els.ascii.checked ? `text from ${ASCII_TEXT_MIN_CELL_PX} px cells; zoomed out shows a pixel preview` : "";
}

function onLayerChanged() {
  if (els.layer.value === "moisture" && !state.sim)
    els.hoverInfo.textContent = "Moisture data appears once the simulation is started.";
  redraw();
}

function onKeyDown(e: KeyboardEvent) {
  if (e.ctrlKey || e.altKey || e.metaKey) return;
  const target = e.target as HTMLElement | null;
  if (target && ["INPUT", "SELECT", "TEXTAREA"].includes(target.tagName)) return; // typing in a field

  const key = e.key.toLowerCase();
  if (key in LAYER_KEYS) {
    setLayer(LAYER_KEYS[key]);
  } else if (key === "a") {
    els.ascii.checked = !els.ascii.checked;
    onAsciiChanged();
  } else if (key === "c") {
    const i = LAYER_CYCLE.indexOf(els.layer.value as BaseLayer);
    const step = e.shiftKey ? -1 : 1;
    setLayer(LAYER_CYCLE[(i + step + LAYER_CYCLE.length) % LAYER_CYCLE.length]);
  } else if (e.key === " ") {
    if (target?.tagName === "BUTTON") return; // the focused button already reacts to Space
    if (els.play.disabled) return;
    els.play.click();
  } else if (e.key === "ArrowRight") {
    if (!els.step.disabled) void stepOnce();
  } else {
    return;
  }
  e.preventDefault();
}

// ---------- Wiring ----------

map.on("click", (e) => {
  if (state.clickMode === "area") {
    setCenter({ latitude: e.lngLat.lat, longitude: e.lngLat.lng });
    return;
  }
  if (!state.grid) {
    els.ignitionInfo.textContent = "Generate a grid first.";
    return;
  }
  const cell = cellAt(state.grid, { latitude: e.lngLat.lat, longitude: e.lngLat.lng });
  if (cell) void handleCellClick(cell);
});
map.on("mousemove", onHover);

for (const id of ["lat", "lon", "width", "height", "cell"]) $(id).addEventListener("input", updatePreview);
$("source").addEventListener("change", updatePreview);
document.querySelectorAll<HTMLInputElement>('input[name="click-mode"]').forEach((r) =>
  r.addEventListener("change", () => setClickMode(r.value as ClickMode)),
);
$("wind-dir").addEventListener("input", () => {
  updateWindArrow();
  updateWindsock();
});
$("wind-speed").addEventListener("input", updateWindsock);

els.generate.addEventListener("click", () => void generateGrid());
els.start.addEventListener("click", () => void startSimulation());
els.step.addEventListener("click", () => void stepOnce());
els.reset.addEventListener("click", () => void resetSimulation());
els.play.addEventListener("click", () => {
  if (state.playing) return stopPlaying();
  state.playing = true;
  updateFireControls();
  void playLoop();
});

els.layer.addEventListener("change", onLayerChanged);
els.hillshade.addEventListener("change", redraw);
els.opacity.addEventListener("input", () => {
  updateGridLayerOpacity();
});
els.basemap.addEventListener("change", () => {
  for (const id of BASEMAP_LAYERS)
    map.setLayoutProperty(id, "visibility", id === (els.basemap.value as Basemap) ? "visible" : "none");
});

els.tabMap.addEventListener("click", () => void switchView("map"));
els.tab3d.addEventListener("click", () => void switchView("3d"));
els.exaggeration.addEventListener("input", () => {
  const k = Number(els.exaggeration.value);
  els.exaggerationValue.textContent = `${k}×`;
  state.view?.setExaggeration(k);
});
els.projection.addEventListener("change", () => state.view?.setProjection(els.projection.value as Projection));
els.contours.addEventListener("change", () => state.view?.setContoursVisible(els.contours.checked));
els.smoke.addEventListener("change", () => state.view?.setSmokeVisible(els.smoke.checked));
els.ascii.addEventListener("change", onAsciiChanged);
window.addEventListener("keydown", onKeyDown);
document.querySelectorAll<HTMLButtonElement>("[data-preset]").forEach((b) =>
  b.addEventListener("click", () => state.view?.setPreset(b.dataset.preset as CameraPreset)),
);

// ---------- Startup ----------

setCenter(state.center);
updateWindArrow();
setClickMode("area");
updateFireControls();

api
  .fuels()
  .then((fuels) => (state.fuels = fuels))
  .catch((e) => setStatus(els.gridStatus, `API not reachable (${errorText(e)}). Is FireSim.Api running?`, "error"));
