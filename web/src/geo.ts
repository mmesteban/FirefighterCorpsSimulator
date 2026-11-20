import type { CellRef, GeoPoint, Grid } from "./api";

// Port of FireSim.Terrain.Geo.GridGeometry, used to preview the area before it is generated.
const A = 6_378_137.0; // WGS84 semi-major axis
const E2 = 6.69437999014e-3; // WGS84 first eccentricity squared
const RAD = Math.PI / 180;

export const MAX_CELLS_PER_SIDE = 1000;
export const MAX_EXTENT_METERS = 50_000;

function metersPerDegreeLat(latDeg: number): number {
  const s = 1 - E2 * Math.sin(latDeg * RAD) ** 2;
  return ((A * (1 - E2)) / Math.pow(s, 1.5)) * RAD;
}

function metersPerDegreeLon(latDeg: number): number {
  const s = 1 - E2 * Math.sin(latDeg * RAD) ** 2;
  return (A / Math.sqrt(s)) * Math.cos(latDeg * RAD) * RAD;
}

/** Point at fractional grid coordinates (0,0 = NW corner of the grid), like GridGeometry.GetPoint. */
export function gridPoint(center: GeoPoint, width: number, height: number, cellSize: number, gx: number, gy: number): GeoPoint {
  const east = (gx - width / 2) * cellSize;
  const north = (height / 2 - gy) * cellSize;
  const latitude = center.latitude + north / metersPerDegreeLat(center.latitude);
  const longitude = center.longitude + east / metersPerDegreeLon(latitude);
  return { latitude, longitude };
}

/** Corners as [lon, lat] in the order MapLibre image/canvas sources expect: NW, NE, SE, SW. */
export type Quad = [[number, number], [number, number], [number, number], [number, number]];

export function previewQuad(center: GeoPoint, width: number, height: number, cellSize: number): Quad {
  const p = (gx: number, gy: number): [number, number] => {
    const g = gridPoint(center, width, height, cellSize, gx, gy);
    return [g.longitude, g.latitude];
  };
  return [p(0, 0), p(width, 0), p(width, height), p(0, height)];
}

export function gridQuad(grid: Grid): Quad {
  const b = grid.bounds;
  const c = (p: GeoPoint): [number, number] => [p.longitude, p.latitude];
  return [c(b.northWest), c(b.northEast), c(b.southEast), c(b.southWest)];
}

/**
 * Cell under a map position, or null outside the grid. Rows are exact (north offsets are linear in
 * latitude); each row's west/east edge is interpolated between the corners, which is accurate to a
 * small fraction of a cell for the grid sizes the API allows.
 */
export function cellAt(grid: Grid, point: GeoPoint): CellRef | null {
  const { northWest: nw, northEast: ne, southEast: se, southWest: sw } = grid.bounds;
  const fy = (nw.latitude - point.latitude) / (nw.latitude - sw.latitude);
  if (!(fy >= 0 && fy < 1)) return null;

  const west = nw.longitude + (sw.longitude - nw.longitude) * fy;
  const east = ne.longitude + (se.longitude - ne.longitude) * fy;
  const fx = (point.longitude - west) / (east - west);
  if (!(fx >= 0 && fx < 1)) return null;

  return { x: Math.floor(fx * grid.width), y: Math.floor(fy * grid.height) };
}

/** Validation matching FireSim.Terrain.Geo.GridRequest; returns an error message or null. */
export function checkGridRequest(width: number, height: number, cellSize: number): string | null {
  if (!Number.isInteger(width) || width < 1 || width > MAX_CELLS_PER_SIDE) return `Width must be 1–${MAX_CELLS_PER_SIDE} cells.`;
  if (!Number.isInteger(height) || height < 1 || height > MAX_CELLS_PER_SIDE) return `Height must be 1–${MAX_CELLS_PER_SIDE} cells.`;
  if (!(cellSize > 0)) return "Cell size must be a positive number of metres.";
  if (Math.max(width, height) * cellSize > MAX_EXTENT_METERS) return `The area must not exceed ${MAX_EXTENT_METERS / 1000} km per side.`;
  return null;
}
