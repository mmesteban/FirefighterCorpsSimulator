import { describe, expect, it } from "vitest";
import { compassVectors, type Vec2, type Vec3 } from "./compass";
import { FireState } from "../api";
import { buildContours, formatContourLevel, INDEX_EVERY, niceContourInterval, splitAroundGaps } from "./contours";
import { smokeDrift, smokeSources } from "./smoke";
import { ATLAS_COLUMNS, ATLAS_GLYPH_SCALE, ATLAS_TILE_PX, atlasLayout, atlasTile, atlasTileUv } from "./glyphAtlas";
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

describe("contour labels", () => {
  const labelled = (interval: number) => {
    const { block } = ramp(60, 30, 10); // 100–690 m, rising eastward, 600 m × 300 m
    return buildContours({ ...block.top, minHeight: 100, exaggeration: 2, interval, labels: { spacing: 150, textHeight: 8 } });
  };

  it("labels index levels with whole metres and the unit", () => {
    const c = labelled(20);
    expect(c.labels.length).toBeGreaterThan(0);
    for (const l of c.labels) {
      expect(l.level % (20 * INDEX_EVERY)).toBe(0);
      expect(l.text).toBe(`${l.level} m`);
      expect(l.y).toBeCloseTo((l.level - 100) * 2, 4); // sits on its line
    }
    expect(formatContourLevel(1250.0000001)).toBe("1250 m");
  });

  it("reads along the line with its top facing uphill", () => {
    for (const l of labelled(20).labels) {
      // North–south contours on an east-facing slope: uphill is +x, text runs along z.
      expect(l.ux).toBeCloseTo(1, 4);
      expect(Math.abs(l.tz)).toBeCloseTo(1, 4);
      expect(l.slope).toBeCloseTo(1, 4); // 10 m per 10 m cell
    }
  });

  it("breaks the line under each label", () => {
    const c = labelled(20);
    const segs = c.index;
    for (const l of c.labels) {
      for (let i = 0; i < segs.length; i += 6) {
        if (Math.abs(segs[i + 1] - l.y) > 1e-3) continue; // other level
        // Distance from the label centre to the segment (both on the same straight line here).
        const z0 = segs[i + 2], z1 = segs[i + 5];
        const lo = Math.min(z0, z1), hi = Math.max(z0, z1);
        const gap = l.z < lo ? lo - l.z : l.z > hi ? l.z - hi : 0;
        if (Math.abs(segs[i] - l.x) < 1e-3) expect(gap).toBeGreaterThanOrEqual(l.length / 2 - 1e-3);
      }
    }
  });

  it("labels every level when the relief has no index level", () => {
    const { block } = ramp(60, 30, 0.15); // 100–108.85 m: with a 2 m interval no level is a multiple of 10
    const c = buildContours({ ...block.top, minHeight: 100, exaggeration: 1, interval: 2, labels: { spacing: 150, textHeight: 8 } });
    expect(new Set(c.labels.map((l) => l.level))).toEqual(new Set([102, 104, 106, 108]));
  });

  it("chains a level into one polyline per contour", () => {
    const { block } = ramp(20, 10, 10);
    const lines = buildContours({ ...block.top, minHeight: 100, exaggeration: 1, interval: 50, labels: { spacing: 1000, textHeight: 1 } });
    const raw = buildContours({ ...block.top, minHeight: 100, exaggeration: 1, interval: 50 });
    // With labels the polyline is only cut at the labels, so total length is the raw length minus the gaps.
    const length = (s: Float32Array) => {
      let t = 0;
      for (let i = 0; i < s.length; i += 6) t += Math.hypot(s[i + 3] - s[i], s[i + 5] - s[i + 2]);
      return t;
    };
    const all = (c: typeof raw) => length(c.normal) + length(c.index);
    const gaps = lines.labels.reduce((t, l) => t + l.length, 0);
    expect(all(lines)).toBeCloseTo(all(raw) - gaps, 2);
  });
});

describe("splitAroundGaps", () => {
  it("removes the arc-length intervals", () => {
    const parts = splitAroundGaps([0, 0, 10, 0, 20, 0], [[5, 12]]);
    expect(parts).toEqual([[0, 0, 5, 0], [12, 0, 20, 0]]);
  });
});

describe("smoke", () => {
  it("rises from burning cells only", () => {
    const states = [FireState.Unburned, FireState.Burning, FireState.Heating, FireState.Burning, FireState.Burned, FireState.Cooling];
    expect(smokeSources(states)).toEqual([1, 3]);
  });

  it("subsamples large fronts evenly", () => {
    const states = new Array(1000).fill(FireState.Burning);
    const s = smokeSources(states, 100);
    expect(s.length).toBe(100);
    expect(s[0]).toBe(0);
    expect(s[50]).toBe(500);
  });

  it("drifts more with wind, capped", () => {
    expect(smokeDrift(0, 1000)).toBe(0);
    expect(smokeDrift(30, 1000)).toBeGreaterThan(smokeDrift(10, 1000));
    expect(smokeDrift(200, 1000)).toBe(smokeDrift(60, 1000));
  });
});

describe("glyph atlas layout", () => {
  it("lays glyphs out row by row in square tiles", () => {
    const l = atlasLayout(35);
    expect([l.columns, l.rows, l.width, l.height]).toEqual([ATLAS_COLUMNS, 3, ATLAS_COLUMNS * ATLAS_TILE_PX, 3 * ATLAS_TILE_PX]);
    expect(atlasTile(l, 0)).toEqual({ column: 0, row: 0 });
    expect(atlasTile(l, 17)).toEqual({ column: 1, row: 1 });
    expect(atlasTileUv(l, 17)).toEqual({ u: 1 / 16, v: 1 / 3, du: 1 / 16, dv: 1 / 3 });
  });

  it("always has at least one row and leaves padding around glyphs", () => {
    expect(atlasLayout(0).rows).toBe(1);
    expect(ATLAS_GLYPH_SCALE).toBeLessThan(1);
  });
});
