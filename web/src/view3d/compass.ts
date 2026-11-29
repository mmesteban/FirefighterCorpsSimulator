// Screen-corner compass gizmo for the 3D view. The rose is drawn through the projected cardinal
// directions, so it turns with the camera and flattens into an ellipse when the view is low.

export type Vec2 = [number, number];
export type Vec3 = [number, number, number];

/** World directions (x east, z south, y up). */
const DIRS: Record<"n" | "e" | "s" | "w", Vec3> = { n: [0, 0, -1], e: [1, 0, 0], s: [0, 0, 1], w: [-1, 0, 0] };

export interface CompassVectors {
  n: Vec2;
  e: Vec2;
  s: Vec2;
  w: Vec2;
}

/**
 * Screen-space vectors (pixels, y down) of the four cardinal directions at the orbit target,
 * normalised so the longest has length 1. Returns null when they project to (almost) nothing.
 */
export function compassVectors(project: (p: Vec3) => Vec2, target: Vec3, step: number): CompassVectors | null {
  const origin = project(target);
  const out = {} as CompassVectors;
  let longest = 0;
  for (const key of ["n", "e", "s", "w"] as const) {
    const d = DIRS[key];
    const q = project([target[0] + d[0] * step, target[1] + d[1] * step, target[2] + d[2] * step]);
    const v: Vec2 = [q[0] - origin[0], q[1] - origin[1]];
    out[key] = v;
    longest = Math.max(longest, Math.hypot(v[0], v[1]));
  }
  if (!(longest > 1e-6)) return null;
  for (const key of ["n", "e", "s", "w"] as const) out[key] = [out[key][0] / longest, out[key][1] / longest];
  return out;
}

const SIZE = 84;
const C = SIZE / 2;
const R = 26;
const SVG_NS = "http://www.w3.org/2000/svg";

/** Creates the gizmo element inside the container; returns an update function. */
export function createCompass(container: HTMLElement, onClick: () => void): { update: (v: CompassVectors | null) => void } {
  const svg = document.createElementNS(SVG_NS, "svg");
  svg.setAttribute("class", "compass-gizmo");
  svg.setAttribute("width", String(SIZE));
  svg.setAttribute("height", String(SIZE));
  svg.setAttribute("viewBox", `0 0 ${SIZE} ${SIZE}`);
  svg.setAttribute("role", "button");
  svg.setAttribute("aria-label", "Compass: north. Click for a top view with north up.");
  const title = document.createElementNS(SVG_NS, "title");
  title.textContent = "North. Click for a top view (north up).";
  svg.appendChild(title);

  const make = (tag: string, attrs: Record<string, string>) => {
    const el = document.createElementNS(SVG_NS, tag);
    for (const [k, v] of Object.entries(attrs)) el.setAttribute(k, v);
    svg.appendChild(el);
    return el;
  };
  const ring = make("polygon", { class: "ring" });
  const south = make("polygon", { class: "needle-s" });
  const north = make("polygon", { class: "needle-n" });
  const ticks = make("path", { class: "ticks" });
  const label = make("text", { class: "label", "text-anchor": "middle", "dominant-baseline": "central" });
  label.textContent = "N";

  svg.addEventListener("click", onClick);
  container.appendChild(svg);

  let last: CompassVectors | null = { n: [0, -1], e: [1, 0], s: [0, 1], w: [-1, 0] };
  const pt = (v: Vec2, r: number) => `${(C + v[0] * r).toFixed(1)},${(C + v[1] * r).toFixed(1)}`;

  const update = (v: CompassVectors | null) => {
    const vec = v ?? last!;
    last = vec;
    const ringPts: string[] = [];
    for (let i = 0; i < 32; i++) {
      const a = (i / 32) * Math.PI * 2;
      ringPts.push(pt([Math.cos(a) * vec.n[0] + Math.sin(a) * vec.e[0], Math.cos(a) * vec.n[1] + Math.sin(a) * vec.e[1]], R));
    }
    ring.setAttribute("points", ringPts.join(" "));

    // Needles: thin triangles from either side of the centre to the N / S tips.
    const len = Math.hypot(vec.n[0], vec.n[1]) || 1;
    const perp: Vec2 = [(-vec.n[1] / len) * 0.18, (vec.n[0] / len) * 0.18];
    const side = (s: number): Vec2 => [perp[0] * s, perp[1] * s];
    north.setAttribute("points", [pt(vec.n, R * 0.92), pt(side(1), R), pt(side(-1), R)].join(" "));
    south.setAttribute("points", [pt(vec.s, R * 0.92), pt(side(1), R), pt(side(-1), R)].join(" "));
    ticks.setAttribute("d", [vec.e, vec.w].map((d) => `M${pt(d, R * 0.78)} L${pt(d, R)}`).join(" "));

    const [lx, ly] = [C + vec.n[0] * (R + 9), C + vec.n[1] * (R + 9)];
    label.setAttribute("x", lx.toFixed(1));
    label.setAttribute("y", ly.toFixed(1));
  };
  update(null);
  return { update };
}
