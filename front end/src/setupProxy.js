const fs = require('node:fs');
const path = require('node:path');
const { createProxyMiddleware } = require('http-proxy-middleware');

const normalizeTarget = (value) => String(value || '').trim().replace(/\/+$/, '');

const readDefaultApiBaseUrl = () => {
  try {
    const apiConfig = fs.readFileSync(path.join(__dirname, 'config', 'api.jsx'), 'utf8');
    const match = apiConfig.match(/const\s+DEFAULT_API_BASE_URL\s*=\s*["']([^"']+)["']/);
    return match ? normalizeTarget(match[1]) : '';
  } catch {
    return '';
  }
};

const API_PROXY_TARGET =
  normalizeTarget(process.env.REACT_APP_API_PROXY_TARGET || process.env.REACT_APP_API_BASE_URL) ||
  readDefaultApiBaseUrl() ||
  'http://localhost:5102';

module.exports = function(app) {
  // The existing proxy file also supplies Vite configuration.
  if (typeof app?.use !== "function") return viteConfiguration(app);
  app.use(require('../scripts/shared-theme.cjs')(process.cwd()));
  app.use(
    createProxyMiddleware({
      target: API_PROXY_TARGET,
      changeOrigin: true,
      secure: false,
      pathFilter: ['/api/**', '/images/**', '/uploads/**'],
      on: {
        proxyReq: function(proxyReq) {
          proxyReq.setHeader('ngrok-skip-browser-warning', 'true');
        },
      },
    })
  );
};

async function viteConfiguration({ mode }) {
  const { loadEnv } = await import('vite');
  const { default: react } = await import('@vitejs/plugin-react');
  const env = loadEnv(mode, process.cwd(), '');
  const target =
    normalizeTarget(env.REACT_APP_API_PROXY_TARGET || env.REACT_APP_API_BASE_URL) ||
    API_PROXY_TARGET;
  let targetHost = '';
  try {
    targetHost = new URL(target).host.toLowerCase();
  } catch {
    targetHost = '';
  }
  const sharedTheme = require('../scripts/shared-theme.cjs');
  const proxy = Object.fromEntries(['/api', '/images', '/uploads'].map(prefix => [prefix, {
    target, changeOrigin: true, secure: false,
    headers: { 'ngrok-skip-browser-warning': 'true', 'x-cms-proxy-hop': '1' },
  }]));
  return {
    plugins: [react(), {
      name: 'cms-shared-theme',
      configureServer(server) {
        server.middlewares.use(sharedTheme(process.cwd()));
        server.middlewares.use((req, res, next) => {
          const requestHost = String(req.headers.host || '').toLowerCase();
          if (req.headers['x-cms-proxy-hop'] && targetHost && requestHost === targetHost) {
            res.statusCode = 502;
            res.setHeader('Content-Type', 'application/json');
            res.end(JSON.stringify({
              message: 'API proxy loop detected. Point the tunnel to backend port 5102 or configure REACT_APP_API_PROXY_TARGET.',
            }));
            return;
          }
          next();
        });
      },
      configurePreviewServer(server) { server.middlewares.use(sharedTheme(process.cwd())); },
    }],
    define: { 'process.env': {
      NODE_ENV: mode === 'production' ? 'production' : 'development', PUBLIC_URL: '',
      REACT_APP_API_BASE_URL: env.REACT_APP_API_BASE_URL ? normalizeTarget(env.REACT_APP_API_BASE_URL) : undefined,
      REACT_APP_API_ASSET_BASE_URL: env.REACT_APP_API_ASSET_BASE_URL ? normalizeTarget(env.REACT_APP_API_ASSET_BASE_URL) : undefined,
      REACT_APP_API_PROXY_TARGET: env.REACT_APP_API_PROXY_TARGET ? normalizeTarget(env.REACT_APP_API_PROXY_TARGET) : undefined,
    } },
    server: {
      port: 3000,
      strictPort: false,
      host: '0.0.0.0',
      allowedHosts: ['.trycloudflare.com', '.ngrok-free.dev', '.ngrok.io'],
      proxy,
    },
    optimizeDeps: { entries: ['index.html'] },
    build: { outDir: 'build' },
  };
}
