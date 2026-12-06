import { defineConfig } from "vite";
import react from "@vitejs/plugin-react";
import tailwindcss from "@tailwindcss/vite";
import path from "node:path";

export default defineConfig({
  plugins: [react(), tailwindcss()],
  resolve: {
    alias: {
      "@": path.resolve(__dirname, "./src"),
    },
  },
  server: {
    port: 5173,
    proxy: {
      "/api": {
        target: "http://127.0.0.1:5150",
        changeOrigin: true,
      },
      "/hub": {
        target: "http://127.0.0.1:5150",
        ws: true,
        changeOrigin: true,
      },
    },
  },
  build: {
    outDir: "../Dpb2Supervisor.App/wwwroot",
    emptyOutDir: true,
  },
});
