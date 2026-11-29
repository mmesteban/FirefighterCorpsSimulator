// The per-cell ASCII table shared by every ASCII-mode view: the 2D text overlay, the 2D zoomed-out
// pixel preview and the 3D shader all read the same bytes, so they can never disagree.
// Pure, unit-tested.

import type { Grid } from "./api";
import { FireState } from "./api";
import { asciiChar, asciiColor, HEIGHT_CHARS, IGNITION_CHAR, IGNITION_COLOR, NO_DATA_CHAR, type AsciiCellInput, type PackedRgb } from "./ascii";
import type { BaseLayer } from "./render";

/** Every character ascii.ts can produce, besides the fuel symbols. */
const BASE_CHARS = ["?", ".", "H", "F", "x", "c", IGNITION_CHAR, NO_DATA_CHAR, ...HEIGHT_CHARS, ..."0123456789"];

export interface GlyphTable {
  /** Characters in index order (index = position). */
  chars: string[];
  /** Index of a character; unknown characters give the index of "?". */
  indexOf(ch: string): number;
}

/** Stable character indices: the base set first, then any new fuel symbols. At most 256 entries. */
export function buildGlyphTable(fuelSymbols: readonly string[]): GlyphTable {
  const chars: string[] = [];
  const index = new Map<string, number>();
  for (const ch of [...BASE_CHARS, ...fuelSymbols]) {
    if (!ch || index.has(ch) || chars.length >= 256) continue;
    index.set(ch, chars.length);
    chars.push(ch);
  }
  const unknown = index.get("?")!;
  return { chars, indexOf: (ch) => index.get(ch) ?? unknown };
}

/** Bytes per cell: R, G, B of the colour, then the glyph index. */
export const ASCII_CELL_BYTES = 4;

export interface AsciiFrameInput {
  states?: ArrayLike<number>;
  heat?: ArrayLike<number>;
  moisture?: ArrayLike<number>;
}

export interface AsciiEncodeInput {
  grid: Pick<Grid, "width" | "height" | "fuel" | "heights" | "minHeight" | "maxHeight">;
  /** Current simulation frame, or null before Start. */
  frame: AsciiFrameInput | null;
  layer: BaseLayer;
  ignitions: ReadonlySet<number>;
  /** Per fuel-legend index: console character and colour. */
  fuelSymbols: readonly string[];
  fuelColors: readonly PackedRgb[];
  glyphs: GlyphTable;
}

/** Fills `out` (W × H × 4 bytes, row-major from the north-west cell) and returns it. */
export function encodeAsciiCells(input: AsciiEncodeInput, out?: Uint8Array): Uint8Array {
  const { grid, frame, layer, ignitions, fuelSymbols, fuelColors, glyphs } = input;
  const n = grid.width * grid.height;
  const bytes = out && out.length === n * ASCII_CELL_BYTES ? out : new Uint8Array(n * ASCII_CELL_BYTES);
  const ignitionGlyph = glyphs.indexOf(IGNITION_CHAR);
  // One reused input object: no allocation per cell.
  const c: AsciiCellInput = {
    state: FireState.Unburned, heat: 0, moisture: null, height: 0,
    minHeight: grid.minHeight, maxHeight: grid.maxHeight, fuelSymbol: "?", fuelColor: 0,
  };
  const states = frame?.states;
  const heat = frame?.heat;
  const moisture = frame?.moisture;

  for (let i = 0; i < n; i++) {
    let color: PackedRgb;
    let glyph: number;
    if (ignitions.has(i)) {
      color = IGNITION_COLOR;
      glyph = ignitionGlyph;
    } else {
      c.state = states ? states[i] : FireState.Unburned;
      c.heat = heat ? heat[i] : 0;
      c.moisture = moisture ? moisture[i] : null;
      c.height = grid.heights[i];
      c.fuelSymbol = fuelSymbols[grid.fuel[i]] ?? "?";
      c.fuelColor = fuelColors[grid.fuel[i]] ?? 0xff00ff;
      color = asciiColor(layer, c);
      glyph = glyphs.indexOf(asciiChar(layer, c));
    }
    const p = i * ASCII_CELL_BYTES;
    bytes[p] = (color >> 16) & 255;
    bytes[p + 1] = (color >> 8) & 255;
    bytes[p + 2] = color & 255;
    bytes[p + 3] = glyph;
  }
  return bytes;
}

/** Colour of cell i in an encoded table. */
export const cellColor = (cells: Uint8Array, i: number): PackedRgb =>
  (cells[i * 4] << 16) | (cells[i * 4 + 1] << 8) | cells[i * 4 + 2];

/** Glyph index of cell i in an encoded table. */
export const cellGlyph = (cells: Uint8Array, i: number): number => cells[i * 4 + 3];
