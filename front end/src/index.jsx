import React from 'react';
import ReactDOM from 'react-dom/client';
import './index.css';
import App from './App';
import reportWebVitals from './reportWebVitals';
import { createApiFetch } from "./config/api";
import { applySavedTheme, startThemeSync } from "./theme/theme";

applySavedTheme();
startThemeSync();
// Register service worker for PWA in production builds
if (process.env.NODE_ENV === 'production' && 'serviceWorker' in navigator) {
  window.addEventListener('load', () => {
    const swUrl = `${process.env.PUBLIC_URL || ''}/sw.js`;
    navigator.serviceWorker.register(swUrl).then((registration) => {
      // eslint-disable-next-line no-console
      console.log('ServiceWorker registered: ', registration.scope);
    }).catch((err) => {
      // eslint-disable-next-line no-console
      console.warn('ServiceWorker registration failed: ', err);
    });
  });
}

window.fetch = createApiFetch(window.fetch.bind(window));

const root = ReactDOM.createRoot(document.getElementById('root'));
root.render(
  <React.StrictMode>
    <App />
  </React.StrictMode>
);

// If you want to start measuring performance in your app, pass a function
// to log results (for example: reportWebVitals(console.log))
// or send to an analytics endpoint. Learn more: https://bit.ly/CRA-vitals
reportWebVitals();
