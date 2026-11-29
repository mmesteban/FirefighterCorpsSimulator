import type maplibregl from "maplibre-gl";
import { ASCII_CELL_BYTES } from "./asciiCells";
import { gridScreenMapper, visibleCellRange, type ScreenQuad } from "./asciiOverlayGeometry";
import type { Quad } from "./geo";

/**
 * Below this on-screen cell size (CSS px) the overlay draws no text and the map shows the ASCII
 * pixel preview instead. Text cost grows with the visible cell count (~32k cells on a 1080p screen
 * at 8 px), so this keeps zoomed-out views fast.
 */
export const ASCII_TEXT_MIN_CELL_PX = 8;

const FONT_FAMILY = `ui-monospace, Consolas, "Courier New", monospace`;

export interface AsciiOverlayData {
  /** Grid corners as [lng, lat], gridQuad order. */
  quad: Quad;
  width: number;
  height: number;
  /** Encoded ASCII table (asciiCells.ts). */
  cells: Uint8Array;
  /** Characters by glyph index. */
  chars: readonly string[];
}

/**
 * 2D ASCII mode: a transparent canvas above the MapLibre canvas that draws each visible cell's
 * character with fillText at the cell's on-screen size, so text is sharp at any zoom. It draws in
 * the map's own "render" event (in step with panning, at most once per frame); data changes call
 * map.triggerRepaint(). Clicks pass through (pointer-events: none).
 */
export class AsciiOverlay {
  readonly canvas: HTMLCanvasElement;
  private readonly ctx: CanvasRenderingContext2D;
  private data: AsciiOverlayData | null = null;
  private enabled = false;
  private showingText = false;
  /** Reused colour buckets (packed colour → cell indices). */
  private readonly buckets = new Map<number, number[]>();

  /** `onTextChange(true)` when text starts being drawn (hide the preview layer), false when it stops. */
  constructor(private readonly map: maplibregl.Map, private readonly onTextChange: (showingText: boolean) => void) {
    this.canvas = document.createElement("canvas");
    this.canvas.className = "ascii-overlay";
    this.canvas.hidden = true;
    this.ctx = this.canvas.getContext("2d")!;
    // Above the map canvas, below the controls.
    map.getCanvasContainer().after(this.canvas);
    map.on("render", () => this.draw());
    map.on("resize", () => this.map.triggerRepaint());
  }

  /** True while text is drawn (cells at least ASCII_TEXT_MIN_CELL_PX on screen). */
  get textVisible(): boolean {
    return this.showingText;
  }

  setData(data: AsciiOverlayData | null): void {
    this.data = data;
    this.map.triggerRepaint();
  }

  /** ASCII mode on, Map tab active and a grid present. */
  setEnabled(enabled: boolean): void {
    if (enabled === this.enabled) return;
    this.enabled = enabled;
    this.canvas.hidden = !enabled;
    this.map.triggerRepaint();
  }

  setOpacity(opacity: number): void {
    this.canvas.style.opacity = String(opacity);
  }

  private setShowingText(showing: boolean): void {
    if (showing === this.showingText) return;
    this.showingText = showing;
    this.onTextChange(showing);
  }

  private draw(): void {
    const container = this.map.getContainer();
    const cssW = container.clientWidth;
    const cssH = container.clientHeight;
    const dpr = window.devicePixelRatio || 1;
    const pxW = Math.round(cssW * dpr);
    const pxH = Math.round(cssH * dpr);
    if (this.canvas.width !== pxW || this.canvas.height !== pxH) {
      this.canvas.width = pxW;
      this.canvas.height = pxH;
    }
    const ctx = this.ctx;
    ctx.setTransform(1, 0, 0, 1, 0, 0);
    ctx.clearRect(0, 0, pxW, pxH);

    const data = this.data;
    if (!this.enabled || !data || cssW === 0 || cssH === 0) return this.setShowingText(false);

    const quad = data.quad.map((p) => {
      const s = this.map.project(p as [number, number]);
      return [s.x, s.y];
    }) as ScreenQuad;
    const mapper = gridScreenMapper(quad, data.width, data.height);
    const cellPx = Math.min(mapper.cellWidth, mapper.cellHeight);
    const text = cellPx >= ASCII_TEXT_MIN_CELL_PX;
    this.setShowingText(text);
    if (!text) return;

    const range = visibleCellRange(mapper, cssW, cssH, data.width, data.height);
    if (!range) return;
    ctx.setTransform(dpr, 0, 0, dpr, 0, 0);

    // Black background over the visible part of the grid, in one fill.
    const corners = [mapper.at(range.x0, range.y0), mapper.at(range.x1 + 1, range.y0), mapper.at(range.x1 + 1, range.y1 + 1), mapper.at(range.x0, range.y1 + 1)];
    ctx.fillStyle = "#000";
    ctx.beginPath();
    ctx.moveTo(corners[0][0], corners[0][1]);
    for (let k = 1; k < 4; k++) ctx.lineTo(corners[k][0], corners[k][1]);
    ctx.closePath();
    ctx.fill();

    // Group visible cells by colour so fillStyle is set once per colour.
    const { cells, chars, width } = data;
    for (const list of this.buckets.values()) list.length = 0;
    for (let y = range.y0; y <= range.y1; y++) {
      for (let x = range.x0; x <= range.x1; x++) {
        const i = y * width + x;
        const p = i * ASCII_CELL_BYTES;
        if (chars[cells[p + 3]] === " ") continue;
        const color = (cells[p] << 16) | (cells[p + 1] << 8) | cells[p + 2];
        let list = this.buckets.get(color);
        if (!list) this.buckets.set(color, (list = []));
        list.push(i);
      }
    }

    ctx.font = `bold ${Math.max(1, cellPx * 0.9).toFixed(1)}px ${FONT_FAMILY}`;
    ctx.textAlign = "center";
    ctx.textBaseline = "middle";
    const w = mapper.cellWidth;
    const h = mapper.cellHeight;
    for (const [color, list] of this.buckets) {
      if (list.length === 0) continue;
      ctx.fillStyle = `#${color.toString(16).padStart(6, "0")}`;
      for (const i of list) {
        const x = i % width;
        const y = (i - x) / width;
        const [cx, cy] = mapper.at(x + 0.5, y + 0.5);
        const ch = chars[cells[i * ASCII_CELL_BYTES + 3]];
        if (ch === "█") ctx.fillRect(cx - w / 2, cy - h / 2, w + 0.5, h + 0.5); // solid block, no font gaps
        else ctx.fillText(ch, cx, cy + cellPx * 0.04);
      }
    }
    // Drop buckets of colours that are gone, so the map does not grow without bound.
    if (this.buckets.size > 512) for (const [color, list] of this.buckets) if (list.length === 0) this.buckets.delete(color);
  }
}
