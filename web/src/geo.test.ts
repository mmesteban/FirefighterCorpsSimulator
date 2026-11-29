import { describe, expect, it } from "vitest";
import type { Grid } from "./api";
import { cellAt, checkGridRequest, gridPoint, previewQuad } from "./geo";
import { FireFrame } from "./frame";

const center = { latitude: 40.75, longitude: -4.03 };

/** Grid whose bounds come from the same geometry as the server (GridGeometry port). */
function makeGrid(width: number, height: number, cell: number): Grid {
  const p = (gx: number, gy: number) => gridPoint(center, width, height, cell, gx, gy);
  return {
    id: "g", source: "Synthetic", width, height, cellSizeMeters: cell,
    bounds: { center, northWest: p(0, 0), northEast: p(width, 0), southEast: p(width, height), southWest: p(0, height) },
    resolution: { cellSizeMeters: cell, elevationMeters: 30, landCoverMeters: 10, landCoverSamplesPerAxis: 3, cellsFinerThanElevation: false, cellsFinerThanLandCover: false },
    minHeight: 0, maxHeight: 0, fuelLegend: [], fuel: [], heights: [], attribution: [],
  };
}

describe("grid geometry", () => {
  it("matches the server's corners for a known request", () => {
    // Values printed by FireSim.Terrain for (40.75, -4.03), 80x40 cells of 60 m.
    const [nw, , se] = previewQuad(center, 80, 40, 60);
    expect(nw[1]).toBeCloseTo(40.760806, 5);
    expect(nw[0]).toBeCloseTo(-4.058423, 5);
    expect(se[1]).toBeCloseTo(40.739194, 5);
    expect(se[0]).toBeCloseTo(-4.001586, 5);
  });

  it("maps every cell centre back to its own cell, even on the largest grid", () => {
    for (const [w, h, cell] of [[200, 150, 30], [1000, 1000, 50], [1000, 600, 1]] as const) {
      const grid = makeGrid(w, h, cell);
      for (const [x, y] of [[0, 0], [w - 1, 0], [0, h - 1], [w - 1, h - 1], [Math.floor(w / 2), Math.floor(h / 3)]]) {
        const p = gridPoint(center, w, h, cell, x + 0.5, y + 0.5);
        expect(cellAt(grid, p)).toEqual({ x, y });
      }
    }
  });

  it("returns null outside the grid", () => {
    const grid = makeGrid(10, 10, 30);
    expect(cellAt(grid, gridPoint(center, 10, 10, 30, -0.5, 5))).toBeNull();
    expect(cellAt(grid, gridPoint(center, 10, 10, 30, 5, 10.5))).toBeNull();
  });

  it("validates like the API", () => {
    expect(checkGridRequest(200, 150, 30)).toBeNull();
    expect(checkGridRequest(0, 10, 30)).toMatch(/Width/);
    expect(checkGridRequest(10, 1001, 30)).toMatch(/Height/);
    expect(checkGridRequest(1000, 10, 60)).toMatch(/50 km/);
    expect(checkGridRequest(10, 10, 0)).toMatch(/Cell size/);
  });
});

describe("FireFrame", () => {
  it("applies consecutive deltas and rejects gaps", () => {
    const frame = FireFrame.fromSnapshot({ states: [0, 0, 2, 0], heat: [0, 0, 100, 0], moisture: [0.2, 0.2, 0.2, 0.2] }, 0);
    const stats = { unburned: 0, heating: 0, burning: 0, cooling: 0, burned: 0, burnedAreaHectares: 0 };
    const delta = (fromTick: number, tick: number, indices: number[], states: number[], heat: number[]) => ({
      simulationId: "s", fromTick, tick, elapsedSeconds: tick * 60, stats, fireActive: true, indices, states, heat,
      moisture: indices.map(() => 0.1),
    });

    expect(frame.apply(delta(0, 1, [1, 3], [1, 1], [5, 6]))).toBe(true);
    expect(Array.from(frame.states)).toEqual([0, 1, 2, 1]);
    expect(frame.heat[3]).toBeCloseTo(6);
    expect(frame.moisture[3]).toBeCloseTo(0.1);
    expect(frame.moisture[0]).toBeCloseTo(0.2);

    expect(frame.apply(delta(5, 6, [0], [2], [100]))).toBe(false); // gap: unchanged
    expect(frame.states[0]).toBe(0);
    expect(frame.tick).toBe(1);
  });
});
