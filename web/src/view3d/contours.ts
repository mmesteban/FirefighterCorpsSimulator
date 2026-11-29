// Contour lines for the 3D top surface. Marching triangles on the same triangulation the mesh
// renders, so every segment lies exactly on a drawn triangle (no lines floating above or sinking
// into the surface, and no ambiguous saddle cases as with marching squares). Optionally the
// segments are chained into polylines and labelled with their height, the line breaking where the
// number sits, like on a topographic map. Pure, unit-testable.

/** Candidate contour intervals in metres (whole numbers, so every level is a whole metre). */
const INTERVALS = [1, 2, 5, 10, 20, 50, 100, 200, 500, 1000];
/** Most contour levels wanted across the relief. */
const MAX_LEVELS = 25;
/** Every Nth level is an index contour (drawn darker, and the one that gets labels). */
export const INDEX_EVERY = 5;

/** Smallest "nice" interval that gives at most ~25 levels across the relief (in metres). */
export function niceContourInterval(reliefMeters: number): number {
  for (const interval of INTERVALS) if (reliefMeters / interval <= MAX_LEVELS) return interval;
  return INTERVALS[INTERVALS.length - 1];
}

/** Label text for a contour level: whole metres with the unit, e.g. "1250 m". */
export const formatContourLevel = (levelMeters: number) => `${Math.round(levelMeters)} m`;

export interface LabelOptions {
  /** Distance between labels along a contour (world units). */
  spacing: number;
  /** Height of the label text (world units); the gap left in the line is sized from it. */
  textHeight: number;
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
  /** When given, contours get height labels and the lines are broken under them. */
  labels?: LabelOptions;
}

/** A height label lying on the surface. Text runs along (tx, tz); its top faces uphill. */
export interface ContourLabel {
  /** Centre on the contour line (world units, y already exaggerated). */
  x: number;
  y: number;
  z: number;
  /** Contour height in metres (a whole multiple of the interval). */
  level: number;
  text: string;
  /** Length of the gap left in the line (world units). */
  length: number;
  /** Unit direction along the line, left → right as the text reads. */
  tx: number;
  tz: number;
  /** Unit horizontal direction uphill (towards the top of the text). */
  ux: number;
  uz: number;
  /** Terrain rise per unit of horizontal distance uphill (real metres, not exaggerated). */
  slope: number;
}

export interface Contours {
  /** Line-segment pairs (x, y, z) for ordinary contours. */
  normal: Float32Array;
  /** Line-segment pairs for index contours (every INDEX_EVERY-th level). */
  index: Float32Array;
  /** Height labels (empty unless `labels` was requested). */
  labels: ContourLabel[];
}

/** Raw marching-triangles output: one entry per segment, in parallel arrays. */
export interface Segments {
  count: number;
  /** Level number n (height = n × interval). */
  level: number[];
  /** x0, z0, x1, z1 per segment. */
  xz: number[];
  /** Keys of the two mesh edges the end points lie on (shared by the neighbouring segment). */
  keys: number[];
  /** Terrain gradient (dh/dx, dh/dz) of the segment's triangle, in metres per metre. */
  grad: number[];
}

/** A chain of segments at one level. */
export interface Polyline {
  level: number;
  /** x, z per point. */
  points: number[];
  /** dh/dx, dh/dz per segment (points.length / 2 - 1 entries). */
  grads: number[];
}

export function buildContours(input: ContourInput): Contours {
  const { minHeight, exaggeration: k, interval } = input;
  const segs = marchTriangles(input);
  const yOf = (n: number) => (n * interval - minHeight) * k;

  if (!input.labels) {
    const normal: number[] = [];
    const index: number[] = [];
    for (let s = 0; s < segs.count; s++) {
      const n = segs.level[s];
      const y = yOf(n);
      const q = s * 4;
      (n % INDEX_EVERY === 0 ? index : normal).push(segs.xz[q], y, segs.xz[q + 1], segs.xz[q + 2], y, segs.xz[q + 3]);
    }
    return { normal: new Float32Array(normal), index: new Float32Array(index), labels: [] };
  }

  // Label index contours; if the relief is too small to contain one, label every level.
  const hasIndex = segs.level.some((n) => n % INDEX_EVERY === 0);
  const labelled = (n: number) => !hasIndex || n % INDEX_EVERY === 0;

  const normal: number[] = [];
  const index: number[] = [];
  const labels: ContourLabel[] = [];
  for (const line of chainContours(segs)) {
    const n = line.level;
    const y = yOf(n);
    const out = n % INDEX_EVERY === 0 ? index : normal;
    const placed = labelled(n) ? placeLabels(line, n * interval, input.labels) : { labels: [], gaps: [] };
    for (const label of placed.labels) labels.push({ ...label, y });
    for (const [x0, z0, x1, z1] of splitAroundGaps(line.points, placed.gaps)) out.push(x0, y, z0, x1, y, z1);
  }
  return { normal: new Float32Array(normal), index: new Float32Array(index), labels };
}

function marchTriangles(input: ContourInput): Segments {
  const { positions: p, heights: h, indices, interval } = input;
  const vertexCount = h.length;
  const segs: Segments = { count: 0, level: [], xz: [], keys: [], grad: [] };
  const crossing = [0, 0, 0, 0]; // two points: x0, z0, x1, z1
  const edgeKeys = [0, 0];

  for (let t = 0; t < indices.length; t += 3) {
    const v = [indices[t], indices[t + 1], indices[t + 2]];
    const hv = [h[v[0]], h[v[1]], h[v[2]]];
    const lo = Math.min(hv[0], hv[1], hv[2]);
    const hi = Math.max(hv[0], hv[1], hv[2]);
    if (hi <= lo) continue;

    // Triangle gradient from its plane through (x, z, h).
    const ax = p[v[1] * 3] - p[v[0] * 3], az = p[v[1] * 3 + 2] - p[v[0] * 3 + 2], ah = hv[1] - hv[0];
    const bx = p[v[2] * 3] - p[v[0] * 3], bz = p[v[2] * 3 + 2] - p[v[0] * 3 + 2], bh = hv[2] - hv[0];
    const nx = az * bh - ah * bz;
    const nz = ah * bx - ax * bh;
    const nh = ax * bz - az * bx;
    const gx = nh !== 0 ? -nx / nh : 0;
    const gz = nh !== 0 ? -nz / nh : 0;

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
        // The neighbouring triangle crosses the same edge at the same point: key by the edge.
        edgeKeys[found] = Math.min(v[a], v[b]) * vertexCount + Math.max(v[a], v[b]);
        found++;
      }
      if (found < 2) continue;
      segs.level.push(n);
      segs.xz.push(crossing[0], crossing[1], crossing[2], crossing[3]);
      segs.keys.push(edgeKeys[0], edgeKeys[1]);
      segs.grad.push(gx, gz);
      segs.count++;
    }
  }
  return segs;
}

/** Joins segments of the same level that share an end point into polylines (open or closed). */
export function chainContours(segs: Segments): Polyline[] {
  const byLevel = new Map<number, number[]>();
  for (let s = 0; s < segs.count; s++) {
    const list = byLevel.get(segs.level[s]);
    if (list) list.push(s);
    else byLevel.set(segs.level[s], [s]);
  }

  const lines: Polyline[] = [];
  for (const [level, ids] of byLevel) {
    const atKey = new Map<number, number[]>();
    for (const s of ids) {
      for (const key of [segs.keys[s * 2], segs.keys[s * 2 + 1]]) {
        const list = atKey.get(key);
        if (list) list.push(s);
        else atKey.set(key, [s]);
      }
    }
    const used = new Set<number>();

    /** Walks from `key` along unused segments; returns [x, z] points and gradients in walk order. */
    const walk = (key: number) => {
      const points: number[] = [];
      const grads: number[] = [];
      for (;;) {
        const next = atKey.get(key)?.find((s) => !used.has(s));
        if (next === undefined) return { points, grads };
        used.add(next);
        const forward = segs.keys[next * 2] === key; // entered at end 0 → leave at end 1
        const q = next * 4;
        points.push(forward ? segs.xz[q + 2] : segs.xz[q], forward ? segs.xz[q + 3] : segs.xz[q + 1]);
        grads.push(segs.grad[next * 2], segs.grad[next * 2 + 1]);
        key = forward ? segs.keys[next * 2 + 1] : segs.keys[next * 2];
      }
    };

    for (const s of ids) {
      if (used.has(s)) continue;
      used.add(s);
      const q = s * 4;
      const ahead = walk(segs.keys[s * 2 + 1]);
      const behind = walk(segs.keys[s * 2]);
      // behind runs away from the start point: reverse it (as points and as segments).
      const points: number[] = [];
      for (let i = behind.points.length - 2; i >= 0; i -= 2) points.push(behind.points[i], behind.points[i + 1]);
      points.push(segs.xz[q], segs.xz[q + 1], segs.xz[q + 2], segs.xz[q + 3], ...ahead.points);
      const grads: number[] = [];
      for (let i = behind.grads.length - 2; i >= 0; i -= 2) grads.push(behind.grads[i], behind.grads[i + 1]);
      grads.push(segs.grad[s * 2], segs.grad[s * 2 + 1], ...ahead.grads);
      lines.push({ level, points, grads });
    }
  }
  return lines;
}

/** Estimated label length for a text height (bold sans digits ≈ 0.6 em) plus some clearance. */
export const labelLength = (text: string, textHeight: number) => textHeight * (0.62 * text.length + 0.8);

/**
 * Places labels every `spacing` along a polyline, only where it is fairly straight over the label
 * length. Returns the labels (without y) and the arc-length intervals to leave out of the line.
 */
export function placeLabels(
  line: Polyline,
  levelMeters: number,
  opts: LabelOptions,
): { labels: Omit<ContourLabel, "y">[]; gaps: [number, number][] } {
  const pts = line.points;
  const count = pts.length / 2;
  const cum = new Float64Array(count);
  for (let i = 1; i < count; i++)
    cum[i] = cum[i - 1] + Math.hypot(pts[i * 2] - pts[i * 2 - 2], pts[i * 2 + 1] - pts[i * 2 - 1]);
  const total = cum[count - 1];

  const text = formatContourLevel(levelMeters);
  const length = labelLength(text, opts.textHeight);
  const labels: Omit<ContourLabel, "y">[] = [];
  const gaps: [number, number][] = [];
  if (count < 2 || total < 2.5 * length) return { labels, gaps };

  /** Segment index containing arc length s, and the point there. */
  const at = (s: number): { i: number; x: number; z: number } => {
    let i = 0;
    let hi = count - 1;
    while (hi - i > 1) {
      const mid = (i + hi) >> 1;
      if (cum[mid] <= s) i = mid;
      else hi = mid;
    }
    const segLen = cum[i + 1] - cum[i];
    const f = segLen > 0 ? (s - cum[i]) / segLen : 0;
    return { i, x: pts[i * 2] + (pts[i * 2 + 2] - pts[i * 2]) * f, z: pts[i * 2 + 1] + (pts[i * 2 + 3] - pts[i * 2 + 1]) * f };
  };

  const candidates: number[] = [];
  if (total < opts.spacing) candidates.push(total / 2);
  else for (let s = opts.spacing / 2; s <= total - length / 2; s += opts.spacing) candidates.push(s);

  const half = length / 2;
  for (const centre of candidates) {
    // Try the spot itself, then a little either side, looking for a straight stretch.
    for (const shift of [0, -half, half, -length, length]) {
      const s = centre + shift;
      if (s - half < 0 || s + half > total) continue;
      const a = at(s - half);
      const b = at(s + half);
      const chord = Math.hypot(b.x - a.x, b.z - a.z);
      if (chord < 0.9 * length) continue;
      if (gaps.length && s - half < gaps[gaps.length - 1][1] + length) continue; // too close to the last one

      const c = at(s);
      let tx = (b.x - a.x) / chord;
      let tz = (b.z - a.z) / chord;
      const gx = line.grads[c.i * 2];
      const gz = line.grads[c.i * 2 + 1];
      // Uphill is to the left of the reading direction: (ux, uz) = (tz, −tx). Flip to match the slope.
      if (tz * gx - tx * gz < 0) {
        tx = -tx;
        tz = -tz;
      }
      const ux = tz;
      const uz = -tx;
      labels.push({ x: c.x, z: c.z, level: levelMeters, text, length, tx, tz, ux, uz, slope: Math.max(0, gx * ux + gz * uz) });
      gaps.push([s - half, s + half]);
      break;
    }
  }
  return { labels, gaps };
}

/** Polyline points split into segments [x0, z0, x1, z1], leaving out the arc-length gaps. */
export function splitAroundGaps(points: number[], gaps: [number, number][]): [number, number, number, number][] {
  const out: [number, number, number, number][] = [];
  let s0 = 0;
  for (let i = 0; i + 3 < points.length; i += 2) {
    const x0 = points[i], z0 = points[i + 1], x1 = points[i + 2], z1 = points[i + 3];
    const len = Math.hypot(x1 - x0, z1 - z0);
    const s1 = s0 + len;
    // Visible parts of [s0, s1] after removing the gaps (gaps are sorted and disjoint).
    let from = s0;
    for (const [g0, g1] of gaps) {
      if (g1 <= from || g0 >= s1) continue;
      if (g0 > from) pushPart(from, g0);
      from = Math.max(from, g1);
    }
    if (from < s1) pushPart(from, s1);
    s0 = s1;

    function pushPart(a: number, b: number) {
      if (len === 0 || b - a <= 0) return;
      const fa = (a - (s1 - len)) / len;
      const fb = (b - (s1 - len)) / len;
      out.push([x0 + (x1 - x0) * fa, z0 + (z1 - z0) * fa, x0 + (x1 - x0) * fb, z0 + (z1 - z0) * fb]);
    }
  }
  return out;
}
