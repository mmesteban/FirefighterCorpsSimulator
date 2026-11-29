import * as THREE from "three";
import { OrbitControls } from "three/examples/jsm/controls/OrbitControls.js";
import type { CellRef, Grid } from "../api";
import { createCompass, compassVectors, type Vec2, type Vec3 } from "./compass";
import { buildContours, niceContourInterval, type ContourLabel } from "./contours";
import { createSmoke, smokeSources, type Smoke } from "./smoke";
import { createAsciiSurface, type AsciiSurface } from "./asciiMaterial";
import { buildBlock, uvToCell, WALL_COLOR, type BlockGeometry } from "./terrainMesh";
import { createWindsock } from "./windsock";

export type Projection = "ortho" | "perspective";
export type CameraPreset = "se" | "sw" | "ne" | "nw" | "top";

/** Isometric elevation angle: atan(1/√2) ≈ 35.26°. */
const ISO_ELEVATION = Math.atan(1 / Math.SQRT2);
const PERSPECTIVE_FOV = 35;
/** Label canvas height in ems of the font (room for ascenders and descenders). */
const LABEL_CANVAS_EM = 1.3;

/** Camera azimuth measured from south (+z) toward east (+x). */
const PRESETS: Record<CameraPreset, { azimuth: number; elevation: number }> = {
  se: { azimuth: 45, elevation: ISO_ELEVATION },
  sw: { azimuth: -45, elevation: ISO_ELEVATION },
  ne: { azimuth: 135, elevation: ISO_ELEVATION },
  nw: { azimuth: -135, elevation: ISO_ELEVATION },
  top: { azimuth: 0, elevation: (89.9 * Math.PI) / 180 }, // north up on screen
};

/**
 * Axonometric 3D view of the grid as a cut-out terrain block. The top surface is textured with the
 * same canvas GridRenderer paints for the 2D map, so every layer and the fire animation show up
 * here without extra colour code. Renders on demand only (camera moves, texture or setting changes).
 */
export class TerrainView {
  private readonly renderer: THREE.WebGLRenderer;
  private readonly scene = new THREE.Scene();
  private readonly ortho: THREE.OrthographicCamera;
  private readonly perspective: THREE.PerspectiveCamera;
  private camera: THREE.OrthographicCamera | THREE.PerspectiveCamera;
  private readonly controls: OrbitControls;
  private readonly block = new THREE.Group();
  private readonly raycaster = new THREE.Raycaster();
  private readonly resizeObserver: ResizeObserver;
  private readonly compass: { update: (v: ReturnType<typeof compassVectors>) => void };
  private readonly contourGroup = new THREE.Group();
  private windsock: ReturnType<typeof createWindsock> | null = null;
  private wind = { fromDeg: 0, speedKmh: 0 };
  private interval = 0;
  /** One material (and text texture) per label text, shared by all labels of that level. */
  private readonly labelMaterials = new Map<string, THREE.MeshBasicMaterial>();
  private readonly labelPlane = new THREE.PlaneGeometry(1, 1);
  private smoke: Smoke | null = null;
  private smokeVisible = true;
  private smokeRunning = false;
  private fireStates: ArrayLike<number> | null = null;
  private lastFrameTime = 0;

  private grid: Grid | null = null;
  private texture: THREE.CanvasTexture | null = null;
  private topMesh: THREE.Mesh | null = null;
  private geometry: BlockGeometry | null = null;
  private exaggeration = 1.5;
  private radius = 1;
  private visible = false;
  private frameRequested = false;
  /** Normal top-surface material (canvas texture); swapped for the ASCII one in ASCII mode. */
  private surfaceMaterial: THREE.MeshLambertMaterial | null = null;
  private asciiSurface: AsciiSurface | null = null;
  private asciiOn = false;

  constructor(private readonly container: HTMLElement) {
    this.renderer = new THREE.WebGLRenderer({ antialias: true });
    this.renderer.setPixelRatio(Math.min(window.devicePixelRatio, 2));
    this.renderer.setClearColor(0x1b1e24);
    container.appendChild(this.renderer.domElement);

    this.ortho = new THREE.OrthographicCamera(-1, 1, 1, -1, 0.1, 10);
    this.perspective = new THREE.PerspectiveCamera(PERSPECTIVE_FOV, 1, 0.1, 10);
    this.camera = this.ortho;

    this.scene.add(new THREE.HemisphereLight(0xe8eef5, 0x4a3f33, 2.0));
    const sun = new THREE.DirectionalLight(0xffffff, 1.6);
    sun.position.set(-1, 1.4, -0.8); // from the north-west, like the 2D hillshade
    this.scene.add(sun);
    // Weak fill from the south-east so the walls facing the default camera are not in full shadow.
    const fill = new THREE.DirectionalLight(0xffeedd, 0.55);
    fill.position.set(1, 0.3, 1);
    this.scene.add(fill);
    this.scene.add(this.block);
    this.block.add(this.contourGroup);

    this.controls = new OrbitControls(this.camera, this.renderer.domElement);
    this.controls.enableDamping = true;
    this.controls.dampingFactor = 0.12;
    this.controls.screenSpacePanning = true;
    this.controls.maxPolarAngle = Math.PI * 0.495; // never look from below the base
    this.controls.addEventListener("change", () => this.requestRender());

    this.resizeObserver = new ResizeObserver(() => this.resize());
    this.resizeObserver.observe(container);

    this.compass = createCompass(container, () => this.setPreset("top"));
  }

  get canvas(): HTMLCanvasElement {
    return this.renderer.domElement;
  }

  get gridId(): string | null {
    return this.grid?.id ?? null;
  }

  /** Shows a new grid; its canvas (GridRenderer.surfaceCanvas) becomes the top-surface texture. */
  setGrid(grid: Grid, canvas: HTMLCanvasElement): void {
    this.grid = grid;
    this.texture?.dispose();
    this.texture = new THREE.CanvasTexture(canvas);
    this.texture.colorSpace = THREE.SRGBColorSpace;
    this.texture.magFilter = THREE.NearestFilter;
    this.texture.minFilter = THREE.NearestFilter;
    this.texture.generateMipmaps = false;
    this.texture.flipY = false; // canvas row 0 (north) ↔ v = 0 ↔ grid y = 0
    this.rebuild();
    this.setPreset("se");
  }

  /**
   * ASCII mode: the top surface draws characters in the shader (asciiMaterial.ts) instead of the
   * canvas texture. Swaps materials only: no rebuild, the camera stays where it is.
   */
  setAscii(on: boolean): void {
    if (on === this.asciiOn) return;
    this.asciiOn = on;
    if (on) this.asciiSurface ??= createAsciiSurface(this.renderer);
    this.applyTopMaterial();
    this.requestRender();
  }

  /** New per-cell ASCII table (asciiCells.ts) and its characters; re-uploads the cell texture only. */
  setAsciiCells(cells: Uint8Array, chars: readonly string[]): void {
    if (!this.grid) return;
    this.asciiSurface ??= createAsciiSurface(this.renderer);
    this.asciiSurface.setChars(chars);
    this.asciiSurface.setCells(cells, this.grid.width, this.grid.height);
    this.requestRender();
  }

  private applyTopMaterial(): void {
    if (!this.topMesh || !this.surfaceMaterial) return;
    this.topMesh.material = this.asciiOn && this.asciiSurface ? this.asciiSurface.material : this.surfaceMaterial;
  }

  /** Call after the grid canvas was redrawn. */
  textureChanged(): void {
    if (!this.texture) return;
    this.texture.needsUpdate = true;
    this.requestRender();
  }

  setExaggeration(factor: number): void {
    if (!(factor > 0) || factor === this.exaggeration) return;
    this.exaggeration = factor;
    if (this.grid) this.rebuild();
  }

  /** Wind shown by the wind sock: meteorological "from" direction and speed. */
  setWind(windFromDegrees: number, windSpeedKmh: number): void {
    this.wind = { fromDeg: windFromDegrees, speedKmh: windSpeedKmh };
    this.windsock?.setWind(windFromDegrees, windSpeedKmh);
    this.smoke?.setWind(windFromDegrees, windSpeedKmh);
    this.requestRender();
  }

  /** Fire states per cell (or null without a simulation); burning cells emit smoke. */
  setFire(states: ArrayLike<number> | null): void {
    this.fireStates = states;
    this.updateSmokeSources();
  }

  setSmokeVisible(visible: boolean): void {
    this.smokeVisible = visible;
    if (this.smoke) this.smoke.points.visible = visible;
    this.requestRender();
  }

  /** While false (simulation paused) the smoke stays where it is and the render loop stops. */
  setSmokeRunning(running: boolean): void {
    if (running === this.smokeRunning) return;
    this.smokeRunning = running;
    this.requestRender();
  }

  setContoursVisible(visible: boolean): void {
    this.contourGroup.visible = visible;
    this.requestRender();
  }

  /** Current contour interval in metres (0 before a grid is shown). */
  get contourInterval(): number {
    return this.interval;
  }

  get projection(): Projection {
    return this.camera === this.ortho ? "ortho" : "perspective";
  }

  /** Swaps cameras keeping the view direction, target and apparent size. */
  setProjection(projection: Projection): void {
    if (projection === this.projection) return;
    const target = this.controls.target.clone();
    const dir = this.camera.position.clone().sub(target).normalize();
    const halfFov = THREE.MathUtils.degToRad(PERSPECTIVE_FOV / 2);

    if (projection === "perspective") {
      const visibleHalf = this.ortho.top / this.ortho.zoom;
      const distance = visibleHalf / Math.tan(halfFov);
      this.perspective.position.copy(target).addScaledVector(dir, distance);
      this.camera = this.perspective;
    } else {
      const distance = this.perspective.position.distanceTo(target);
      this.ortho.zoom = this.ortho.top / (distance * Math.tan(halfFov));
      this.ortho.position.copy(target).addScaledVector(dir, this.radius * 4);
      this.camera = this.ortho;
    }
    this.camera.up.set(0, 1, 0);
    this.controls.object = this.camera;
    this.updateCameraClipping();
    this.resize();
    this.controls.update();
    this.requestRender();
  }

  /** Points the camera from a preset direction and fits the whole block in view. */
  setPreset(preset: CameraPreset): void {
    if (!this.geometry) return;
    const { azimuth, elevation } = PRESETS[preset];
    const az = THREE.MathUtils.degToRad(azimuth);
    const dir = new THREE.Vector3(Math.cos(elevation) * Math.sin(az), Math.sin(elevation), Math.cos(elevation) * Math.cos(az));

    const target = new THREE.Vector3(0, (this.geometry.size.top - this.geometry.baseDepth) / 2, 0);
    this.controls.target.copy(target);

    if (this.camera === this.ortho) {
      this.ortho.zoom = 1;
      this.ortho.position.copy(target).addScaledVector(dir, this.radius * 4);
    } else {
      const distance = (this.radius * 1.15) / Math.sin(THREE.MathUtils.degToRad(PERSPECTIVE_FOV / 2));
      this.perspective.position.copy(target).addScaledVector(dir, distance);
    }
    this.camera.up.set(0, 1, 0);
    this.updateCameraClipping();
    this.resize();
    this.controls.update();
    this.requestRender();
  }

  /** Grid cell under a screen position, or null if the pointer is not over the top surface. */
  pickCell(clientX: number, clientY: number): CellRef | null {
    if (!this.topMesh || !this.grid) return null;
    const rect = this.renderer.domElement.getBoundingClientRect();
    const ndc = new THREE.Vector2(((clientX - rect.left) / rect.width) * 2 - 1, -((clientY - rect.top) / rect.height) * 2 + 1);
    this.raycaster.setFromCamera(ndc, this.camera);
    const hit = this.raycaster.intersectObject(this.topMesh, false)[0];
    if (!hit?.uv) return null;
    return uvToCell(hit.uv.x, hit.uv.y, this.grid.width, this.grid.height);
  }

  setVisible(visible: boolean): void {
    this.visible = visible;
    if (visible) {
      this.resize();
      this.requestRender();
    }
  }

  dispose(): void {
    this.resizeObserver.disconnect();
    this.controls.dispose();
    this.clearBlock();
    this.labelPlane.dispose();
    this.asciiSurface?.dispose();
    this.texture?.dispose();
    this.renderer.dispose();
    this.renderer.domElement.remove();
  }

  // ---------- internals ----------

  private rebuild(): void {
    const grid = this.grid!;
    this.clearBlock();
    const g = buildBlock({
      width: grid.width,
      height: grid.height,
      cellSize: grid.cellSizeMeters,
      heights: grid.heights,
      minHeight: grid.minHeight,
      maxHeight: grid.maxHeight,
      exaggeration: this.exaggeration,
    });
    this.geometry = g;

    const top = new THREE.BufferGeometry();
    top.setAttribute("position", new THREE.BufferAttribute(g.top.positions, 3));
    top.setAttribute("uv", new THREE.BufferAttribute(g.top.uvs, 2));
    top.setIndex(new THREE.BufferAttribute(g.top.indices, 1));
    top.computeVertexNormals();
    // Polygon offset pushes the surface slightly back so contour lines drawn on it never z-fight.
    this.surfaceMaterial = new THREE.MeshLambertMaterial({ map: this.texture, polygonOffset: true, polygonOffsetFactor: 1, polygonOffsetUnits: 1 });
    this.topMesh = new THREE.Mesh(top, this.surfaceMaterial);
    this.applyTopMaterial();

    const sides = new THREE.BufferGeometry();
    sides.setAttribute("position", new THREE.BufferAttribute(g.sides.positions, 3));
    sides.setIndex(new THREE.BufferAttribute(g.sides.indices, 1));
    sides.computeVertexNormals();
    const sideMesh = new THREE.Mesh(sides, new THREE.MeshLambertMaterial({ color: WALL_COLOR }));

    const outlineGeo = new THREE.BufferGeometry();
    outlineGeo.setAttribute("position", new THREE.BufferAttribute(g.outline, 3));
    const outline = new THREE.LineSegments(outlineGeo, new THREE.LineBasicMaterial({ color: 0x0d0d0d, transparent: true, opacity: 0.7 }));

    this.block.add(this.topMesh, sideMesh, outline);
    this.buildContours(g, grid);
    this.buildWindsock(g, grid);
    this.buildSmoke(g);
    // Centre the block horizontally on the origin; the orbit target sits at its mid-height.
    this.block.position.set(-g.size.x / 2, 0, -g.size.z / 2);

    const height = g.size.top + g.baseDepth;
    this.radius = 0.5 * Math.hypot(g.size.x, g.size.z, height);
    this.controls.minDistance = this.radius * 0.05;
    this.controls.maxDistance = this.radius * 6;
    this.controls.minZoom = 0.2;
    this.controls.maxZoom = 40;
    this.updateCameraClipping();
    this.resize();
    this.requestRender();
  }

  private buildContours(g: BlockGeometry, grid: Grid): void {
    this.interval = niceContourInterval(grid.maxHeight - grid.minHeight);
    const size = Math.max(g.size.x, g.size.z);
    const textHeight = 0.009 * size;
    const lines = buildContours({
      positions: g.top.positions,
      heights: g.top.heights,
      indices: g.top.indices,
      minHeight: grid.minHeight,
      exaggeration: this.exaggeration,
      interval: this.interval,
      labels: { spacing: 0.25 * size, textHeight },
    });
    const add = (segments: Float32Array, opacity: number) => {
      if (segments.length === 0) return;
      const geo = new THREE.BufferGeometry();
      geo.setAttribute("position", new THREE.BufferAttribute(segments, 3));
      this.contourGroup.add(new THREE.LineSegments(geo, new THREE.LineBasicMaterial({ color: 0x1a140e, transparent: true, opacity })));
    };
    add(lines.normal, 0.35);
    add(lines.index, 0.75);
    for (const label of lines.labels) this.contourGroup.add(this.labelMesh(label, textHeight));
  }

  /** A flat text label lying on the surface in the gap of its contour line, top facing uphill. */
  private labelMesh(label: ContourLabel, textHeight: number): THREE.Mesh {
    const material = this.labelMaterial(label.text);
    const aspect = material.userData.aspect as number;
    const mesh = new THREE.Mesh(this.labelPlane, material);
    const along = new THREE.Vector3(label.tx, 0, label.tz);
    const uphill = new THREE.Vector3(label.ux, label.slope * this.exaggeration, label.uz).normalize();
    const normal = new THREE.Vector3().crossVectors(along, uphill).normalize();
    mesh.quaternion.setFromRotationMatrix(new THREE.Matrix4().makeBasis(along, uphill, normal));
    // Lift it a little off the surface (the relief is not flat under the whole label).
    mesh.position.set(label.x, label.y, label.z).addScaledVector(normal, textHeight * 0.25);
    const h = textHeight * LABEL_CANVAS_EM;
    mesh.scale.set(Math.min(h * aspect, label.length), h, 1);
    mesh.renderOrder = 5;
    return mesh;
  }

  private labelMaterial(text: string): THREE.MeshBasicMaterial {
    const cached = this.labelMaterials.get(text);
    if (cached) return cached;
    const fontPx = 64;
    const font = `600 ${fontPx}px system-ui, "Segoe UI", sans-serif`;
    const canvas = document.createElement("canvas");
    const ctx = canvas.getContext("2d")!;
    ctx.font = font;
    canvas.width = Math.ceil(ctx.measureText(text).width + fontPx * 0.4);
    canvas.height = Math.ceil(fontPx * LABEL_CANVAS_EM);
    ctx.font = font; // resizing the canvas resets the context state
    ctx.textAlign = "center";
    ctx.textBaseline = "middle";
    ctx.fillStyle = "#1a140e";
    ctx.fillText(text, canvas.width / 2, canvas.height / 2);

    const texture = new THREE.CanvasTexture(canvas);
    texture.colorSpace = THREE.SRGBColorSpace;
    texture.anisotropy = this.renderer.capabilities.getMaxAnisotropy();
    const material = new THREE.MeshBasicMaterial({
      map: texture,
      transparent: true,
      depthWrite: false,
      side: THREE.DoubleSide,
      polygonOffset: true,
      polygonOffsetFactor: -2,
      polygonOffsetUnits: -2,
    });
    material.userData.aspect = canvas.width / canvas.height;
    this.labelMaterials.set(text, material);
    return material;
  }

  private buildSmoke(g: BlockGeometry): void {
    this.smoke = createSmoke(Math.max(g.size.x, g.size.z));
    this.smoke.setWind(this.wind.fromDeg, this.wind.speedKmh);
    this.smoke.setViewportHeight(this.renderer.domElement.height);
    this.smoke.points.visible = this.smokeVisible;
    this.block.add(this.smoke.points);
    this.updateSmokeSources();
  }

  /** Surface points of the burning cells (subsampled) become smoke sources. */
  private updateSmokeSources(): void {
    if (!this.smoke || !this.grid) return;
    const { width, cellSizeMeters: d, heights, minHeight } = this.grid;
    const cells = this.fireStates ? smokeSources(this.fireStates) : [];
    const positions = new Float32Array(cells.length * 3);
    cells.forEach((i, k) => {
      positions.set([((i % width) + 0.5) * d, (heights[i] - minHeight) * this.exaggeration, (Math.floor(i / width) + 0.5) * d], k * 3);
    });
    this.smoke.setSources(positions);
    if (cells.length > 0) this.requestRender(); // starts the animation loop
  }

  private buildWindsock(g: BlockGeometry, grid: Grid): void {
    const poleHeight = 0.06 * Math.max(g.size.x, g.size.z);
    this.windsock = createWindsock(poleHeight);
    // Stand it on the north-west top corner (block-local origin), on the surface there.
    const nwHeight = (g.top.heights[0] - grid.minHeight) * this.exaggeration;
    this.windsock.group.position.set(0, nwHeight, 0);
    this.windsock.setWind(this.wind.fromDeg, this.wind.speedKmh);
    this.block.add(this.windsock.group);
  }

  private clearBlock(): void {
    const disposeObject = (obj: THREE.Object3D) => {
      const o = obj as THREE.Mesh | THREE.LineSegments;
      o.geometry?.dispose();
      (o.material as THREE.Material | undefined)?.dispose(); // the texture is shared and disposed separately
    };
    for (const child of [...this.contourGroup.children]) {
      this.contourGroup.remove(child);
      if (child instanceof THREE.LineSegments) disposeObject(child); // labels share labelPlane and labelMaterials
    }
    for (const material of this.labelMaterials.values()) {
      material.map?.dispose();
      material.dispose();
    }
    this.labelMaterials.clear();
    if (this.windsock) {
      this.block.remove(this.windsock.group);
      this.windsock.dispose();
      this.windsock = null;
    }
    if (this.smoke) {
      this.block.remove(this.smoke.points);
      this.smoke.dispose();
      this.smoke = null;
    }
    // The ASCII material outlives the block (disposed in dispose()); put the surface one back so it is freed.
    if (this.topMesh && this.surfaceMaterial) this.topMesh.material = this.surfaceMaterial;
    for (const child of [...this.block.children]) {
      if (child === this.contourGroup) continue;
      this.block.remove(child);
      disposeObject(child);
    }
    this.topMesh = null;
    this.surfaceMaterial = null;
  }

  private updateCameraClipping(): void {
    const r = this.radius;
    this.ortho.near = 0.01 * r;
    this.ortho.far = 10 * r;
    this.perspective.near = 0.01 * r;
    this.perspective.far = 20 * r;
    this.ortho.updateProjectionMatrix();
    this.perspective.updateProjectionMatrix();
  }

  private resize(): void {
    const w = this.container.clientWidth;
    const h = this.container.clientHeight;
    if (w === 0 || h === 0) return;
    this.renderer.setSize(w, h);
    const aspect = w / h;

    // Ortho frustum fits the block's bounding sphere at zoom 1, whatever the orbit angle.
    const half = this.radius * 1.1;
    this.ortho.left = -half * Math.max(aspect, 1);
    this.ortho.right = half * Math.max(aspect, 1);
    this.ortho.top = half / Math.min(aspect, 1);
    this.ortho.bottom = -half / Math.min(aspect, 1);
    this.ortho.updateProjectionMatrix();

    this.perspective.aspect = aspect;
    this.perspective.updateProjectionMatrix();
    this.smoke?.setViewportHeight(this.renderer.domElement.height);
    this.requestRender();
  }

  private requestRender(): void {
    if (this.frameRequested || !this.visible) return;
    this.frameRequested = true;
    requestAnimationFrame((now) => {
      this.frameRequested = false;
      if (!this.visible) return;
      // Smoke needs a continuous loop while it is on screen and the simulation runs; everything
      // else renders on demand. Paused, the particles stay frozen where they are.
      const dt = this.lastFrameTime ? Math.min(0.1, (now - this.lastFrameTime) / 1000) : 0;
      const animating = !!this.smoke && this.smokeVisible && this.smokeRunning && this.smoke.update(dt);
      this.lastFrameTime = animating ? now : 0;
      this.controls.update(); // advances damping; emits "change" (→ next frame) while still moving
      this.renderer.render(this.scene, this.camera);
      this.updateCompass();
      if (animating) this.requestRender();
    });
  }

  /** Points the corner gizmo's rose along the projected north/east/south/west at the orbit target. */
  private updateCompass(): void {
    const canvas = this.renderer.domElement;
    const w = canvas.clientWidth;
    const h = canvas.clientHeight;
    const v = new THREE.Vector3();
    const project = (p: Vec3): Vec2 => {
      v.set(p[0], p[1], p[2]).project(this.camera);
      return [((v.x + 1) / 2) * w, ((1 - v.y) / 2) * h];
    };
    const t = this.controls.target;
    this.compass.update(compassVectors(project, [t.x, t.y, t.z], this.radius * 0.25));
  }
}
