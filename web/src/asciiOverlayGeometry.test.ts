import { describe, expect, it } from "vitest";
import { gridScreenMapper, visibleCellRange, type ScreenQuad } from "./asciiOverlayGeometry";

/** 100 × 50 grid drawn at 10 px per cell, NW corner at (offsetX, offsetY). */
const quadAt = (offsetX: number, offsetY: number, px = 10): ScreenQuad => [
  [offsetX, offsetY],
  [offsetX + 100 * px, offsetY],
  [offsetX + 100 * px, offsetY + 50 * px],
  [offsetX, offsetY + 50 * px],
];

describe("gridScreenMapper", () => {
  it("interpolates between the projected corners", () => {
    const m = gridScreenMapper(quadAt(20, 30), 100, 50);
    expect(m.at(0, 0)).toEqual([20, 30]);
    expect(m.at(100, 50)).toEqual([1020, 530]);
    expect(m.at(10.5, 2.5)).toEqual([125, 55]); // centre of cell (10, 2)
    expect(m.cellWidth).toBeCloseTo(10);
    expect(m.cellHeight).toBeCloseTo(10);
  });

  it("round-trips screen ↔ grid, also for a skewed quad", () => {
    const skewed: ScreenQuad = [[0, 0], [400, 40], [440, 240], [40, 200]];
    const m = gridScreenMapper(skewed, 40, 20);
    for (const [gx, gy] of [[0, 0], [12.3, 7.7], [40, 20]]) {
      const [sx, sy] = m.at(gx, gy);
      const [bx, by] = m.toGrid(sx, sy);
      expect(bx).toBeCloseTo(gx, 6);
      expect(by).toBeCloseTo(gy, 6);
    }
  });
});

describe("visibleCellRange", () => {
  it("covers the cells under the viewport, padded and clamped", () => {
    // Viewport 200 × 100 px, grid NW at (−300, −120): cells 30..50 × 12..22 on screen.
    const m = gridScreenMapper(quadAt(-300, -120), 100, 50);
    expect(visibleCellRange(m, 200, 100, 100, 50)).toEqual({ x0: 29, x1: 51, y0: 11, y1: 23 });
  });

  it("clamps to the grid when it is smaller than the viewport", () => {
    const m = gridScreenMapper(quadAt(50, 50, 2), 100, 50);
    expect(visibleCellRange(m, 1000, 800, 100, 50)).toEqual({ x0: 0, x1: 99, y0: 0, y1: 49 });
  });

  it("is null when the grid is off screen", () => {
    const m = gridScreenMapper(quadAt(5000, 0), 100, 50);
    expect(visibleCellRange(m, 800, 600, 100, 50)).toBeNull();
  });

  it("scales with zoom", () => {
    const m = gridScreenMapper(quadAt(0, 0, 40), 100, 50); // 40 px cells
    expect(visibleCellRange(m, 400, 200, 100, 50, 0)).toEqual({ x0: 0, x1: 10, y0: 0, y1: 5 });
  });
});
