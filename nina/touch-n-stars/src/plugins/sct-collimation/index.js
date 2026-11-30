import { markRaw } from 'vue';
import i18n from '@/i18n';
import { usePluginStore } from '@/store/pluginStore';
import metadata from './plugin.json';
import CollimationView from './views/CollimationView.vue';
import CollimationIcon from './components/CollimationIcon.vue';

export default {
  metadata,
  install(app, options) {
    const pluginStore = usePluginStore();
    const router = options.router;
    const currentPlugin = pluginStore.plugins.find((plugin) => plugin.id === metadata.id);
    if (!currentPlugin) return;

    router.addRoute({
      path: currentPlugin.pluginPath,
      component: CollimationView,
      meta: { requiresSetup: true },
    });

    if (currentPlugin.enabled) {
      pluginStore.addPluginNavigationItem(metadata.id, {
        path: currentPlugin.pluginPath,
        icon: markRaw(CollimationIcon),
        title: i18n.global.t('plugins.sctCollimation.title'),
      });
    }
  },
};
