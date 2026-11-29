import * as THREE from "three";
import { FireState } from "../api";
import { sockDirection } from "./windsock";

// Smoke over the fire fronts in the 3D view: a pool of soft round particles that rise from
// burning cells, drift downwind, grow and fade. World frame: x = east, z = south, y = up.

/**
 * Most cells that emit smoke at once; larger fronts are subsampled evenly. Few sources, each
 * emitting a steady stream of small faint particles, give thin wisps instead of a dense blanket.
 */
export const MAX_SMOKE_SOURCES = 275;
const POOL_SIZE = 3000;
/** Particle lifetime in seconds. */
const LIFETIME = 6;
/** Wind speed (km/h) at which the plume leans as far as SMOKE_DRIFT. */
const FULL_DRIFT_KMH = 30;

/** Indices of burning cells, evenly subsampled down to at most `maxSources`. */
export function smokeSources(states: ArrayLike<number>, maxSources = MAX_SMOKE_SOURCES): number[] {
  const burning: number[] = [];
  for (let i = 0; i < states.length; i++) if (states[i] === FireState.Burning) burning.push(i);
  if (burning.length <= maxSources) return burning;
  const out: number[] = [];
  const step = burning.length / maxSources;
  for (let k = 0; k < maxSources; k++) out.push(burning[Math.floor(k * step)]);
  return out;
}

/**
 * Horizontal drift speed (world units per second) for a block of size `scale`: grows with wind
 * speed and is capped at FULL_DRIFT_KMH × 2, so a gale does not blow the plume off the block.
 */
export function smokeDrift(windSpeedKmh: number, scale: number): number {
  const w = Math.min(2, Math.max(0, windSpeedKmh / FULL_DRIFT_KMH));
  return (w * 0.15 * scale) / LIFETIME;
}

const VERTEX = /* glsl */ `
  attribute float aSize;
  attribute float aAge;
  uniform float uViewportHeight;
  varying float vAge;
  void main() {
    vec4 mv = modelViewMatrix * vec4(position, 1.0);
    gl_Position = projectionMatrix * mv;
    // World-size points for both cameras: perspective divides by depth, orthographic does not.
    float depth = projectionMatrix[3][3] == 0.0 ? -mv.z : 1.0;
    gl_PointSize = aSize * projectionMatrix[1][1] * uViewportHeight * 0.5 / depth;
    vAge = aAge;
  }
`;

const FRAGMENT = /* glsl */ `
  varying float vAge;
  void main() {
    if (vAge < 0.0 || vAge >= 1.0) discard;
    float d = length(gl_PointCoord - 0.5) * 2.0;
    if (d >= 1.0) discard;
    // Fade in quickly, fade out over the rest of the life; faint, with a soft edge.
    float edge = mix(1.0 - d * d, (1.0 - d) * (1.0 - d), 0.5);
    float alpha = 0.36 * min(1.0, vAge / 0.1) * (1.0 - vAge) * edge;
    vec3 dark = vec3(0.24, 0.22, 0.21);
    vec3 light = vec3(0.72, 0.72, 0.73);
    gl_FragColor = vec4(mix(dark, light, smoothstep(0.0, 0.7, vAge)), alpha);
  }
`;

export interface Smoke {
  points: THREE.Points;
  /** Surface points (x, y, z per source, in the block's frame) where smoke rises. */
  setSources(positions: Float32Array): void;
  setWind(windFromDegrees: number, windSpeedKmh: number): void;
  setViewportHeight(pixels: number): void;
  /** Advances the particles by dt seconds. Returns true while anything is (or will be) visible. */
  update(dt: number): boolean;
  dispose(): void;
}

/** `scale` is the block's horizontal size; rise, drift and particle size are proportional to it. */
export function createSmoke(scale: number): Smoke {
  const pos = new Float32Array(POOL_SIZE * 3);
  const vel = new Float32Array(POOL_SIZE * 3);
  const size = new Float32Array(POOL_SIZE);
  const age = new Float32Array(POOL_SIZE).fill(-1); // −1 = free; otherwise 0–1 of the lifetime
  const phase = new Float32Array(POOL_SIZE); // per-particle sway phase, so strands curl
  let sources = new Float32Array(0);
  let wind = { x: 0, z: 0, drift: 0 };
  let alive = 0;
  let next = 0;
  let spawnDebt = 0;

  const geometry = new THREE.BufferGeometry();
  const posAttr = new THREE.BufferAttribute(pos, 3).setUsage(THREE.DynamicDrawUsage);
  const sizeAttr = new THREE.BufferAttribute(size, 1).setUsage(THREE.DynamicDrawUsage);
  const ageAttr = new THREE.BufferAttribute(age, 1).setUsage(THREE.DynamicDrawUsage);
  geometry.setAttribute("position", posAttr);
  geometry.setAttribute("aSize", sizeAttr);
  geometry.setAttribute("aAge", ageAttr);

  const material = new THREE.ShaderMaterial({
    vertexShader: VERTEX,
    fragmentShader: FRAGMENT,
    uniforms: { uViewportHeight: { value: 800 } },
    transparent: true,
    depthWrite: false,
  });
  const points = new THREE.Points(geometry, material);
  points.frustumCulled = false; // positions change every frame
  points.renderOrder = 10; // after the opaque terrain

  const rise = (0.12 * scale) / LIFETIME;
  const startSize = 0.0085 * scale;
  const endSize = 0.034 * scale;
  const sway = rise * 0.35;
  /** Particles per second per source (a steady stream reads as a strand), limited by the pool. */
  const emitRate = () => Math.min(3 * (sources.length / 3), POOL_SIZE / LIFETIME);

  function spawn() {
    const s = Math.floor(Math.random() * (sources.length / 3)) * 3;
    const p = next;
    next = (next + 1) % POOL_SIZE;
    if (age[p] < 0) alive++;
    // Little spread at the source and in speed, so particles from one cell line up into a strand.
    const jitter = startSize * 0.3;
    pos[p * 3] = sources[s] + (Math.random() - 0.5) * jitter;
    pos[p * 3 + 1] = sources[s + 1] + startSize * 0.3;
    pos[p * 3 + 2] = sources[s + 2] + (Math.random() - 0.5) * jitter;
    vel[p * 3] = (Math.random() - 0.5) * rise * 0.06;
    vel[p * 3 + 1] = rise * (0.85 + Math.random() * 0.3);
    vel[p * 3 + 2] = (Math.random() - 0.5) * rise * 0.06;
    // Same phase for a source's stream (by source index) plus a little noise: the strand sways as a whole.
    phase[p] = s * 2.399 + Math.random() * 0.4;
    age[p] = 0;
    size[p] = startSize;
  }

  return {
    points,
    setSources(positions) {
      sources = positions;
    },
    setWind(windFromDegrees, windSpeedKmh) {
      const d = sockDirection(windFromDegrees);
      wind = { x: d.x, z: d.z, drift: smokeDrift(windSpeedKmh, scale) };
    },
    setViewportHeight(pixels) {
      material.uniforms.uViewportHeight.value = pixels;
    },
    update(dt) {
      if (sources.length > 0) {
        spawnDebt += emitRate() * dt;
        while (spawnDebt >= 1) {
          spawn();
          spawnDebt--;
        }
      } else spawnDebt = 0;

      if (alive > 0) {
        const da = dt / LIFETIME;
        for (let p = 0; p < POOL_SIZE; p++) {
          if (age[p] < 0) continue;
          const a = age[p] + da;
          if (a >= 1) {
            age[p] = -1;
            alive--;
            continue;
          }
          age[p] = a;
          // Plumes lean more as they rise (wind is stronger above the surface).
          const lean = wind.drift * (0.3 + 1.4 * a);
          // Gentle sideways curl that grows with height.
          const curl = Math.sin(a * 9 + phase[p]) * sway * a;
          pos[p * 3] += (vel[p * 3] + wind.x * lean + curl) * dt;
          pos[p * 3 + 1] += vel[p * 3 + 1] * (1 - 0.5 * a) * dt;
          pos[p * 3 + 2] += (vel[p * 3 + 2] + wind.z * lean + Math.cos(a * 7 + phase[p]) * sway * a) * dt;
          size[p] = startSize + (endSize - startSize) * Math.sqrt(a);
        }
        posAttr.needsUpdate = true;
        sizeAttr.needsUpdate = true;
        ageAttr.needsUpdate = true;
      }
      return alive > 0 || sources.length > 0;
    },
    dispose() {
      geometry.dispose();
      material.dispose();
    },
  };
}
