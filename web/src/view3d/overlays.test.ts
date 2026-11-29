import { describe, expect, it } from "vitest";
import { compassVectors, type Vec2, type Vec3 } from "./compass";
import { buildContours, INDEX_EVERY, niceContourInterval } from "./contours";
import { buildBlock } from "./terrainMesh";
import { CALM_DROOP_DEG, FULL_LIFT_KMH, sockDirection, sockDroop } from "./windsock";

describe("contour interval", () => {
  it("picks a nice interval giving at most ~25 levels", () => {
    expect(niceContourInterval(0)).toBe(1);
    expect(niceContourInterval(25)).toBe(1);
    expect(niceContourInterval(50)).toBe(2);
    expect(niceContourInterval(760)).toBe(50); // Cercedilla grid: 1103–1864 m
    expect(niceContourInterval(3000)).toBe(200);
  });
});

/** Block over a west→east ramp: height = 100 + slope · x (cell centres). */
function ramp(width: number, height: number, slopePerCell: number) {
  const heights = new Float32Array(width * height);
  for (let y = 0; y < height; y++) for (let x = 0; x < width; x++) heights[y * width + x] = 100 + slopePerCell * x;
  const max = 100 + slopePerCell * (width - 1);
  const block = buildBlock({ width, height, cellSize: 10, heights, minHeight: 100, maxHeight: max, exaggeration: 2 });
  return { block, min: 100, max };
}

describe("contours", () => {
  it("gives nothing on flat ground", () => {
    const { block } = ramp(8, 8, 0);
    const c = buildContours({ ...block.top, minHeight: 100, exaggeration: 2, interval: 5 });
    expect(c.normal.length + c.index.length).toBe(0);
  });

  it("draws straight north–south lines on an east-facing ramp, at the level heights", () => {
    const { block } = ramp(20, 10, 10); // corners rise 10 m per cell eastward
    const c = buildContours({ ...block.top, minHeight: 100, exaggeration: 2, interval: 20 });
    const all = [...c.normal, ...c.index];
    expect(all.length).toBeGreaterThan(0);
    for (let i = 0; i < all.length; i += 6) {
      const [x0, y0, , x1, y1] = all.slice(i, i + 6);
      expect(x0).toBeCloseTo(x1, 4); // a contour on this ramp runs north–south
      expect(y0).toBeCloseTo(y1, 4);
      const level = y0 / 2 + 100; // undo exaggeration and offset
      expect(level / 20).toBeCloseTo(Math.round(level / 20), 4); // sits on a multiple of the interval
    }
  });

  it("puts every 5th level into the index set", () => {
    const { block } = ramp(40, 4, 10);
    const c = buildContours({ ...block.top, minHeight: 100, exaggeration: 1, interval: 10 });
    for (let i = 0; i < c.index.length; i += 6) {
      const level = c.index[i + 1] + 100;
      expect(Math.round(level / 10) % INDEX_EVERY).toBe(0);
    }
    for (let i = 0; i < c.normal.length; i += 6) {
      const level = c.normal[i + 1] + 100;
      expect(Math.round(level / 10) % INDEX_EVERY).not.toBe(0);
    }
    expect(c.index.length).toBeGreaterThan(0);
  });
});

describe("wind sock", () => {
  it("points downwind", () => {
    const from = (deg: number) => {
      const d = sockDirection(deg);
      return [Math.round(d.x * 1000) / 1000 + 0, Math.round(d.z * 1000) / 1000 + 0]; // + 0 turns −0 into 0
    };
    expect(from(0)).toEqual([0, 1]); // from north → blows south (+z)
    expect(from(270)).toEqual([1, 0]); // from west → blows east (+x)
    expect(from(90)).toEqual([-1, 0]);
    const sw = sockDirection(225); // from SW → toward NE: east (+x) and north (−z)
    expect(sw.x).toBeGreaterThan(0.7);
    expect(sw.z).toBeLessThan(-0.7);
  });

  it("hangs in calm air and flies level at full wind", () => {
    expect(sockDroop(0)).toBeCloseTo((CALM_DROOP_DEG * Math.PI) / 180);
    expect(sockDroop(FULL_LIFT_KMH / 2)).toBeCloseTo((CALM_DROOP_DEG / 2) * (Math.PI / 180));
    expect(sockDroop(FULL_LIFT_KMH)).toBe(0);
    expect(sockDroop(100)).toBe(0);
  });
});

describe("compass vectors", () => {
  it("north points up for a top-down view with north at the top", () => {
    // Top view: screen x = world x, screen y = world z (south down).
    const project = (p: Vec3): Vec2 => [p[0] * 10, p[2] * 10];
    const v = compassVectors(project, [0, 0, 0], 1)!;
    expect(v.n).toEqual([0, -1]);
    expect(v.e).toEqual([1, 0]);
    expect(v.s).toEqual([0, 1]);
  });

  it("rotates with the camera and flattens when the view is low", () => {
    // Camera looking from the east, low: north appears to the right, east comes toward the viewer (down, squashed).
    const project = (p: Vec3): Vec2 => [-p[2] * 10, p[0] * 3];
    const v = compassVectors(project, [0, 0, 0], 1)!;
    expect(v.n[0]).toBeCloseTo(1);
    expect(Math.hypot(...v.e)).toBeCloseTo(0.3);
  });

  it("returns null when everything projects onto one point", () => {
    expect(compassVectors(() => [5, 5], [0, 0, 0], 1)).toBeNull();
  });
});
