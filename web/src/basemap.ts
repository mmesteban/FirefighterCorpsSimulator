import type { StyleSpecification } from "maplibre-gl";

export type Basemap = "topo" | "osm";

/**
 * Raster basemaps that need no API key. Both are community tile servers with fair-use policies:
 * fine for development and light use, but a production deployment should use its own tile provider.
 */
export function basemapStyle(): StyleSpecification {
  return {
    version: 8,
    sources: {
      osm: {
        type: "raster",
        tiles: ["https://tile.openstreetmap.org/{z}/{x}/{y}.png"],
        tileSize: 256,
        maxzoom: 19,
        attribution: "© OpenStreetMap contributors",
      },
      topo: {
        type: "raster",
        tiles: [
          "https://a.tile.opentopomap.org/{z}/{x}/{y}.png",
          "https://b.tile.opentopomap.org/{z}/{x}/{y}.png",
          "https://c.tile.opentopomap.org/{z}/{x}/{y}.png",
        ],
        tileSize: 256,
        maxzoom: 17,
        attribution: "© OpenStreetMap contributors, SRTM | style © OpenTopoMap (CC-BY-SA)",
      },
    },
    layers: [
      { id: "osm", type: "raster", source: "osm", layout: { visibility: "none" } },
      { id: "topo", type: "raster", source: "topo" },
    ],
  };
}

export const BASEMAP_LAYERS: Basemap[] = ["topo", "osm"];
