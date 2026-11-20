import * as THREE from "three";
import { OrbitControls } from "three/examples/jsm/controls/OrbitControls.js";
import type { CellRef, Grid } from "../api";
import { buildBlock, uvToCell, type BlockGeometry } from "./terrainMesh";

export type Projection = "ortho" | "perspective";
export type CameraPreset = "se" | "sw" | "ne" | "nw" | "top";

/** Isometric elevation angle: atan(1/√2) ≈ 35.26°. */
const ISO_ELEVATION = Math.atan(1 / Math.SQRT2);
const PERSPECTIVE_FOV = 35;

/** Camera azimuth measured from south (+z) toward east (+x). */
const PRESETS: Record<CameraPreset, { azimuth: number; elevation: number }> = {
  se: { azimuth: 45, elevation: ISO_ELEVATION },
  sw: { azimuth: -45, elevation: ISO_ELEVATION },
  ne: { azimuth: 135, elevation: ISO_ELEVATION },
  nw: { azimuth: -135, elevation: ISO_ELEVATION },
  top: { azimuth: 0, elevation: (89.9 * Math.PI) / 180 }, // north up on screen
};

const srgbToLinear = (c: number) => (c <= 0.04045 ? c / 12.92 : Math.pow((c + 0.055) / 1.055, 2.4));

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

  private grid: Grid | null = null;
  private texture: THREE.CanvasTexture | null = null;
  private topMesh: THREE.Mesh | null = null;
  private geometry: BlockGeometry | null = null;
  private exaggeration = 1.5;
  private radius = 1;
  private visible = false;
  private frameRequested = false;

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

    this.controls = new OrbitControls(this.camera, this.renderer.domElement);
    this.controls.enableDamping = true;
    this.controls.dampingFactor = 0.12;
    this.controls.screenSpacePanning = true;
    this.controls.maxPolarAngle = Math.PI * 0.495; // never look from below the base
    this.controls.addEventListener("change", () => this.requestRender());

    this.resizeObserver = new ResizeObserver(() => this.resize());
    this.resizeObserver.observe(container);
  }

  get canvas(): HTMLCanvasElement {
    return this.renderer.domElement;
  }

  get gridId(): string | null {
    return this.grid?.id ?? null;
  }

  /** Shows a new grid; its canvas (from GridRenderer) becomes the top-surface texture. */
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
    this.topMesh = new THREE.Mesh(top, new THREE.MeshLambertMaterial({ map: this.texture }));

    const sides = new THREE.BufferGeometry();
    sides.setAttribute("position", new THREE.BufferAttribute(g.sides.positions, 3));
    const linear = g.sides.colors.map(srgbToLinear); // vertex colours are in linear space
    sides.setAttribute("color", new THREE.BufferAttribute(linear, 3));
    sides.setIndex(new THREE.BufferAttribute(g.sides.indices, 1));
    sides.computeVertexNormals();
    const sideMesh = new THREE.Mesh(sides, new THREE.MeshLambertMaterial({ vertexColors: true }));

    const outlineGeo = new THREE.BufferGeometry();
    outlineGeo.setAttribute("position", new THREE.BufferAttribute(g.outline, 3));
    const outline = new THREE.LineSegments(outlineGeo, new THREE.LineBasicMaterial({ color: 0x0d0d0d, transparent: true, opacity: 0.7 }));

    this.block.add(this.topMesh, sideMesh, outline);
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

  private clearBlock(): void {
    for (const child of [...this.block.children]) {
      this.block.remove(child);
      const obj = child as THREE.Mesh | THREE.LineSegments;
      obj.geometry.dispose();
      (obj.material as THREE.Material).dispose(); // the texture is shared and disposed separately
    }
    this.topMesh = null;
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
    this.requestRender();
  }

  private requestRender(): void {
    if (this.frameRequested || !this.visible) return;
    this.frameRequested = true;
    requestAnimationFrame(() => {
      this.frameRequested = false;
      if (!this.visible) return;
      this.controls.update(); // advances damping; emits "change" (→ next frame) while still moving
      this.renderer.render(this.scene, this.camera);
    });
  }
}
