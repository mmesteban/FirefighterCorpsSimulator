// Glyph atlas for the 3D ASCII shader: every character of the GlyphTable drawn once, white on
// black, in a grid of square tiles. The layout is pure (tested); drawing needs a DOM canvas.

/** Tiles per atlas row. */
export const ATLAS_COLUMNS = 16;
/** Pixels per glyph tile (mipmapped down for distant text). */
export const ATLAS_TILE_PX = 64;
/** Glyph size as a fraction of the tile; the rest is padding, so mip levels do not bleed between glyphs. */
export const ATLAS_GLYPH_SCALE = 0.78;
/** Characters drawn by the shader without the atlas: a solid block (█) and nothing ( ). */
export const SHADER_BLOCK_CHAR = "█";

export interface AtlasLayout {
  columns: number;
  rows: number;
  tilePx: number;
  /** Atlas size in pixels. */
  width: number;
  height: number;
}

export function atlasLayout(count: number, columns = ATLAS_COLUMNS, tilePx = ATLAS_TILE_PX): AtlasLayout {
  const rows = Math.max(1, Math.ceil(count / columns));
  return { columns, rows, tilePx, width: columns * tilePx, height: rows * tilePx };
}

/** Tile of glyph `index`: column and row in the atlas (row 0 at the top, v = 0 with flipY off). */
export function atlasTile(layout: AtlasLayout, index: number): { column: number; row: number } {
  return { column: index % layout.columns, row: Math.floor(index / layout.columns) };
}

/** Texture coordinates of the tile's top-left corner and its size, as fractions of the atlas. */
export function atlasTileUv(layout: AtlasLayout, index: number): { u: number; v: number; du: number; dv: number } {
  const { column, row } = atlasTile(layout, index);
  return { u: column / layout.columns, v: row / layout.rows, du: 1 / layout.columns, dv: 1 / layout.rows };
}

/** Draws the atlas: white glyphs on black (coverage in the red channel), centred in their tiles. */
export function drawGlyphAtlas(chars: readonly string[]): { canvas: HTMLCanvasElement; layout: AtlasLayout } {
  const layout = atlasLayout(chars.length);
  const canvas = document.createElement("canvas");
  canvas.width = layout.width;
  canvas.height = layout.height;
  const ctx = canvas.getContext("2d")!;
  ctx.fillStyle = "#000";
  ctx.fillRect(0, 0, canvas.width, canvas.height);
  const t = layout.tilePx;
  ctx.fillStyle = "#fff";
  ctx.font = `bold ${Math.round(t * ATLAS_GLYPH_SCALE)}px ui-monospace, Consolas, "Courier New", monospace`;
  ctx.textAlign = "center";
  ctx.textBaseline = "middle";
  chars.forEach((ch, i) => {
    if (ch === SHADER_BLOCK_CHAR || ch.trim() === "") return;
    const { column, row } = atlasTile(layout, i);
    ctx.fillText(ch, column * t + t / 2, row * t + t / 2 + t * 0.04);
  });
  return { canvas, layout };
}
