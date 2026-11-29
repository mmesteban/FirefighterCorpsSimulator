import * as THREE from "three";
import { drawGlyphAtlas, SHADER_BLOCK_CHAR } from "./glyphAtlas";

// ASCII mode for the 3D top surface: a MeshLambertMaterial (so the scene lighting still applies)
// whose diffuse colour comes from a per-cell data texture (RGB = colour, A = glyph index) and a
// glyph atlas, sampled in the fragment shader. Characters stay sharp at any zoom; far away the
// cell colours fade to their mipmapped average, so nothing shimmers.

/** Average share of a tile a glyph covers, used for the far-away colour (keeps brightness similar). */
const FAR_COVERAGE = 0.28;

const VERTEX_PARS = /* glsl */ `
varying vec2 vAsciiUv;
`;

const FRAGMENT_PARS = /* glsl */ `
varying vec2 vAsciiUv;
uniform sampler2D uAsciiCells;
uniform sampler2D uAsciiAtlas;
uniform vec2 uAsciiGrid;      // cells: W, H
uniform vec2 uAsciiAtlasGrid; // tiles: columns, rows
uniform float uAsciiBlock;    // glyph index drawn as a solid block
`;

const FRAGMENT_MAIN = /* glsl */ `
{
  vec2 cellF = vAsciiUv * uAsciiGrid;
  // Derivatives before any branching (they must be computed in uniform control flow).
  vec2 dCellX = dFdx(cellF);
  vec2 dCellY = dFdy(cellF);
  vec2 dUvX = dFdx(vAsciiUv);
  vec2 dUvY = dFdy(vAsciiUv);

  vec2 cell = clamp(floor(cellF), vec2(0.0), uAsciiGrid - 1.0);
  vec2 inCell = cellF - cell;
  vec4 data = texelFetch(uAsciiCells, ivec2(cell), 0);
  float glyph = floor(data.a * 255.0 + 0.5);

  // Atlas lookup with the smooth derivatives of cellF: fract() jumps at cell edges would otherwise
  // pick the smallest mip level there and draw seams.
  vec2 tile = vec2(mod(glyph, uAsciiAtlasGrid.x), floor(glyph / uAsciiAtlasGrid.x));
  vec2 atlasUv = (tile + inCell) / uAsciiAtlasGrid;
  float coverage = textureGrad(uAsciiAtlas, atlasUv, dCellX / uAsciiAtlasGrid, dCellY / uAsciiAtlasGrid).r;
  if (abs(glyph - uAsciiBlock) < 0.5) coverage = 1.0;
  vec3 nearColor = sRGBTransferEOTF(vec4(data.rgb, 1.0)).rgb * coverage;

  // When a pixel spans more than about a cell, use the mipmapped average cell colour instead.
  float footprint = max(length(dCellX), length(dCellY));
  vec3 farRgb = textureGrad(uAsciiCells, vAsciiUv, dUvX, dUvY).rgb;
  vec3 farColor = sRGBTransferEOTF(vec4(farRgb, 1.0)).rgb * ${FAR_COVERAGE.toFixed(3)};
  diffuseColor.rgb *= mix(nearColor, farColor, smoothstep(0.6, 1.6, footprint));
}
`;

export interface AsciiSurface {
  material: THREE.MeshLambertMaterial;
  /** Copies an encoded ASCII table (W × H × 4) into the cell texture; recreates it on a size change. */
  setCells(cells: Uint8Array, width: number, height: number): void;
  /** Redraws the atlas when the character list changes (e.g. a grid with other fuels). */
  setChars(chars: readonly string[]): void;
  dispose(): void;
}

export function createAsciiSurface(renderer: THREE.WebGLRenderer): AsciiSurface {
  const uniforms = {
    uAsciiCells: { value: null as THREE.DataTexture | null },
    uAsciiAtlas: { value: null as THREE.Texture | null },
    uAsciiGrid: { value: new THREE.Vector2(1, 1) },
    uAsciiAtlasGrid: { value: new THREE.Vector2(1, 1) },
    uAsciiBlock: { value: -1 },
  };
  let cellTexture: THREE.DataTexture | null = null;
  let atlasTexture: THREE.CanvasTexture | null = null;
  let atlasKey = "";

  // Same polygon offset as the normal surface, so contour lines and labels stay on top.
  const material = new THREE.MeshLambertMaterial({ color: 0xffffff, polygonOffset: true, polygonOffsetFactor: 1, polygonOffsetUnits: 1 });
  material.onBeforeCompile = (shader) => {
    Object.assign(shader.uniforms, uniforms);
    shader.vertexShader = shader.vertexShader
      .replace("#include <common>", `#include <common>\n${VERTEX_PARS}`)
      .replace("#include <uv_vertex>", "#include <uv_vertex>\n\tvAsciiUv = uv;");
    shader.fragmentShader = shader.fragmentShader
      .replace("#include <common>", `#include <common>\n${FRAGMENT_PARS}`)
      .replace("#include <map_fragment>", `#include <map_fragment>\n${FRAGMENT_MAIN}`);
  };
  material.customProgramCacheKey = () => "firesim-ascii";

  return {
    material,
    setCells(cells, width, height) {
      if (!cellTexture || cellTexture.image.width !== width || cellTexture.image.height !== height) {
        cellTexture?.dispose();
        cellTexture = new THREE.DataTexture(new Uint8Array(width * height * 4), width, height, THREE.RGBAFormat, THREE.UnsignedByteType);
        cellTexture.colorSpace = THREE.NoColorSpace; // raw bytes; the shader decodes the colour itself
        cellTexture.flipY = false; // row 0 = north = v 0, like the surface UVs
        cellTexture.magFilter = THREE.NearestFilter;
        cellTexture.minFilter = THREE.LinearMipmapLinearFilter; // only the far-colour lookup filters
        cellTexture.generateMipmaps = true;
        uniforms.uAsciiCells.value = cellTexture;
        uniforms.uAsciiGrid.value.set(width, height);
      }
      (cellTexture.image.data as Uint8Array).set(cells);
      cellTexture.needsUpdate = true;
    },
    setChars(chars) {
      const key = chars.join("\u0000");
      if (key === atlasKey) return;
      atlasKey = key;
      const { canvas, layout } = drawGlyphAtlas(chars);
      atlasTexture?.dispose();
      atlasTexture = new THREE.CanvasTexture(canvas);
      atlasTexture.colorSpace = THREE.NoColorSpace;
      atlasTexture.flipY = false; // tile row 0 at v = 0
      atlasTexture.minFilter = THREE.LinearMipmapLinearFilter;
      atlasTexture.magFilter = THREE.LinearFilter;
      atlasTexture.anisotropy = renderer.capabilities.getMaxAnisotropy();
      uniforms.uAsciiAtlas.value = atlasTexture;
      uniforms.uAsciiAtlasGrid.value.set(layout.columns, layout.rows);
      uniforms.uAsciiBlock.value = chars.indexOf(SHADER_BLOCK_CHAR);
    },
    dispose() {
      material.dispose();
      cellTexture?.dispose();
      atlasTexture?.dispose();
    },
  };
}
