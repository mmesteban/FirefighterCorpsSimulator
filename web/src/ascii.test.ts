import { describe, expect, it } from "vitest";
import { FireState } from "./api";
import {
  asciiChar,
  asciiColor,
  asciiHeatColor,
  asciiTileSize,
  bandDigit,
  heightChar,
  HEIGHT_CHARS,
  NO_DATA_CHAR,
  NO_DATA_COLOR,
  type AsciiCellInput,
} from "./ascii";

const cell = (over: Partial<AsciiCellInput> = {}): AsciiCellInput => ({
  state: FireState.Unburned,
  heat: 0,
  moisture: 0.15,
  height: 150,
  minHeight: 100,
  maxHeight: 200,
  fuelSymbol: ",",
  fuelColor: 0x55aa33,
  ...over,
});

describe("heat colour (ConsoleRenderer.GetHeatmapColor)", () => {
  it("hits the stops and interpolates between them", () => {
    expect(asciiHeatColor(0)).toBe(0x008000);
    expect(asciiHeatColor(100)).toBe(0xff0000);
    expect(asciiHeatColor(10)).toBe(0x00bf00); // halfway 128 → 255, truncated
    expect(asciiHeatColor(-5)).toBe(0x008000);
    expect(asciiHeatColor(1000)).toBe(0xffffff);
  });
});

describe("characters", () => {
  it("vegetation: fuel symbol until the fire arrives, then the console fire letters", () => {
    expect(asciiChar("vegetation", cell())).toBe(",");
    expect(asciiColor("vegetation", cell())).toBe(0x55aa33);
    const letters = [FireState.Heating, FireState.Burning, FireState.Burned, FireState.Cooling].map((state) =>
      asciiChar("vegetation", cell({ state })),
    );
    expect(letters).toEqual(["H", "F", "x", "c"]);
    expect(asciiColor("vegetation", cell({ state: FireState.Burning, heat: 100 }))).toBe(0xff0000);
  });

  it("elevation: tenths of the range, sparse to dense", () => {
    expect(heightChar(100, 100, 200)).toBe(HEIGHT_CHARS[0]);
    expect(heightChar(109.9, 100, 200)).toBe(HEIGHT_CHARS[0]);
    expect(heightChar(110, 100, 200)).toBe(HEIGHT_CHARS[1]);
    expect(heightChar(195, 100, 200)).toBe(HEIGHT_CHARS[9]);
    expect(heightChar(200, 100, 200)).toBe("█");
    expect(asciiColor("height", cell({ heat: 100 }))).toBe(0xff0000); // fire shows through the colour
  });

  it("moisture and heat: digits 0–9, clamped", () => {
    expect(asciiChar("moisture", cell({ moisture: 0.15 }))).toBe("1");
    expect(asciiChar("moisture", cell({ moisture: 1.4 }))).toBe("9");
    expect(asciiChar("heat", cell({ heat: 45 }))).toBe("2");
    expect(asciiChar("heat", cell({ heat: 500 }))).toBe("9");
    expect(bandDigit(-3, 20)).toBe("0");
  });

  it("moisture before a simulation shows no-data", () => {
    expect(asciiChar("moisture", cell({ moisture: null }))).toBe(NO_DATA_CHAR);
    expect(asciiColor("moisture", cell({ moisture: null }))).toBe(NO_DATA_COLOR);
  });
});

describe("tile size", () => {
  it("fits in 4096 px, between 4 and 16 px per character", () => {
    expect(asciiTileSize(50, 40)).toBe(16);
    expect(asciiTileSize(300, 100)).toBe(13);
    expect(asciiTileSize(1000, 1000)).toBe(4);
    expect(asciiTileSize(1000, 10) * 1000).toBeLessThanOrEqual(4096);
  });
});
