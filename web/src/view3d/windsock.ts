import * as THREE from "three";

// A wind sock on a pole: points downwind and lifts with wind speed, like a real one.
// World frame: x = east, z = south, y = up.

/** Wind speed at which the sock flies horizontally (~15 kn, where a real sock is fully inflated). */
export const FULL_LIFT_KMH = 30;
/** How far the sock hangs below horizontal in calm air, in degrees. */
export const CALM_DROOP_DEG = 80;
const STRIPES = 5;
const RED = 0xd8432c;
const WHITE = 0xf2f2f2;

/** Unit vector (x east, z south) the wind blows TOWARD, from a meteorological "from" direction. */
export function sockDirection(windFromDegrees: number): { x: number; z: number } {
  const toward = ((windFromDegrees + 180) * Math.PI) / 180; // compass, clockwise from north
  return { x: Math.sin(toward), z: -Math.cos(toward) };
}

/** Angle below horizontal in radians: CALM_DROOP_DEG at 0 km/h, 0 at FULL_LIFT_KMH and above. */
export function sockDroop(windSpeedKmh: number): number {
  const lift = Math.min(1, Math.max(0, windSpeedKmh / FULL_LIFT_KMH));
  return ((1 - lift) * CALM_DROOP_DEG * Math.PI) / 180;
}

/**
 * Builds pole + sock. The group's origin is the foot of the pole; place it on the terrain.
 * Size is in world units (metres); the sock's axis is the group's local +x before rotation.
 */
export function createWindsock(poleHeight: number): { group: THREE.Group; setWind: (fromDeg: number, speedKmh: number) => void; dispose: () => void } {
  const group = new THREE.Group();
  const disposables: { dispose(): void }[] = [];

  const poleRadius = poleHeight * 0.025;
  const poleGeo = new THREE.CylinderGeometry(poleRadius, poleRadius, poleHeight, 8);
  const poleMat = new THREE.MeshLambertMaterial({ color: 0xb8bcc2 });
  const pole = new THREE.Mesh(poleGeo, poleMat);
  pole.position.y = poleHeight / 2;
  group.add(pole);
  disposables.push(poleGeo, poleMat);

  // The sock pivots at the pole top: yaw toward downwind, then droop.
  const pivot = new THREE.Group();
  pivot.position.y = poleHeight * 0.97;
  pivot.rotation.order = "YZX"; // apply droop (Z) first, then yaw (Y)
  group.add(pivot);

  const length = poleHeight * 0.7;
  const r0 = poleHeight * 0.11;
  const r1 = r0 * 0.5;
  const segment = length / STRIPES;
  const materials = [RED, WHITE].map((color) => new THREE.MeshLambertMaterial({ color, side: THREE.DoubleSide }));
  disposables.push(...materials);
  for (let i = 0; i < STRIPES; i++) {
    const ra = r0 + ((r1 - r0) * i) / STRIPES;
    const rb = r0 + ((r1 - r0) * (i + 1)) / STRIPES;
    // CylinderGeometry runs along y (top radius at +y); turn it so it runs along +x.
    const geo = new THREE.CylinderGeometry(rb, ra, segment, 16, 1, true);
    geo.rotateZ(-Math.PI / 2);
    geo.translate(segment * (i + 0.5), 0, 0);
    disposables.push(geo);
    pivot.add(new THREE.Mesh(geo, materials[i % 2]));
  }

  const setWind = (fromDeg: number, speedKmh: number) => {
    const d = sockDirection(fromDeg);
    pivot.rotation.y = Math.atan2(-d.z, d.x); // rotating +x about y by a gives (cos a, 0, −sin a)
    pivot.rotation.z = -sockDroop(speedKmh); // tip the +x axis down
  };

  return { group, setWind, dispose: () => disposables.forEach((d) => d.dispose()) };
}
