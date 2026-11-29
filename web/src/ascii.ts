// ASCII mode: the console app's characters and colours per cell (FireSim.Console/ConsoleRenderer.cs),
// for the web views. Pure functions, unit-tested; GridRenderer turns them into pixels.

import { FireState } from "./api";
import type { BaseLayer } from "./render";

/** Packed 0xRRGGBB colour. */
export type PackedRgb = number;

const rgb = (r: number, g: number, b: number): PackedRgb => (r << 16) | (g << 8) | b;

/** ConsoleRenderer.HeatGradientStops: one stop every 20 heat units. */
export const HEAT_GRADIENT_STOPS: readonly PackedRgb[] = [
  rgb(0, 128, 0), // 0   cool (dark green)
  rgb(0, 255, 0), // 20
  rgb(128, 128, 0), // 40
  rgb(255, 255, 0), // 60
  rgb(128, 0, 0), // 80
  rgb(255, 0, 0), // 100 hot (red)
  rgb(255, 0, 255), // 120
  rgb(128, 0, 128), // 140
  rgb(0, 0, 128), // 160
  rgb(0, 0, 255), // 180
  rgb(0, 128, 128), // 200
  rgb(0, 255, 255), // 220
  rgb(192, 192, 192), // 240
  rgb(128, 128, 128), // 260
  rgb(255, 255, 255), // 280 white hot
  rgb(255, 255, 255), // 300
];
const HEAT_GRADIENT_STEP = 20;

/** Port of ConsoleRenderer.GetHeatmapColor: smooth interpolation between the stops (bytes truncated). */
export function asciiHeatColor(heat: number): PackedRgb {
  const stops = HEAT_GRADIENT_STOPS;
  const clamped = Math.min(Math.max(heat, 0), (stops.length - 1) * HEAT_GRADIENT_STEP);
  const index = Math.floor(clamped / HEAT_GRADIENT_STEP);
  if (index >= stops.length - 1) return stops[stops.length - 1];
  const t = (clamped - index * HEAT_GRADIENT_STEP) / HEAT_GRADIENT_STEP;
  const a = stops[index];
  const b = stops[index + 1];
  const ch = (shift: number) => {
    const ca = (a >> shift) & 255;
    const cb = (b >> shift) & 255;
    return Math.trunc(ca + (cb - ca) * t) & 255;
  };
  return rgb(ch(16), ch(8), ch(0));
}

/** ConsoleRenderer.GetFireStateChar (Unburned is not used: the fuel symbol shows instead). */
export function fireStateChar(state: number): string {
  switch (state) {
    case FireState.Unburned: return ".";
    case FireState.Heating: return "H";
    case FireState.Burning: return "F";
    case FireState.Burned: return "x";
    case FireState.Cooling: return "c";
    default: return "?";
  }
}

/** ConsoleRenderer.GetHeightChar: sparse → dense by tenths of the height range. */
export const HEIGHT_CHARS = [" ", ".", "·", ":", "-", "=", "+", "*", "#", "█"] as const;

export function heightChar(height: number, minHeight: number, maxHeight: number): string {
  const normalized = height - minHeight;
  const range = maxHeight - minHeight;
  for (let i = 0; i < 9; i++) if (normalized < range * (i + 1) * 0.1) return HEIGHT_CHARS[i];
  return HEIGHT_CHARS[9];
}

/** Digit 0–9 for a value split into bands of `band` (ConsoleRenderer.GetMoistureChar / GetHeatmapChar). */
export function bandDigit(value: number, band: number): string {
  return String(Math.min(9, Math.max(0, Math.floor(value / band))));
}

/** Pending ignition point. */
export const IGNITION_CHAR = "*";
export const IGNITION_COLOR: PackedRgb = 0xffffff;
/** Moisture before a simulation exists (no data yet). */
export const NO_DATA_CHAR = "·";
export const NO_DATA_COLOR: PackedRgb = 0x60646a;

export interface AsciiCellInput {
  state: number;
  heat: number;
  /** Normalised fuel moisture, or null before a simulation exists. */
  moisture: number | null;
  height: number;
  minHeight: number;
  maxHeight: number;
  fuelSymbol: string;
  fuelColor: PackedRgb;
}

/** Character for one cell on a layer. */
export function asciiChar(layer: BaseLayer, c: AsciiCellInput): string {
  switch (layer) {
    case "vegetation":
      // Console Vegetation for unburned cells, console Fire letters once the fire reaches them.
      return c.state === FireState.Unburned ? c.fuelSymbol : fireStateChar(c.state);
    case "height":
      return heightChar(c.height, c.minHeight, c.maxHeight);
    case "moisture":
      return c.moisture === null ? NO_DATA_CHAR : bandDigit(c.moisture, 0.1);
    case "heat":
      return bandDigit(c.heat, 20);
  }
}

/** Colour for one cell on a layer: fuel colour for unburned vegetation, the heat gradient otherwise. */
export function asciiColor(layer: BaseLayer, c: AsciiCellInput): PackedRgb {
  if (layer === "vegetation" && c.state === FireState.Unburned) return c.fuelColor;
  if (layer === "moisture" && c.moisture === null) return NO_DATA_COLOR;
  return asciiHeatColor(c.heat);
}

/** Largest ASCII canvas side in pixels (safe texture size for MapLibre and WebGL). */
export const ASCII_MAX_CANVAS = 4096;

/** Pixels per character tile: as big as fits in ASCII_MAX_CANVAS, between 4 and 16. */
export function asciiTileSize(width: number, height: number): number {
  return Math.min(16, Math.max(4, Math.floor(ASCII_MAX_CANVAS / Math.max(width, height, 1))));
}
