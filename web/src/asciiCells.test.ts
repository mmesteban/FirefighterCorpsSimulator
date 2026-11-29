import { describe, expect, it } from "vitest";
import { FireState } from "./api";
import { HEIGHT_CHARS, IGNITION_CHAR, NO_DATA_CHAR } from "./ascii";
import { ASCII_CELL_BYTES, buildGlyphTable, cellColor, cellGlyph, encodeAsciiCells, type AsciiEncodeInput } from "./asciiCells";

const fuelSymbols = [",", "%", "T", "#", "w"];

describe("glyph table", () => {
  it("holds every character ascii.ts produces plus the fuel symbols, once each", () => {
    const t = buildGlyphTable(fuelSymbols);
    const needed = [...fuelSymbols, "H", "F", "x", "c", ".", IGNITION_CHAR, NO_DATA_CHAR, ...HEIGHT_CHARS, ..."0123456789"];
    for (const ch of needed) expect(t.chars[t.indexOf(ch)]).toBe(ch);
    expect(new Set(t.chars).size).toBe(t.chars.length);
    expect(t.chars.length).toBeLessThanOrEqual(256);
  });

  it("maps unknown characters to ?", () => {
    const t = buildGlyphTable([]);
    expect(t.chars[t.indexOf("Ω")]).toBe("?");
  });

  it("keeps base indices stable whatever the fuels", () => {
    const a = buildGlyphTable(fuelSymbols);
    const b = buildGlyphTable(["@"]);
    expect(a.indexOf("F")).toBe(b.indexOf("F"));
    expect(a.indexOf("9")).toBe(b.indexOf("9"));
  });
});

describe("encodeAsciiCells", () => {
  // 3 × 1 grid: grass, rock, grass.
  const glyphs = buildGlyphTable(fuelSymbols);
  const base: AsciiEncodeInput = {
    grid: { width: 3, height: 1, fuel: [0, 3, 0], heights: [100, 150, 200], minHeight: 100, maxHeight: 200 },
    frame: null,
    layer: "vegetation",
    ignitions: new Set(),
    fuelSymbols,
    fuelColors: [0x55aa33, 0x808080, 0x55aa33, 0x808080, 0x3366ff],
    glyphs,
  };
  const ch = (cells: Uint8Array, i: number) => glyphs.chars[cellGlyph(cells, i)];

  it("packs colour and glyph index, 4 bytes per cell", () => {
    const cells = encodeAsciiCells(base);
    expect(cells.length).toBe(3 * ASCII_CELL_BYTES);
    expect([ch(cells, 0), ch(cells, 1)]).toEqual([",", "#"]);
    expect(cellColor(cells, 0)).toBe(0x55aa33);
    expect([...cells.slice(0, 4)]).toEqual([0x55, 0xaa, 0x33, glyphs.indexOf(",")]);
  });

  it("shows fire letters in the heat colour and ignitions as white *", () => {
    const frame = { states: [FireState.Burning, FireState.Unburned, FireState.Unburned], heat: [100, 0, 0], moisture: [0.1, 0.1, 0.1] };
    const cells = encodeAsciiCells({ ...base, frame, ignitions: new Set([2]) });
    expect(ch(cells, 0)).toBe("F");
    expect(cellColor(cells, 0)).toBe(0xff0000);
    expect(ch(cells, 2)).toBe(IGNITION_CHAR);
    expect(cellColor(cells, 2)).toBe(0xffffff);
  });

  it("follows the layer (elevation deciles, moisture no-data)", () => {
    const elevation = encodeAsciiCells({ ...base, layer: "height" });
    expect([ch(elevation, 0), ch(elevation, 2)]).toEqual([HEIGHT_CHARS[0], HEIGHT_CHARS[9]]);
    const moisture = encodeAsciiCells({ ...base, layer: "moisture" });
    expect(ch(moisture, 1)).toBe(NO_DATA_CHAR);
  });

  it("reuses the output buffer when the size matches", () => {
    const out = new Uint8Array(3 * ASCII_CELL_BYTES);
    expect(encodeAsciiCells(base, out)).toBe(out);
    expect(encodeAsciiCells(base, new Uint8Array(4))).not.toHaveLength(4);
  });
});
