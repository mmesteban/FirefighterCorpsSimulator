import { FireState, type Fuel, type Grid } from "./api";
import type { FireFrame } from "./frame";
import { asciiChar, asciiColor, asciiTileSize, IGNITION_CHAR, IGNITION_COLOR, type AsciiCellInput, type PackedRgb } from "./ascii";

/**
 * View modes: Vegetation (fuel colours + fire states, the default), Elevation (also with fire
 * states), Moisture and Heat. The console's separate Fire and Vegetation overlays are merged here.
 */
export type BaseLayer = "vegetation" | "height" | "moisture" | "heat";

/** Layers that show the fire states (burning, burned, heating, cooling) on top of their colours. */
export const FIRE_LAYERS: ReadonlySet<BaseLayer> = new Set<BaseLayer>(["vegetation", "height"]);

type Rgb = [number, number, number];

const BURNED: Rgb = [40, 36, 34];
const FLAME_LOW: Rgb = [255, 120, 0];
const FLAME_HIGH: Rgb = [255, 235, 90];
const HEATING: Rgb = [255, 170, 40];
const COOLING: Rgb = [150, 60, 40];
const IGNITION_MARK: Rgb = [255, 255, 255];
/** Heat set on ignition by FireEngine.Ignite; used to scale colours. */
const IGNITION_HEAT = 100;

function hexToRgb(hex: string): Rgb {
  const n = parseInt(hex.slice(1), 16);
  return [(n >> 16) & 255, (n >> 8) & 255, n & 255];
}

function mix(a: Rgb, b: Rgb, t: number): Rgb {
  const k = Math.min(1, Math.max(0, t));
  return [a[0] + (b[0] - a[0]) * k, a[1] + (b[1] - a[1]) * k, a[2] + (b[2] - a[2]) * k];
}

/** Elevation ramp: low green → tan → brown → light grey. */
const HEIGHT_RAMP: Rgb[] = [[60, 120, 70], [170, 175, 100], [150, 110, 70], [225, 220, 215]];

/** Fuel moisture ramp: dry tan → green-grey → wet blue, over 0 – MOISTURE_RAMP_MAX. */
const MOISTURE_RAMP: Rgb[] = [[226, 196, 128], [150, 170, 140], [70, 120, 175], [25, 60, 150]];
/** Upper end of the moisture ramp (normalised); about the highest moisture of extinction in the catalog. */
export const MOISTURE_RAMP_MAX = 0.8;
/** Moisture layer before a simulation exists (no moisture data yet). */
const NO_DATA: Rgb = [95, 98, 104];

function rampColor(ramp: Rgb[], t: number): Rgb {
  const x = Math.min(0.9999, Math.max(0, t)) * (ramp.length - 1);
  const i = Math.floor(x);
  return mix(ramp[i], ramp[i + 1], x - i);
}

/** Heat ramp for the heat layer: transparent-ish dark → red → orange → yellow. */
function heatColor(heat: number): Rgb {
  const t = Math.min(1, heat / IGNITION_HEAT);
  return t < 0.5 ? mix([60, 0, 0], [220, 30, 0], t * 2) : mix([220, 30, 0], [255, 230, 80], (t - 0.5) * 2);
}

/**
 * Paints a grid for a MapLibre canvas source (and the 3D surface texture): one canvas pixel per
 * cell normally, or, in ASCII mode, a larger canvas with the console app's character per cell.
 * Static per-grid data (fuel colours, hillshade) is precomputed once in the constructor.
 */
export class GridRenderer {
  private readonly cellCanvas: HTMLCanvasElement;
  private readonly ctx: CanvasRenderingContext2D;
  private readonly image: ImageData;
  private readonly fuelRgb: Rgb[];
  private readonly fuelSymbols: string[];
  private readonly fuelPacked: PackedRgb[];
  private readonly shade: Float32Array;
  private asciiPainter: AsciiPainter | null = null;
  private asciiOn = false;

  constructor(readonly grid: Grid, fuels: Fuel[]) {
    this.cellCanvas = document.createElement("canvas");
    this.cellCanvas.width = grid.width;
    this.cellCanvas.height = grid.height;
    this.ctx = this.cellCanvas.getContext("2d")!;
    this.image = this.ctx.createImageData(grid.width, grid.height);

    const byId = new Map(fuels.map((f) => [f.id.toLowerCase(), f]));
    const fuelOf = (id: string) => byId.get(id.toLowerCase());
    this.fuelRgb = grid.fuelLegend.map((id) => hexToRgb(fuelOf(id)?.color ?? "#ff00ff"));
    this.fuelPacked = this.fuelRgb.map(([r, g, b]) => (r << 16) | (g << 8) | b);
    this.fuelSymbols = grid.fuelLegend.map((id) => fuelOf(id)?.symbol?.charAt(0) || "?");
    this.shade = computeHillshade(grid);
  }

  /** The canvas to display: per-cell pixels, or the character canvas in ASCII mode. */
  get canvas(): HTMLCanvasElement {
    return this.asciiOn ? this.ascii().canvas : this.cellCanvas;
  }

  get asciiMode(): boolean {
    return this.asciiOn;
  }

  /** Pixels per character in ASCII mode. */
  get asciiTileSize(): number {
    return asciiTileSize(this.grid.width, this.grid.height);
  }

  /** Switches ASCII mode; the caller re-attaches `canvas` (a different element) and redraws. */
  setAscii(on: boolean): void {
    this.asciiOn = on;
  }

  draw(frame: FireFrame | null, base: BaseLayer, hillshade: boolean, ignitions: ReadonlySet<number>): void {
    if (this.asciiOn) return this.drawAscii(frame, base, ignitions);
    const { width, height, fuel, heights, minHeight, maxHeight } = this.grid;
    const range = Math.max(1e-6, maxHeight - minHeight);
    const data = this.image.data;

    for (let i = 0; i < width * height; i++) {
      const state = frame ? frame.states[i] : FireState.Unburned;
      const heat = frame ? frame.heat[i] : 0;

      let c: Rgb;
      if (base === "heat") c = heat > 0 ? heatColor(heat) : [70, 70, 70];
      else if (base === "height") c = rampColor(HEIGHT_RAMP, (heights[i] - minHeight) / range);
      // √ spreads the dry end, where real values sit (≈0.1 on a hot day), across more of the ramp.
      else if (base === "moisture") c = frame ? rampColor(MOISTURE_RAMP, Math.sqrt(frame.moisture[i] / MOISTURE_RAMP_MAX)) : NO_DATA;
      else c = this.fuelRgb[fuel[i]];

      if (hillshade && base !== "heat") {
        const s = this.shade[i];
        c = [c[0] * s, c[1] * s, c[2] * s];
      }

      if (FIRE_LAYERS.has(base)) switch (state) {
        case FireState.Burning:
          c = mix(FLAME_LOW, FLAME_HIGH, heat / (IGNITION_HEAT * 1.5));
          break;
        case FireState.Burned:
          c = mix(BURNED, c, 0.15);
          break;
        case FireState.Heating:
          c = mix(c, HEATING, 0.25 + 0.6 * Math.min(1, heat / 40));
          break;
        case FireState.Cooling:
          c = mix(c, COOLING, 0.35);
          break;
      }
      if (ignitions.has(i)) c = IGNITION_MARK;

      const p = i * 4;
      data[p] = c[0];
      data[p + 1] = c[1];
      data[p + 2] = c[2];
      data[p + 3] = 255;
    }
    this.ctx.putImageData(this.image, 0, 0);
  }

  private ascii(): AsciiPainter {
    this.asciiPainter ??= new AsciiPainter(this.grid.width, this.grid.height, this.asciiTileSize);
    return this.asciiPainter;
  }

  private drawAscii(frame: FireFrame | null, base: BaseLayer, ignitions: ReadonlySet<number>): void {
    const painter = this.ascii();
    const { width, height, fuel, heights, minHeight, maxHeight } = this.grid;
    // One reused input object: no allocation per cell.
    const c: AsciiCellInput = { state: FireState.Unburned, heat: 0, moisture: null, height: 0, minHeight, maxHeight, fuelSymbol: "?", fuelColor: 0 };
    for (let i = 0; i < width * height; i++) {
      if (ignitions.has(i)) {
        painter.paint(i, IGNITION_CHAR, IGNITION_COLOR);
        continue;
      }
      c.state = frame ? frame.states[i] : FireState.Unburned;
      c.heat = frame ? frame.heat[i] : 0;
      c.moisture = frame ? frame.moisture[i] : null;
      c.height = heights[i];
      c.fuelSymbol = this.fuelSymbols[fuel[i]];
      c.fuelColor = this.fuelPacked[fuel[i]];
      painter.paint(i, asciiChar(base, c), asciiColor(base, c));
    }
    painter.flush();
  }
}

/**
 * Character canvas for ASCII mode: each cell is a tile × tile block with a black background and
 * its glyph in colour, like the console. Only tiles whose character or colour changed are repainted.
 */
class AsciiPainter {
  readonly canvas: HTMLCanvasElement;
  private readonly ctx: CanvasRenderingContext2D;
  private readonly image: ImageData;
  private readonly glyphs = new Map<string, Uint8Array>();
  private readonly lastChar: string[];
  private readonly lastColor: Int32Array;
  private dirty = { x0: Infinity, y0: Infinity, x1: -1, y1: -1 };

  constructor(private readonly width: number, height: number, private readonly tile: number) {
    this.canvas = document.createElement("canvas");
    this.canvas.width = width * tile;
    this.canvas.height = height * tile;
    this.ctx = this.canvas.getContext("2d")!;
    this.image = this.ctx.createImageData(this.canvas.width, this.canvas.height);
    this.lastChar = new Array<string>(width * height).fill("");
    this.lastColor = new Int32Array(width * height).fill(-1); // −1: never painted
  }

  paint(i: number, ch: string, color: PackedRgb): void {
    if (this.lastColor[i] === color && this.lastChar[i] === ch) return;
    this.lastChar[i] = ch;
    this.lastColor[i] = color;

    const t = this.tile;
    const cx = i % this.width;
    const cy = (i - cx) / this.width;
    const mask = this.glyph(ch);
    const r = (color >> 16) & 255;
    const g = (color >> 8) & 255;
    const b = color & 255;
    const data = this.image.data;
    const stride = this.canvas.width * 4;
    let k = 0;
    for (let y = 0; y < t; y++) {
      let p = (cy * t + y) * stride + cx * t * 4;
      for (let x = 0; x < t; x++, k++, p += 4) {
        const a = mask[k];
        data[p] = (r * a) / 255; // on black: colour × coverage
        data[p + 1] = (g * a) / 255;
        data[p + 2] = (b * a) / 255;
        data[p + 3] = 255;
      }
    }
    const d = this.dirty;
    d.x0 = Math.min(d.x0, cx);
    d.y0 = Math.min(d.y0, cy);
    d.x1 = Math.max(d.x1, cx);
    d.y1 = Math.max(d.y1, cy);
  }

  /** Writes the changed region to the canvas. */
  flush(): void {
    const d = this.dirty;
    if (d.x1 < 0) return;
    const t = this.tile;
    this.ctx.putImageData(this.image, 0, 0, d.x0 * t, d.y0 * t, (d.x1 - d.x0 + 1) * t, (d.y1 - d.y0 + 1) * t);
    this.dirty = { x0: Infinity, y0: Infinity, x1: -1, y1: -1 };
  }

  /** Coverage mask (0–255 per pixel) of a character, rendered once per character. */
  private glyph(ch: string): Uint8Array {
    const cached = this.glyphs.get(ch);
    if (cached) return cached;
    const t = this.tile;
    const mask = new Uint8Array(t * t);
    if (ch === "█") mask.fill(255); // full block: solid, whatever the font
    else if (ch.trim() !== "") {
      const c = document.createElement("canvas");
      c.width = t;
      c.height = t;
      const ctx = c.getContext("2d")!;
      ctx.fillStyle = "#fff";
      ctx.font = `bold ${Math.max(4, Math.round(t * 0.95))}px ui-monospace, Consolas, "Courier New", monospace`;
      ctx.textAlign = "center";
      ctx.textBaseline = "middle";
      ctx.fillText(ch, t / 2, t / 2 + t * 0.05);
      const px = ctx.getImageData(0, 0, t, t).data;
      for (let k = 0; k < t * t; k++) mask[k] = px[k * 4 + 3];
    }
    this.glyphs.set(ch, mask);
    return mask;
  }
}

/** Lambertian hillshade, light from the north-west at 45°, mapped to a 0.55–1.15 brightness factor. */
function computeHillshade(grid: Grid): Float32Array {
  const { width: w, height: h, heights, cellSizeMeters: d } = grid;
  const out = new Float32Array(w * h);
  const az = (315 * Math.PI) / 180;
  const alt = (45 * Math.PI) / 180;
  const lx = Math.cos(alt) * Math.sin(az); // east component
  const ly = Math.cos(alt) * Math.cos(az); // north component
  const lz = Math.sin(alt);

  const at = (x: number, y: number) => heights[Math.min(h - 1, Math.max(0, y)) * w + Math.min(w - 1, Math.max(0, x))];
  for (let y = 0; y < h; y++) {
    for (let x = 0; x < w; x++) {
      const dzdx = (at(x + 1, y) - at(x - 1, y)) / (2 * d); // rise toward east
      const dzdy = (at(x, y - 1) - at(x, y + 1)) / (2 * d); // rise toward north (y grows south)
      const len = Math.hypot(dzdx, dzdy, 1);
      const lambert = (-dzdx * lx - dzdy * ly + lz) / len;
      out[y * w + x] = 0.55 + 0.6 * Math.max(0, lambert);
    }
  }
  return out;
}
