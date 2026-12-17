import serviceWorker from "./scripts/serviceWorkerPlugin.jsx";
import { defineConfig, loadEnv } from "vite";
import react from "@vitejs/plugin-react";
import sharedTheme from "./scripts/shared-theme.cjs";

export default defineConfig(({ mode }) => {
  const env = loadEnv(mode, process.cwd(), "");

  const isProduction = mode === "production";

  const apiProxyTarget =
    env.REACT_APP_API_PROXY_TARGET ||
    env.REACT_APP_API_BASE_URL ||
    "http://localhost:5102";

  const proxy = Object.fromEntries(
    ["/api", "/images", "/uploads"].map((prefix) => [
      prefix,
      {
        target: apiProxyTarget,
        changeOrigin: true,
        secure: false,
        headers: {
          "ngrok-skip-browser-warning": "true",
          "x-cms-proxy-hop": "1",
        },
      },
    ])
  );

  return {
    plugins: [
      react(),
      serviceWorker,
      {
        name: "cms-shared-theme",

        configureServer(server) {
          server.middlewares.use(
            sharedTheme(process.cwd())
          );

          server.middlewares.use((req, res, next) => {
            if (req.headers["x-cms-proxy-hop"]) {
              res.statusCode = 502;
              res.setHeader(
                "Content-Type",
                "application/json"
              );
              res.end(
                JSON.stringify({
                  message: "API proxy loop detected.",
                })
              );
              return;
            }

            next();
          });
        },

        configurePreviewServer(server) {
          server.middlewares.use(
            sharedTheme(process.cwd())
          );
        },
      },
    ],

    define: {
      "process.env": {
        NODE_ENV: isProduction
          ? "production"
          : "development",

        PUBLIC_URL: "",

        REACT_APP_API_BASE_URL: isProduction
          ? ""
          : env.REACT_APP_API_BASE_URL || "",

        REACT_APP_API_ASSET_BASE_URL: isProduction
          ? ""
          : env.REACT_APP_API_ASSET_BASE_URL || "",

        REACT_APP_API_PROXY_TARGET:
          env.REACT_APP_API_PROXY_TARGET || "",
      },
    },

    server: {
      port: 3000,
      strictPort: false,
      host: "0.0.0.0",

      allowedHosts: [
        ".trycloudflare.com",
        ".ngrok-free.dev",
        ".ngrok.io",
      ],

      proxy,
    },

    optimizeDeps: {
      entries: ["index.html"],
    },

    build: {
      outDir: "build",
    },
  };
});