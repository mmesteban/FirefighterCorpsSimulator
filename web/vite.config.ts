import { defineConfig } from "vite";

// The dev server proxies /api to FireSim.Api, so the browser talks to one origin.
// Override the target with FIRESIM_API, e.g. FIRESIM_API=http://localhost:5020 npm run dev
export default defineConfig({
  // MapLibre GL alone is ~800 kB minified (~220 kB gzip); splitting it would not make first load faster.
  build: { chunkSizeWarningLimit: 1000 },
  server: {
    port: 5173,
    proxy: {
      "/api": process.env.FIRESIM_API ?? "http://localhost:5020",
    },
  },
});
