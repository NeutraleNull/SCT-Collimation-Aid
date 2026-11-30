// Client for the HTTP interface of the N.I.N.A. plugin "SCT-Kollimation".
// The plugin runs its own small HTTP server on the N.I.N.A. PC (default port 1892; the Newton plugin uses 1890, the RC
// plugin 1891), like Perihelion does on 1899. Host = the host Touch 'N' Stars is connected to; the port can be changed
// in the view.
import axios from 'axios';
import i18n from '@/i18n';
import { getUrls } from '@/services/api/core';

const PORT_KEY = 'sctCollimationPort';
export const DEFAULT_PORT = 1892;

export function getPort() {
  const v = parseInt(localStorage.getItem(PORT_KEY), 10);
  return Number.isFinite(v) && v > 0 ? v : DEFAULT_PORT;
}

export function setPort(port) {
  localStorage.setItem(PORT_KEY, String(port));
}

export function baseUrl() {
  const { PLUGINSERVER_URL } = getUrls();
  const url = new URL(PLUGINSERVER_URL);
  url.port = String(getPort());
  return `${url.origin}/api/sct-collimation`;
}

// Language of the plugin's own texts (status line, tip fallback texts, number format of tip parameters):
// German for a German TNS, else English. Works with vue-i18n in composition (ref) and legacy (string) mode.
export function pluginLang() {
  const loc = i18n.global.locale;
  const v = String((loc && typeof loc === 'object' ? loc.value : loc) ?? 'en');
  return v.toLowerCase().startsWith('de') ? 'de' : 'en';
}

// Own axios instance: no global interceptors, real rejections (the plugin may simply not be installed)
const http = axios.create({ timeout: 8000 });

export const collimationClient = {
  info: () => http.get(`${baseUrl()}/info`).then((r) => r.data),
  status: () => http.get(`${baseUrl()}/status`, { params: { lang: pluginLang() } }).then((r) => r.data),
  settings: () => http.get(`${baseUrl()}/settings`).then((r) => r.data),
  saveSettings: (patch) => http.post(`${baseUrl()}/settings`, patch).then((r) => r.data),
  start: () => http.post(`${baseUrl()}/start`).then((r) => r.data),
  stop: () => http.post(`${baseUrl()}/stop`).then((r) => r.data),
  reset: () => http.post(`${baseUrl()}/reset`).then((r) => r.data),
  flip: () => http.post(`${baseUrl()}/flip`).then((r) => r.data),
  // automatic workflow: phase 1 again (both focus sides)
  remeasure: () => http.post(`${baseUrl()}/remeasure`).then((r) => r.data),
  applyTip: (index) => http.post(`${baseUrl()}/tip/${index}`).then((r) => r.data),
  previewUrl: (frameNo) => `${baseUrl()}/preview.png?f=${frameNo}`,
  eventsUrl: () => `${baseUrl()}/events?lang=${pluginLang()}`,
};
