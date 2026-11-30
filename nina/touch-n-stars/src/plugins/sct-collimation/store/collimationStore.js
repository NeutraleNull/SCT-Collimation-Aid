import { defineStore } from 'pinia';
import { collimationClient } from '../utils/collimationClient';

// Connection handles live outside the (reactive, serialisable) store state.
let source = null; // EventSource
let poll = null; // setInterval id
let generation = 0; // bumped by detach(): an attach() still waiting for the plugin must not connect afterwards

// Live state: Server-Sent Events from the plugin; falls back to polling every 2 s.
// (The Advanced API WebSocket is not used: TNS' websocketChannelService has a single message callback that the
// main store owns, so a plugin page could only hook in by wrapping it. The plugin's own SSE stream carries the
// full status anyway; the Advanced API event SCT-COLLIMATION-RESULT is meant for other clients.)
export const useCollimationStore = defineStore('sctCollimationStore', {
  state: () => ({
    status: null,
    settings: null,
    connected: false,
    notInstalled: false,
    error: null,
    pending: false,
  }),
  actions: {
    async attach() {
      this.detach();
      const gen = generation;
      try {
        await collimationClient.info();
        const settings = await collimationClient.settings();
        if (gen !== generation) return; // the view was left while waiting
        this.settings = settings;
        this.connected = true;
        this.notInstalled = false;
        this.error = null;
      } catch (error) {
        if (gen !== generation) return;
        this.connected = false;
        this.notInstalled = true;
        this.error = error;
        return;
      }
      if (typeof EventSource === 'undefined') {
        this.startPolling();
        return;
      }
      const es = new EventSource(collimationClient.eventsUrl());
      es.addEventListener('result', (ev) => {
        try {
          this.status = JSON.parse(ev.data);
          this.error = null;
        } catch (error) {
          this.error = error;
        }
      });
      es.onerror = () => {
        // stream lost (plugin stopped, proxy, network): poll instead of EventSource's own retry loop
        es.close();
        if (source === es) source = null;
        if (gen === generation) this.startPolling();
      };
      source = es;
    },
    startPolling() {
      if (poll) return;
      const tick = async () => {
        try {
          this.status = await collimationClient.status();
          this.error = null;
        } catch (error) {
          this.error = error;
        }
      };
      tick();
      poll = setInterval(tick, 2000);
    },
    detach() {
      generation++;
      source?.close();
      source = null;
      if (poll) clearInterval(poll);
      poll = null;
    },
    async run(action) {
      this.pending = true;
      try {
        await action();
        this.status = await collimationClient.status();
        this.error = null;
      } catch (error) {
        this.error = error;
      } finally {
        this.pending = false;
      }
    },
    start() { return this.run(collimationClient.start); },
    stop() { return this.run(collimationClient.stop); },
    reset() { return this.run(collimationClient.reset); },
    flip() { return this.run(collimationClient.flip); },
    remeasure() { return this.run(collimationClient.remeasure); },
    applyTip(index) { return this.run(() => collimationClient.applyTip(index)); },
    // the TNS language changed: reconnect so that the plugin sends texts and numbers in the new language
    relang() {
      if (this.connected) this.attach();
    },
    async saveSettings(patch) {
      // an emptied number input gives '' (v-model.number): send only real numbers, the plugin rejects the rest
      const clean = Object.fromEntries(Object.entries(patch).filter(([, v]) => typeof v === 'number' && Number.isFinite(v)));
      await this.run(async () => {
        this.settings = await collimationClient.saveSettings(clean);
      });
    },
  },
});
