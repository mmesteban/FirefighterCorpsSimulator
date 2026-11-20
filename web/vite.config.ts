import { defineConfig } from "vite";

// The dev server proxies /api to FireSim.Api, so the browser talks to one origin.
// Override the target with FIRESIM_API, e.g. FIRESIM_API=http://localhost:5020 npm run dev
export default defineConfig({
  // MapLibre GL alone is ~800 kB minified (~220 kB gzip); splitting it would not make first load faster.
  build: { chunkSizeWarningLimit: 1000 },
  // three.js is imported lazily (3D tab). Pre-bundle it at dev-server start, otherwise the first
  // switch to 3D makes Vite optimise it on the fly and reload the page, losing the current grid.
  optimizeDeps: { include: ["three", "three/examples/jsm/controls/OrbitControls.js"] },
  server: {
    port: 5173,
    proxy: {
      "/api": process.env.FIRESIM_API ?? "http://localhost:5020",
    },
  },
});
