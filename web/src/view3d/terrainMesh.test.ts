import { describe, expect, it } from "vitest";
import { baseDepthFor, buildBlock, cornerHeights, decimationStep, sampleCorners, uvToCell, type BlockInput } from "./terrainMesh";

function input(width: number, height: number, heightAt: (x: number, y: number) => number, extra: Partial<BlockInput> = {}): BlockInput {
  const heights = new Float32Array(width * height);
  for (let y = 0; y < height; y++) for (let x = 0; x < width; x++) heights[y * width + x] = heightAt(x, y);
  let min = Infinity, max = -Infinity;
  for (const h of heights) { min = Math.min(min, h); max = Math.max(max, h); }
  return { width, height, cellSize: 30, heights, minHeight: min, maxHeight: max, exaggeration: 1, ...extra };
}

describe("cornerHeights", () => {
  it("averages the cells touching each corner", () => {
    // 2x2 cells: [10, 20; 30, 40]
    const c = cornerHeights(2, 2, [10, 20, 30, 40]);
    expect(c.length).toBe(9);
    expect(c[0]).toBe(10); // NW corner: one cell
    expect(c[1]).toBe(15); // top middle: 10, 20
    expect(c[4]).toBe(25); // centre: all four
    expect(c[8]).toBe(40); // SE corner
  });
});

describe("decimation", () => {
  it("keeps every corner up to 512 segments and caps larger grids", () => {
    expect(decimationStep(200, 150)).toBe(1);
    expect(decimationStep(512, 10)).toBe(1);
    expect(decimationStep(513, 10)).toBe(2);
    expect(decimationStep(1000, 1000)).toBe(2);
    expect(sampleCorners(5, 2)).toEqual([0, 2, 4, 5]);
    expect(sampleCorners(4, 2)).toEqual([0, 2, 4]);
  });

  it("builds the expected vertex counts", () => {
    const small = buildBlock(input(200, 150, () => 0));
    expect(small.top.columns).toBe(201);
    expect(small.top.rows).toBe(151);
    expect(small.top.positions.length).toBe(201 * 151 * 3);
    expect(small.top.indices.length).toBe(200 * 150 * 6);

    const big = buildBlock(input(1000, 1000, (x, y) => x + y));
    expect(big.top.step).toBe(2);
    expect(big.top.columns).toBe(501);
    expect(big.top.positions.length / 3).toBeLessThan(263_000);
  });
});

describe("buildBlock", () => {
  const block = buildBlock(input(4, 3, (x) => 100 + 10 * x, { exaggeration: 2 }));

  it("spans the grid extent with uv = corner / size", () => {
    expect(block.size).toMatchObject({ x: 120, z: 90 });
    const p = block.top.positions, uv = block.top.uvs;
    const last = block.top.columns * block.top.rows - 1;
    expect([p[last * 3], p[last * 3 + 2]]).toEqual([120, 90]); // SE corner
    expect([uv[last * 2], uv[last * 2 + 1]]).toEqual([1, 1]);
    expect([uv[0], uv[1]]).toEqual([0, 0]); // NW corner
  });

  it("applies exaggeration relative to the lowest cell", () => {
    // East edge corners average cells 100+30 → (130 - 100) * 2 = 60.
    expect(block.size.top).toBeCloseTo(60);
    expect(block.top.positions[1]).toBeCloseTo(0); // NW corner sits on the lowest cell
  });

  it("top triangles face up", () => {
    const { positions: p, indices } = block.top;
    for (let t = 0; t < indices.length; t += 3) {
      const [a, b, c] = [indices[t], indices[t + 1], indices[t + 2]].map((i) => [p[i * 3], p[i * 3 + 1], p[i * 3 + 2]]);
      const u = [b[0] - a[0], b[1] - a[1], b[2] - a[2]];
      const v = [c[0] - a[0], c[1] - a[1], c[2] - a[2]];
      const ny = u[2] * v[0] - u[0] * v[2];
      expect(ny).toBeGreaterThan(0);
    }
  });

  it("walls run from the surface profile down to the base and face outward", () => {
    const { positions: p, indices } = block.sides;
    let minY = Infinity;
    for (let i = 1; i < p.length; i += 3) minY = Math.min(minY, p[i]);
    expect(minY).toBeCloseTo(-block.baseDepth);

    const cx = block.size.x / 2, cz = block.size.z / 2;
    for (let t = 0; t < indices.length; t += 3) {
      const [a, b, c] = [indices[t], indices[t + 1], indices[t + 2]].map((i) => [p[i * 3], p[i * 3 + 1], p[i * 3 + 2]]);
      const u = [b[0] - a[0], b[1] - a[1], b[2] - a[2]];
      const v = [c[0] - a[0], c[1] - a[1], c[2] - a[2]];
      const n = [u[1] * v[2] - u[2] * v[1], u[2] * v[0] - u[0] * v[2], u[0] * v[1] - u[1] * v[0]];
      const centroid = [(a[0] + b[0] + c[0]) / 3, (a[1] + b[1] + c[1]) / 3, (a[2] + b[2] + c[2]) / 3];
      if (Math.abs(n[1]) > Math.abs(n[0]) + Math.abs(n[2])) {
        expect(n[1]).toBeLessThan(0); // base faces down
      } else {
        const outward = n[0] * (centroid[0] - cx) + n[2] * (centroid[2] - cz);
        expect(outward).toBeGreaterThan(0);
      }
    }
  });

  it("puts every wall vertex either on the surface profile or on the base", () => {
    const { positions: p } = block.sides;
    for (let v = 0; v < p.length / 3; v++) {
      const [x, y, z] = [p[v * 3], p[v * 3 + 1], p[v * 3 + 2]];
      if (Math.abs(y + block.baseDepth) < 1e-6) continue; // base
      // Surface vertex: x = 100 + 10·cellX heights → (corner height − 100) · 2, corners average neighbours.
      const onEdge = x === 0 || z === 0 || Math.abs(x - block.size.x) < 1e-6 || Math.abs(z - block.size.z) < 1e-6;
      expect(onEdge).toBe(true);
      expect(y).toBeGreaterThanOrEqual(0);
      expect(y).toBeLessThanOrEqual(block.size.top + 1e-6);
    }
  });

  it("exposes the sampled terrain heights in metres", () => {
    expect(block.top.heights.length).toBe(block.top.columns * block.top.rows);
    expect(block.top.heights[0]).toBeCloseTo(100);
  });

  it("base depth scales with extent and relief", () => {
    expect(baseDepthFor(1000, 500, 0)).toBe(80);
    expect(baseDepthFor(1000, 500, 1000)).toBe(250);
  });
});

describe("uvToCell", () => {
  it("maps texture coordinates to cells and clamps the far edges", () => {
    expect(uvToCell(0, 0, 200, 150)).toEqual({ x: 0, y: 0 });
    expect(uvToCell(0.5, 0.5, 200, 150)).toEqual({ x: 100, y: 75 });
    expect(uvToCell(0.999, 0.999, 200, 150)).toEqual({ x: 199, y: 149 });
    expect(uvToCell(1, 1, 200, 150)).toEqual({ x: 199, y: 149 });
  });
});
