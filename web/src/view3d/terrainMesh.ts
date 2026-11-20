// Geometry for the 3D terrain block: a relief surface on top, soil-strata walls on the four
// cut faces and a flat base, like a geological block diagram. Pure functions over typed arrays,
// no WebGL, so they can be unit tested.
//
// World frame (metres): x = east (grid x), z = south (grid y), y = up.
// Grid cell (0, 0) is the north-west corner, as everywhere else in the app.

export interface BlockInput {
  width: number;
  height: number;
  cellSize: number;
  /** Row-major cell heights, index = y * width + x. */
  heights: ArrayLike<number>;
  minHeight: number;
  maxHeight: number;
  /** Vertical exaggeration factor (1 = true scale). */
  exaggeration: number;
}

export interface MeshArrays {
  positions: Float32Array;
  indices: Uint32Array;
}

export interface BlockGeometry {
  /** Top surface. UVs map exactly onto the grid canvas (u = x / W, v = y / H, no flip). */
  top: MeshArrays & { uvs: Float32Array; columns: number; rows: number; step: number };
  /** Walls plus base, with per-vertex sRGB colours (0–1) for the soil strata. */
  sides: MeshArrays & { colors: Float32Array };
  /** Line segment pairs outlining the block. */
  outline: Float32Array;
  baseDepth: number;
  /** Block size in world units: x and z extents, and the highest top y. */
  size: { x: number; z: number; top: number };
}

/** Largest number of mesh segments along one side; larger grids are decimated (the texture keeps full detail). */
export const MAX_SEGMENTS_PER_SIDE = 512;

// Soil strata (sRGB). Thicknesses are fractions of baseDepth, measured down from the surface.
export const STRATA = {
  topsoil: { color: [0.23, 0.17, 0.12], to: 0.1 },
  subsoil: { color: [0.48, 0.34, 0.2], colorDeep: [0.42, 0.29, 0.17], to: 0.42 },
  bedrock: { color: [0.55, 0.53, 0.5], colorDeep: [0.36, 0.35, 0.33] },
  base: [0.2, 0.19, 0.18],
} as const;

/**
 * Heights at cell corners, (W+1) × (H+1), row-major. Each corner is the mean of the up-to-4 cells
 * that touch it, so the surface passes smoothly between cell values and spans the exact grid extent.
 */
export function cornerHeights(width: number, height: number, heights: ArrayLike<number>): Float32Array {
  const out = new Float32Array((width + 1) * (height + 1));
  for (let cy = 0; cy <= height; cy++) {
    for (let cx = 0; cx <= width; cx++) {
      let sum = 0;
      let n = 0;
      for (let y = cy - 1; y <= cy; y++) {
        if (y < 0 || y >= height) continue;
        for (let x = cx - 1; x <= cx; x++) {
          if (x < 0 || x >= width) continue;
          sum += heights[y * width + x];
          n++;
        }
      }
      out[cy * (width + 1) + cx] = sum / n;
    }
  }
  return out;
}

/** Corner indices 0, s, 2s, … along a side of n cells, always ending at n. */
export function sampleCorners(n: number, step: number): number[] {
  const out: number[] = [];
  for (let c = 0; c < n; c += step) out.push(c);
  out.push(n);
  return out;
}

export function decimationStep(width: number, height: number): number {
  return Math.max(1, Math.ceil(Math.max(width, height) / MAX_SEGMENTS_PER_SIDE));
}

/** Thickness of the block below the lowest point of the surface. */
export function baseDepthFor(sizeX: number, sizeZ: number, scaledRelief: number): number {
  return Math.max(0.08 * Math.max(sizeX, sizeZ), 0.25 * scaledRelief);
}

/** Grid cell under a texture coordinate on the top surface (u east, v south). */
export function uvToCell(u: number, v: number, width: number, height: number): { x: number; y: number } {
  return {
    x: Math.min(width - 1, Math.max(0, Math.floor(u * width))),
    y: Math.min(height - 1, Math.max(0, Math.floor(v * height))),
  };
}

export function buildBlock(input: BlockInput): BlockGeometry {
  const { width: W, height: H, cellSize: d, minHeight, exaggeration: k } = input;
  const corners = cornerHeights(W, H, input.heights);
  const step = decimationStep(W, H);
  const xs = sampleCorners(W, step);
  const ys = sampleCorners(H, step);
  const cornerY = (cx: number, cy: number) => (corners[cy * (W + 1) + cx] - minHeight) * k;

  const sizeX = W * d;
  const sizeZ = H * d;
  const relief = (input.maxHeight - minHeight) * k;
  const baseDepth = baseDepthFor(sizeX, sizeZ, relief);

  // ---- Top surface ----
  const columns = xs.length;
  const rows = ys.length;
  const topPos = new Float32Array(columns * rows * 3);
  const topUv = new Float32Array(columns * rows * 2);
  let topMax = 0;
  for (let j = 0; j < rows; j++) {
    for (let i = 0; i < columns; i++) {
      const v = j * columns + i;
      const y = cornerY(xs[i], ys[j]);
      topMax = Math.max(topMax, y);
      topPos.set([xs[i] * d, y, ys[j] * d], v * 3);
      topUv.set([xs[i] / W, ys[j] / H], v * 2);
    }
  }
  const topIdx = new Uint32Array((columns - 1) * (rows - 1) * 6);
  let t = 0;
  for (let j = 0; j < rows - 1; j++) {
    for (let i = 0; i < columns - 1; i++) {
      const a = j * columns + i;
      const b = a + 1;
      const c = a + columns;
      const e = c + 1;
      // Counter-clockwise seen from above (+y normal): (a, c, b) and (b, c, e).
      topIdx.set([a, c, b, b, c, e], t);
      t += 6;
    }
  }

  // ---- Walls: walk the perimeter clockwise seen from above (NW → NE → SE → SW → NW) ----
  // For points along that walk, (along × down) points outward, which gives outward-facing quads.
  const perimeter: [number, number][] = [];
  for (const cx of xs) perimeter.push([cx, 0]); // north edge, west → east
  for (const cy of ys.slice(1)) perimeter.push([W, cy]); // east edge, north → south
  for (const cx of [...xs].reverse().slice(1)) perimeter.push([cx, H]); // south edge, east → west
  for (const cy of [...ys].reverse().slice(1, -1)) perimeter.push([0, cy]); // west edge, south → north (NW closes the loop below)

  // Each column has 6 vertices (strata boundaries duplicated for crisp colour bands):
  // surface, topsoil bottom | subsoil top, subsoil bottom | bedrock top, base.
  const top1 = STRATA.topsoil.to * baseDepth;
  const top2 = STRATA.subsoil.to * baseDepth;
  const columnColors = [
    STRATA.topsoil.color, STRATA.topsoil.color,
    STRATA.subsoil.color, STRATA.subsoil.colorDeep,
    STRATA.bedrock.color, STRATA.bedrock.colorDeep,
  ];
  const VERTS_PER_COLUMN = 6;
  const bands: [number, number][] = [[0, 1], [2, 3], [4, 5]];

  // Walls are built edge by edge so each edge gets its own vertices (sharp corners, flat normals).
  const edges: [number, number][][] = [];
  {
    let current: [number, number][] = [];
    for (let p = 0; p < perimeter.length; p++) {
      current.push(perimeter[p]);
      const [cx, cy] = perimeter[p];
      const isCorner = (cx === 0 || cx === W) && (cy === 0 || cy === H);
      if (isCorner && current.length > 1) {
        edges.push(current);
        current = [perimeter[p]];
      }
    }
    current.push(perimeter[0]); // close the loop back to NW
    edges.push(current);
  }

  const sidePos: number[] = [];
  const sideCol: number[] = [];
  const sideIdx: number[] = [];
  for (const edge of edges) {
    const first = sidePos.length / 3;
    for (const [cx, cy] of edge) {
      const s = cornerY(cx, cy);
      const ys6 = [s, s - top1, s - top1, s - top2, s - top2, -baseDepth];
      for (let r = 0; r < VERTS_PER_COLUMN; r++) {
        sidePos.push(cx * d, ys6[r], cy * d);
        sideCol.push(...columnColors[r]);
      }
    }
    for (let i = 0; i < edge.length - 1; i++) {
      for (const [r0, r1] of bands) {
        const a = first + i * VERTS_PER_COLUMN + r0; // this column, upper
        const b = first + (i + 1) * VERTS_PER_COLUMN + r0; // next column, upper
        const c = first + i * VERTS_PER_COLUMN + r1; // this column, lower
        const e = first + (i + 1) * VERTS_PER_COLUMN + r1; // next column, lower
        sideIdx.push(a, b, c, b, e, c);
      }
    }
  }

  // Base (normal −y).
  const baseFirst = sidePos.length / 3;
  for (const [x, z] of [[0, 0], [sizeX, 0], [sizeX, sizeZ], [0, sizeZ]]) {
    sidePos.push(x, -baseDepth, z);
    sideCol.push(...STRATA.base);
  }
  sideIdx.push(baseFirst, baseFirst + 1, baseFirst + 3, baseFirst + 1, baseFirst + 2, baseFirst + 3);

  // ---- Outline: surface profile around the top, the four vertical corners and the base rectangle ----
  const outline: number[] = [];
  const loop = [...perimeter, perimeter[0]];
  for (let p = 0; p < loop.length - 1; p++) {
    const [x0, z0] = loop[p];
    const [x1, z1] = loop[p + 1];
    outline.push(x0 * d, cornerY(x0, z0), z0 * d, x1 * d, cornerY(x1, z1), z1 * d);
  }
  const cornerPts: [number, number][] = [[0, 0], [W, 0], [W, H], [0, H]];
  for (const [cx, cy] of cornerPts) outline.push(cx * d, cornerY(cx, cy), cy * d, cx * d, -baseDepth, cy * d);
  for (let p = 0; p < 4; p++) {
    const [x0, z0] = cornerPts[p];
    const [x1, z1] = cornerPts[(p + 1) % 4];
    outline.push(x0 * d, -baseDepth, z0 * d, x1 * d, -baseDepth, z1 * d);
  }

  return {
    top: { positions: topPos, uvs: topUv, indices: topIdx, columns, rows, step },
    sides: { positions: new Float32Array(sidePos), colors: new Float32Array(sideCol), indices: new Uint32Array(sideIdx) },
    outline: new Float32Array(outline),
    baseDepth,
    size: { x: sizeX, z: sizeZ, top: topMax },
  };
}
