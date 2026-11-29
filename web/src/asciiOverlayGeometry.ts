// Grid ↔ screen mapping for the 2D ASCII text overlay. The grid's four corners are projected to
// the screen and positions are interpolated between them (bilinear), so nothing assumes an
// axis-aligned rectangle. Pure, unit-tested.

export type ScreenPoint = [number, number];

/** Projected grid corners in screen pixels, in gridQuad order: NW, NE, SE, SW. */
export type ScreenQuad = [ScreenPoint, ScreenPoint, ScreenPoint, ScreenPoint];

export interface GridScreenMapper {
  /** Screen position of grid point (gx, gy), in cells from the north-west corner (fractions allowed). */
  at(gx: number, gy: number): ScreenPoint;
  /** On-screen cell size: width along the rows and height along the columns, in pixels. */
  cellWidth: number;
  cellHeight: number;
  /**
   * Grid position (in cells) of a screen point, inverting the parallelogram spanned by the NW, NE and
   * SW corners. Exact for a parallelogram; for the near-rectangle a north-up map gives, within a
   * small fraction of a cell (callers pad ranges by a cell or two).
   */
  toGrid(sx: number, sy: number): [number, number];
}

export function gridScreenMapper(quad: ScreenQuad, width: number, height: number): GridScreenMapper {
  const [nw, ne, se, sw] = quad;
  // Per-cell steps along a row (east) and down a column (south), from the NW corner.
  const ex = [(ne[0] - nw[0]) / width, (ne[1] - nw[1]) / width];
  const ey = [(sw[0] - nw[0]) / height, (sw[1] - nw[1]) / height];
  const det = ex[0] * ey[1] - ex[1] * ey[0];

  return {
    at(gx, gy) {
      const u = gx / width;
      const v = gy / height;
      const top0 = nw[0] + (ne[0] - nw[0]) * u, top1 = nw[1] + (ne[1] - nw[1]) * u;
      const bot0 = sw[0] + (se[0] - sw[0]) * u, bot1 = sw[1] + (se[1] - sw[1]) * u;
      return [top0 + (bot0 - top0) * v, top1 + (bot1 - top1) * v];
    },
    cellWidth: Math.hypot(ex[0], ex[1]),
    cellHeight: Math.hypot(ey[0], ey[1]),
    toGrid(sx, sy) {
      if (det === 0) return [NaN, NaN];
      const dx = sx - nw[0];
      const dy = sy - nw[1];
      return [(dx * ey[1] - dy * ey[0]) / det, (ex[0] * dy - ex[1] * dx) / det];
    },
  };
}

export interface CellRange {
  /** Inclusive cell index ranges. */
  x0: number;
  x1: number;
  y0: number;
  y1: number;
}

/**
 * Cells that may be visible in a viewport of viewW × viewH pixels: the grid positions of the four
 * viewport corners, padded by `pad` cells and clamped to the grid. Null when nothing is on screen.
 */
export function visibleCellRange(mapper: GridScreenMapper, viewW: number, viewH: number, width: number, height: number, pad = 1): CellRange | null {
  let minX = Infinity, maxX = -Infinity, minY = Infinity, maxY = -Infinity;
  for (const [sx, sy] of [[0, 0], [viewW, 0], [viewW, viewH], [0, viewH]]) {
    const [gx, gy] = mapper.toGrid(sx, sy);
    if (!Number.isFinite(gx) || !Number.isFinite(gy)) return null;
    minX = Math.min(minX, gx); maxX = Math.max(maxX, gx);
    minY = Math.min(minY, gy); maxY = Math.max(maxY, gy);
  }
  const x0 = Math.max(0, Math.floor(minX) - pad);
  const x1 = Math.min(width - 1, Math.floor(maxX) + pad);
  const y0 = Math.max(0, Math.floor(minY) - pad);
  const y1 = Math.min(height - 1, Math.floor(maxY) + pad);
  return x0 > x1 || y0 > y1 ? null : { x0, x1, y0, y1 };
}
