// Contour lines for the 3D top surface. Marching triangles on the same triangulation the mesh
// renders, so every segment lies exactly on a drawn triangle (no lines floating above or sinking
// into the surface, and no ambiguous saddle cases as with marching squares). Pure, unit-testable.

/** Candidate contour intervals in metres. */
const INTERVALS = [1, 2, 5, 10, 20, 50, 100, 200, 500, 1000];
/** Most contour levels wanted across the relief. */
const MAX_LEVELS = 25;
/** Every Nth level is an index contour (drawn darker). */
export const INDEX_EVERY = 5;

/** Smallest "nice" interval that gives at most ~25 levels across the relief (in metres). */
export function niceContourInterval(reliefMeters: number): number {
  for (const interval of INTERVALS) if (reliefMeters / interval <= MAX_LEVELS) return interval;
  return INTERVALS[INTERVALS.length - 1];
}

export interface ContourInput {
  /** Top-surface vertex positions (x, y, z); only x and z are used. */
  positions: Float32Array;
  /** Terrain height in metres per vertex. */
  heights: Float32Array;
  /** Triangle indices (the same ones the mesh renders). */
  indices: Uint32Array;
  minHeight: number;
  exaggeration: number;
  interval: number;
}

export interface Contours {
  /** Line-segment pairs (x, y, z) for ordinary contours. */
  normal: Float32Array;
  /** Line-segment pairs for index contours (every INDEX_EVERY-th level). */
  index: Float32Array;
}

export function buildContours(input: ContourInput): Contours {
  const { positions: p, heights: h, indices, minHeight, exaggeration: k, interval } = input;
  const normal: number[] = [];
  const index: number[] = [];
  const crossing = [0, 0, 0, 0]; // two points: x0, z0, x1, z1

  for (let t = 0; t < indices.length; t += 3) {
    const v = [indices[t], indices[t + 1], indices[t + 2]];
    const hv = [h[v[0]], h[v[1]], h[v[2]]];
    const lo = Math.min(hv[0], hv[1], hv[2]);
    const hi = Math.max(hv[0], hv[1], hv[2]);

    // Levels L with lo < L <= hi cross this triangle (a vertex counts as "above" when h >= L).
    for (let n = Math.floor(lo / interval) + 1; n * interval <= hi; n++) {
      const level = n * interval;
      let found = 0;
      for (let e = 0; e < 3 && found < 2; e++) {
        const a = e;
        const b = (e + 1) % 3;
        const aboveA = hv[a] >= level;
        const aboveB = hv[b] >= level;
        if (aboveA === aboveB) continue;
        const f = (level - hv[a]) / (hv[b] - hv[a]);
        const ia = v[a] * 3;
        const ib = v[b] * 3;
        crossing[found * 2] = p[ia] + (p[ib] - p[ia]) * f;
        crossing[found * 2 + 1] = p[ia + 2] + (p[ib + 2] - p[ia + 2]) * f;
        found++;
      }
      if (found < 2) continue;

      const y = (level - minHeight) * k;
      const out = n % INDEX_EVERY === 0 ? index : normal;
      out.push(crossing[0], y, crossing[1], crossing[2], y, crossing[3]);
    }
  }
  return { normal: new Float32Array(normal), index: new Float32Array(index) };
}
