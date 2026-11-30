<template>
  <div class="container mx-auto p-2 sm:p-4 max-w-3xl space-y-3">
    <div class="flex items-center justify-between gap-2">
      <h1 class="text-xl sm:text-2xl font-bold text-content">
        {{ $t('plugins.sctCollimation.title') }}
      </h1>
      <div class="flex gap-2">
        <button
          v-if="!status?.running"
          class="tns-btn-primary w-auto! min-h-touch px-4"
          :disabled="store.pending || !store.connected"
          @click="store.start()"
        >
          {{ $t('plugins.sctCollimation.start') }}
        </button>
        <button
          v-else
          class="tns-btn-secondary w-auto! min-h-touch px-4"
          :disabled="store.pending"
          @click="store.stop()"
        >
          {{ $t('plugins.sctCollimation.stop') }}
        </button>
      </div>
    </div>

    <section v-if="store.notInstalled" class="tns-card space-y-2">
      <p class="text-sm text-status-warn">{{ $t('plugins.sctCollimation.notReachable') }}</p>
      <div class="flex items-center gap-2">
        <label class="text-sm text-content-muted" for="sct-port">{{ $t('plugins.sctCollimation.port') }}</label>
        <input id="sct-port" v-model.number="port" type="number" class="tns-input w-28" />
        <button class="tns-btn-secondary w-auto! min-h-touch px-3" @click="savePort">
          {{ $t('plugins.sctCollimation.retry') }}
        </button>
      </div>
    </section>

    <template v-else>
      <section class="tns-card space-y-1">
        <p class="text-sm text-content">{{ status?.status }}</p>
        <p v-if="store.error" class="text-sm text-status-warn">{{ $t('plugins.sctCollimation.error') }}: {{ errorText }}</p>
        <p v-if="status?.scope?.name" class="text-sm text-content-muted">
          {{ $t('plugins.sctCollimation.scope') }}: {{ status.scope.name }}
          <span v-if="status.scope.type">({{ typeText(status.scope.type) }})</span>
        </p>
        <p class="text-sm text-content-muted">
          {{ $t('plugins.sctCollimation.focus') }}: {{ fmtFocus(status?.focusMM) }}
          <span v-if="status?.focusMeasuredMM != null">
            · {{ $t('plugins.sctCollimation.fromDonuts') }} {{ fmtFocus(status.focusMeasuredMM) }}
          </span>
        </p>
        <p class="text-sm text-content-muted">
          {{ $t('plugins.sctCollimation.mode') }}:
          {{ status?.measMode ? $t(`plugins.sctCollimation.modes.${status.measMode}`) : '–' }}
          · {{ status?.windowFrames ?? 0 }} {{ $t('plugins.sctCollimation.frames') }}
        </p>
        <p
          v-if="status?.optics"
          class="text-sm"
          :class="status.optics.usesDefaults ? 'text-status-warn' : 'text-content-muted'"
        >
          {{ $t('plugins.sctCollimation.optics') }}: f = {{ status.optics.focalLengthMM.toFixed(0) }} mm ({{
            src(status.optics.focalLengthSource)
          }}), f/{{ status.optics.fRatio.toFixed(2) }} ({{ src(status.optics.fRatioSource) }}),
          {{ status.optics.pixelSizeUm.toFixed(2) }} µm ({{ src(status.optics.pixelSizeSource) }})
        </p>
        <div class="flex flex-wrap gap-2 pt-2">
          <button
            v-if="isAuto"
            class="tns-btn-secondary w-auto! min-h-touch px-3"
            :disabled="store.pending"
            @click="store.remeasure()"
          >
            {{ $t('plugins.sctCollimation.remeasure') }}
          </button>
          <button class="tns-btn-secondary w-auto! min-h-touch px-3" :disabled="store.pending" @click="store.reset()">
            {{ $t('plugins.sctCollimation.turned') }}
          </button>
          <!-- the automatic workflow drives the focuser itself -->
          <button
            v-if="!isAuto"
            class="tns-btn-secondary w-auto! min-h-touch px-3"
            :disabled="store.pending"
            @click="store.flip()"
          >
            {{ $t('plugins.sctCollimation.otherSide') }}
          </button>
        </div>
      </section>

      <!-- workflow: automatic (measure, then adjust) or manual focuser -->
      <section class="tns-card space-y-2">
        <div class="flex flex-wrap items-center gap-2">
          <span class="text-sm text-content-muted">{{ $t('plugins.sctCollimation.workflow') }}</span>
          <button
            v-for="opt in workflowOptions"
            :key="opt.value"
            class="w-auto! min-h-touch px-3"
            :class="workflowValue === opt.value ? 'tns-btn-primary' : 'tns-btn-secondary'"
            :disabled="store.pending"
            @click="setWorkflow(opt.value)"
          >
            {{ $t(`plugins.sctCollimation.${opt.label}`) }}
          </button>
        </div>
        <template v-if="wf">
          <p class="text-sm text-content">
            <b>{{ phaseHead }}</b>
            <span class="text-content-muted"> {{ phaseSub }}</span>
          </p>
          <div
            v-if="wf.phase === 'measure' && wf.progress"
            class="h-2 w-full rounded-full bg-black/30"
            role="progressbar"
            :aria-valuenow="wf.progress.done"
            :aria-valuemax="wf.progress.total"
            :aria-label="$t('plugins.sctCollimation.measureProgress')"
          >
            <div class="h-2 rounded-full bg-accent-action" :style="{ width: `${progressPct}%` }" />
          </div>
        </template>
        <!-- shake protection -->
        <div v-if="stab" class="flex items-center gap-2 text-sm">
          <span class="h-2.5 w-2.5 shrink-0 rounded-full" :class="stabClass" />
          <span class="text-content">{{ stabText }}</span>
        </div>
        <p v-if="stab?.recentReset" class="text-sm font-semibold text-status-warn">
          {{ $t('plugins.sctCollimation.stability.reset') }}
        </p>
      </section>

      <img
        v-if="status?.frameNo"
        :src="previewUrl"
        class="w-full rounded-control border border-line bg-black"
        :alt="$t('plugins.sctCollimation.preview')"
      />

      <section class="grid grid-cols-2 gap-2">
        <div class="tns-card">
          <p class="text-xs text-content-muted">{{ $t('plugins.sctCollimation.coma') }}</p>
          <p class="text-lg font-semibold text-content">{{ fmtComa(status) }}</p>
          <p v-if="isNum(status?.comaToleranceArcsec)" class="text-xs text-content-muted">
            {{ $t('plugins.sctCollimation.tol') }} {{ fmtNum(status.comaToleranceArcsec, 2) }}″
          </p>
        </div>
        <div class="tns-card">
          <p class="text-xs text-content-muted">{{ $t('plugins.sctCollimation.tilt') }}</p>
          <p class="text-lg font-semibold text-content">
            {{ fmtLen(status?.focalPlaneTiltMrad, 'mrad', status?.toleranceMrad) }}
          </p>
          <p v-if="isNum(status?.toleranceMrad)" class="text-xs text-content-muted">
            {{ $t('plugins.sctCollimation.tol') }} {{ fmtNum(status.toleranceMrad, 1) }} mrad
          </p>
        </div>
        <div class="tns-card">
          <p class="text-xs text-content-muted">{{ $t('plugins.sctCollimation.comaFree') }}</p>
          <p class="text-lg font-semibold text-content">
            {{
              isNum(status?.comaToleranceUm) && !isNum(status?.comaFreeToleranceMM)
                ? $t('plugins.sctCollimation.comaFreeNone')
                : fmtLen(status?.comaFreePointMM, 'mm', status?.comaFreeToleranceMM)
            }}
          </p>
        </div>
        <div class="tns-card">
          <p class="text-xs text-content-muted">{{ $t('plugins.sctCollimation.fieldAstig') }}</p>
          <p class="text-lg font-semibold text-content">
            {{ fmtUm(diag?.fieldAstigmatismCornerUm, diag?.fieldAstigmatismToleranceUm) }}
          </p>
        </div>
        <div class="tns-card">
          <p class="text-xs text-content-muted">{{ $t('plugins.sctCollimation.constantAstig') }}</p>
          <p class="text-lg font-semibold text-content">{{ fmtAstig(diag) }}</p>
        </div>
        <div class="tns-card">
          <p class="text-xs text-content-muted">{{ $t('plugins.sctCollimation.sideDiff') }}</p>
          <p class="text-lg font-semibold" :class="sideDiffWarn ? 'text-status-warn' : 'text-content'">
            {{ fmtSideDiff(diag) }}
          </p>
          <p class="text-xs text-content-muted">{{ $t('plugins.sctCollimation.sideDiffHint') }}</p>
        </div>
      </section>

      <section v-if="status?.tips?.length" class="tns-card space-y-2">
        <h2 class="font-semibold text-content">{{ $t('plugins.sctCollimation.assistant') }}</h2>
        <div v-for="tip in status.tips" :key="tip.index" class="flex items-start gap-2">
          <span
            class="mt-1.5 h-2.5 w-2.5 shrink-0 rounded-full"
            :class="tip.level === 'warn' ? 'bg-status-warn' : tip.level === 'info' ? 'bg-accent-action' : 'bg-status-ok'"
          />
          <p class="flex-1 text-sm text-content">
            <b>{{ areaText(tip.area) }}:</b> {{ tipText(tip) }}
          </p>
          <button
            v-if="tip.actionLabel"
            class="tns-btn-secondary w-auto! min-h-touch px-3 text-sm"
            :disabled="store.pending"
            @click="store.applyTip(tip.index)"
          >
            {{ actionText(tip) }}
          </button>
        </div>
      </section>

      <section
        v-for="part in parts"
        v-show="part.key !== 'tilter' || status?.advice?.tilter"
        :key="part.key"
        class="tns-card space-y-2"
      >
        <h2 class="font-semibold text-content">{{ $t(`plugins.sctCollimation.${part.key}`) }}</h2>
        <p class="text-xs text-content-muted">{{ $t(`plugins.sctCollimation.${part.key}Hint`) }}</p>
        <div v-if="!status?.advice" class="text-sm text-content-muted">{{ $t('plugins.sctCollimation.measuring') }}</div>
        <div
          v-for="s in status?.advice?.[part.key] ?? []"
          :key="s.label"
          class="grid grid-cols-[2rem_5rem_7rem_1fr] items-center gap-2"
        >
          <span class="text-lg font-bold text-content">{{ s.label }}</span>
          <span class="text-lg font-semibold" :class="s.quiet ? 'text-content-muted' : 'text-content'">
            {{ s.quiet ? '≈ 0°' : fmtDeg(s.deg) }}
          </span>
          <span class="text-sm text-content">{{ s.quiet ? '' : direction(s.deg) }}</span>
          <span class="text-xs text-content-muted">{{ isNum(s.errDeg) ? `± ${fmtNum(s.errDeg, 1)}°` : '' }}</span>
        </div>
      </section>

      <section class="tns-card space-y-2">
        <h2 class="font-semibold text-content">{{ $t('plugins.sctCollimation.capture') }}</h2>
        <div class="grid grid-cols-2 gap-2 sm:grid-cols-4">
          <label class="text-sm text-content-muted">
            {{ $t('plugins.sctCollimation.defocus') }}
            <input v-model.number="form.defocusMM" type="number" step="0.1" class="tns-input w-full" />
          </label>
          <label class="text-sm text-content-muted">
            {{ $t('plugins.sctCollimation.exposure') }}
            <input v-model.number="form.exposureSeconds" type="number" step="0.5" class="tns-input w-full" />
          </label>
          <label class="text-sm text-content-muted">
            {{ $t('plugins.sctCollimation.binning') }}
            <select v-model.number="form.binning" class="tns-input w-full">
              <option v-for="b in [1, 2, 3, 4]" :key="b" :value="b">{{ b }}×{{ b }}</option>
            </select>
          </label>
          <label class="text-sm text-content-muted">
            {{ $t('plugins.sctCollimation.workflow') }}
            <select v-model.number="form.workflow" class="tns-input w-full">
              <option :value="0">{{ $t('plugins.sctCollimation.wfAuto') }}</option>
              <option :value="1">{{ $t('plugins.sctCollimation.wfManual') }}</option>
            </select>
          </label>
        </div>
        <details class="pt-1">
          <summary class="cursor-pointer text-sm text-content-muted">
            {{ $t('plugins.sctCollimation.overrideTitle') }}
          </summary>
          <p class="text-xs text-content-muted py-1">{{ $t('plugins.sctCollimation.overrideHint') }}</p>
          <div class="grid grid-cols-2 gap-2 sm:grid-cols-4">
            <label class="text-sm text-content-muted">
              {{ $t('plugins.sctCollimation.focalLength') }}
              <input v-model.number="form.focalLengthOverride" type="number" step="1" min="0" class="tns-input w-full" />
            </label>
            <label class="text-sm text-content-muted">
              {{ $t('plugins.sctCollimation.fRatio') }}
              <input v-model.number="form.fRatioOverride" type="number" step="0.01" min="0" class="tns-input w-full" />
            </label>
            <label class="text-sm text-content-muted">
              {{ $t('plugins.sctCollimation.pixelSize') }}
              <input v-model.number="form.pixelSizeOverride" type="number" step="0.01" min="0" class="tns-input w-full" />
            </label>
            <label class="text-sm text-content-muted">
              {{ $t('plugins.sctCollimation.reducerFactor') }}
              <input v-model.number="form.reducerFactor" type="number" step="0.01" min="0.3" class="tns-input w-full" />
            </label>
          </div>
        </details>
        <button
          class="tns-btn-primary w-auto! min-h-touch px-4"
          :disabled="store.pending"
          @click="store.saveSettings({ ...form })"
        >
          {{ $t('plugins.sctCollimation.save') }}
        </button>
      </section>
    </template>
  </div>
</template>

<script setup>
import { computed, onMounted, onUnmounted, reactive, ref, watch } from 'vue';
import { useI18n } from 'vue-i18n';
import { useCollimationStore } from '../store/collimationStore';
import { collimationClient, getPort, setPort } from '../utils/collimationClient';

const { t, te, locale } = useI18n();
const store = useCollimationStore();
const status = computed(() => store.status);
const diag = computed(() => status.value?.diagnostics ?? null);
const port = ref(getPort());
const form = reactive({
  defocusMM: 4,
  exposureSeconds: 2,
  binning: 2,
  workflow: 0,
  focalLengthOverride: 0,
  fRatioOverride: 0,
  pixelSizeOverride: 0,
  reducerFactor: 1,
});
const parts = [{ key: 'secondary' }, { key: 'tilter' }];
// the plugin's mirror-shift tip appears above this coma difference between the focus sides (tolerances)
const MIRROR_SHIFT_TOL = 0.75;

const previewUrl = computed(() => collimationClient.previewUrl(status.value?.frameNo ?? 0));
// axios error: prefer the plugin's own message ({ ok: false, error })
const errorText = computed(() => store.error?.response?.data?.error ?? store.error?.message ?? String(store.error));

watch(
  () => store.settings,
  (s) => {
    if (s) {
      Object.assign(form, {
        defocusMM: s.defocusMM,
        exposureSeconds: s.exposureSeconds,
        binning: s.binning ?? 2,
        workflow: s.workflow ?? 0,
        focalLengthOverride: s.focalLengthOverride ?? 0,
        fRatioOverride: s.fRatioOverride ?? 0,
        pixelSizeOverride: s.pixelSizeOverride ?? 0,
        reducerFactor: s.reducerFactor ?? 1,
      });
    }
  },
  { immediate: true }
);

const wf = computed(() => status.value?.workflow ?? null);
const stab = computed(() => status.value?.stability ?? null);
const isAuto = computed(() => (wf.value ? wf.value.mode === 'auto' : (store.settings?.workflow ?? 0) === 0));
const workflowValue = computed(() => (isAuto.value ? 0 : 1));
const workflowOptions = [
  { value: 0, label: 'wfAuto' },
  { value: 1, label: 'wfManual' },
];
function setWorkflow(value) {
  form.workflow = value;
  store.saveSettings({ workflow: value });
}
const progressPct = computed(() => {
  const p = wf.value?.progress;
  return p && p.total ? Math.min(100, (100 * (p.done ?? 0)) / p.total) : 0;
});
const phaseHead = computed(() => {
  const w = wf.value;
  if (!w || w.mode !== 'auto') return t('plugins.sctCollimation.phase.manual');
  if (w.phase === 'measure')
    return t('plugins.sctCollimation.phase.measure', { done: w.progress?.done ?? 0, total: w.progress?.total ?? '…' });
  return t('plugins.sctCollimation.phase.adjust');
});
const phaseSub = computed(() => {
  const w = wf.value;
  if (!w || w.mode !== 'auto') return t('plugins.sctCollimation.phase.manualSub');
  if (w.phase === 'measure') return t('plugins.sctCollimation.phase.measureSub');
  if (w.refining) return t('plugins.sctCollimation.phase.refining');
  return t('plugins.sctCollimation.phase.adjustSub', { focus: fmtFocus((w.home ?? 1) * (w.distanceMM ?? 0)) });
});
const stabClass = computed(() =>
  stab.value?.state === 'disturbed' ? 'bg-status-warn' : stab.value?.state === 'settling' ? 'bg-accent-action' : 'bg-status-ok'
);
const stabText = computed(() => {
  const s = stab.value;
  if (!s) return '';
  if (s.state === 'disturbed') {
    const detail =
      s.reason === 'shift'
        ? t('plugins.sctCollimation.stability.shift', { a: fmtNum(s.shiftArcsec ?? 0, 1) })
        : s.reason === 'smear'
          ? t('plugins.sctCollimation.stability.smear')
          : '';
    return t('plugins.sctCollimation.stability.disturbed') + (detail ? ` (${detail})` : '');
  }
  if (s.state === 'settling') return t('plugins.sctCollimation.stability.settling', { n: s.settled ?? 0, m: s.needed ?? 0 });
  return t('plugins.sctCollimation.stability.stable');
});

// Tip texts: translated here from tip.id + tip.params (plugins.sctCollimation.tips.<id>); texts with a condition
// have variants: .out/.in by params.outwards, .edge/.plain by params.edge, .shift/.plain by params.shift (the
// locale files are generated from the plugin's own texts). Unknown ids (newer plugin) fall back to the plugin's own
// text, which comes in de or en.
const CONDITION = { 'optics.fieldAstig': 'edge', 'optics.fieldComa': 'edge', 'optics.mirrorShift': 'shift' };
const truthy = (v) => (typeof v === 'string' ? v.length > 0 : !!v);
function tipKey(tip) {
  const p = tip.params ?? {};
  let key = `plugins.sctCollimation.tips.${tip.id}`;
  if (typeof p.outwards === 'boolean') key += p.outwards ? '.out' : '.in';
  else if (CONDITION[tip.id]) key += truthy(p[CONDITION[tip.id]]) ? `.${CONDITION[tip.id]}` : '.plain';
  return key;
}
function tipText(tip) {
  if (!tip.id) return tip.text;
  const key = tipKey(tip);
  return te(key) || te(key, 'en') ? t(key, tip.params ?? {}) : tip.text;
}
function areaText(area) {
  const key = `plugins.sctCollimation.areas.${area}`;
  return te(key) || te(key, 'en') ? t(key) : area;
}
function actionText(tip) {
  return t(tip.id === 'meas.single' ? 'plugins.sctCollimation.otherSide' : 'plugins.sctCollimation.apply');
}
function typeText(type) {
  const key = `plugins.sctCollimation.types.${type}`;
  return te(key) || te(key, 'en') ? t(key) : type;
}
// the plugin formats numbers in the requested language: reconnect when the TNS language changes
watch(locale, () => store.relang());

function savePort() {
  setPort(port.value);
  store.attach();
}

// the plugin sends null for values it cannot compute (e.g. no donuts yet, or only one focus side)
const isNum = (v) => typeof v === 'number' && Number.isFinite(v);

function src(source) {
  return t(`plugins.sctCollimation.sources.${source}`);
}
// decimal comma for German, like the plugin's own texts
function fmtNum(v, digits) {
  const s = Number(v).toFixed(digits);
  return String(locale.value ?? '').toLowerCase().startsWith('de') ? s.replace('.', ',') : s;
}
function fmtFocus(mm) {
  if (!isNum(mm)) return '–';
  return `${mm > 0 ? '+' : mm < 0 ? '−' : '±'}${fmtNum(Math.abs(mm), 2)} mm`;
}
function fmtLen(v, unit, tol) {
  if (!isNum(v?.length)) return '–';
  return `${fmtNum(v.length, 2)} ${unit}${isNum(tol) && v.length < tol ? ' ✓' : ''}`;
}
function fmtUm(v, tol) {
  if (!isNum(v)) return '–';
  return `${fmtNum(v, 1)} µm${isNum(tol) && v < tol ? ' ✓' : ''}`;
}
function fmtDeg(deg) {
  if (!isNum(deg)) return '–';
  const a = Math.abs(deg);
  return `${fmtNum(a, a < 10 ? 1 : 0)}°`;
}
// coma as the length of the coma flare in arcsec (comparable with the seeing), with its tolerance
function fmtComa(st) {
  if (!isNum(st?.comaArcsec)) return '–';
  const ok = isNum(st.comaToleranceArcsec) && st.comaArcsec < st.comaToleranceArcsec;
  return `${fmtNum(st.comaArcsec, 2)}″${ok ? ' ✓' : ''}`;
}
// constant astigmatism (pinched optics): only when clearly above its error and above half its tolerance (a quarter
// of the blur budget), as in the plugin's panel
function fmtAstig(d) {
  if (!isNum(d?.constantAstigmatismUm)) return '–';
  const floor = isNum(d.constantAstigmatismToleranceUm) ? d.constantAstigmatismToleranceUm / 2 : 1.3;
  if (d.constantAstigmatismUm < Math.max(4 * (d.constantAstigmatismErrUm ?? 0), floor)) return '≈ 0';
  return `${fmtNum(d.constantAstigmatismUm, 1)} µm`;
}
// coma difference between the focus sides (mirror shift), with the image shift between them
const sideDiffWarn = computed(() => isNum(diag.value?.sideComaDifferenceTol) && diag.value.sideComaDifferenceTol > MIRROR_SHIFT_TOL);
function fmtSideDiff(d) {
  if (!isNum(d?.sideComaDifferenceTol)) return '–';
  const shift = isNum(d.sideShiftArcsec) ? ` · ${fmtNum(d.sideShiftArcsec, 0)}″` : '';
  return `${fmtNum(d.sideComaDifferenceTol, 2)}×${shift}`;
}
// Positive degrees = tighten (clockwise).
function direction(deg) {
  return deg > 0 ? t('plugins.sctCollimation.screwIn') : t('plugins.sctCollimation.screwOut');
}

onMounted(() => store.attach());
onUnmounted(() => store.detach());
</script>
