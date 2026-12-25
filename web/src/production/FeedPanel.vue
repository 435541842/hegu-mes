<script setup lang="ts">
import { ref, defineAsyncComponent } from 'vue';
const WeighingPanel = defineAsyncComponent(() => import('./WeighingPanel.vue'));
const precision = ref(false);
import { ScanLine } from 'lucide-vue-next';
import CameraScan from '../CameraScan.vue';
import type { Row } from '../api';
import type { useFeed } from './useFeed';
const props = defineProps<{
  controller: ReturnType<typeof useFeed>;
  batch: string;
  busy: boolean;
  wrongLine: boolean;
  deviceFault: boolean;
  qualityWarning: string;
  cameraKey: string;
  device: string;
  offline: boolean;
  canScan: boolean;
  pendingCount: number;
  myGrants: Row[];
  stopped: string[];
}>();
defineEmits<{ report: [] }>();
const {
  barcode,
  scan,
  failed,
  feedMsg,
  uncertain,
  feed,
  gunMode,
  largeScan,
  recentScans,
  scanClock,
  remaining,
  grantTime,
  toggleGun,
} = props.controller;
</script>
<template>
  <div v-if="canScan" class="tools tabs" aria-label="投料方式">
    <button
      type="button"
      :class="precision ? 'btn' : 'primary'"
      :aria-pressed="!precision"
      :disabled="busy || !!uncertain"
      @click="precision = false"
    >
      整包扫码
    </button>
    <button
      type="button"
      :class="precision ? 'primary' : 'btn'"
      :aria-pressed="precision"
      :disabled="offline || busy || !!uncertain"
      @click="precision = true"
    >
      精密称量
    </button>
  </div>
  <CameraScan
    :key="cameraKey"
    :disabled="busy || !!uncertain || !!deviceFault || wrongLine"
    @read="
      (code) => {
        barcode = code;
        feedMsg = '已识别 ' + code + '，请核对后确认投料';
        failed = false;
      }
    "
  />
  <form
    class="scanform"
    :class="{ rejected: failed && feedMsg }"
    @submit.prevent="!precision && feed()"
  >
    <div
      role="status"
      aria-live="assertive"
      :class="['scanresult', failed ? 'fail' : '']"
      v-if="feedMsg"
    >
      {{ failed ? (uncertain ? '请勿重扫 · ' : '暂停投料 · ') : ''
      }}{{ feedMsg }}
    </div>
    <div class="row">
      <ScanLine :size="26" /><input
        ref="scan"
        v-model="barcode"
        :inputmode="gunMode ? 'none' : 'text'"
        :readonly="busy || !!uncertain"
        enterkeyhint="send"
        autocapitalize="off"
        spellcheck="false"
        autocomplete="off"
        placeholder="扫描物料批号，或手动输入"
        required
      /><button
        v-if="!precision"
        class="primary"
        :disabled="
          busy || !!deviceFault || !!qualityWarning || !!uncertain || wrongLine
        "
      >
        确认投料
      </button>
    </div>
    <small v-if="!precision"
      >每次扫码计 1 袋、1 卷或 1 桶。扫码枪请启用回车。当前设备
      {{ device }}</small
    >
    <div class="row grantstrip" v-if="offline">
      <b v-if="!myGrants.length">本机无离线授权</b>
      <span v-for="g in myGrants" :key="g.id"
        >{{ g.a.lot }} ·
        {{
          g.blocked || stopped.includes(g.id)
            ? '已停用'
            : g.cutoff
              ? '授权已截止，停止投料'
              : Date.parse(g.expires) <= scanClock
                ? '已过期'
                : '可扫 ' + remaining(g) + ' 件 · ' + grantTime(g)
        }}
      </span>
    </div>
  </form>
  <p v-if="precision && offline" class="warning">
    精密称量需要厂内联网，请恢复连接后重新核对。
  </p>
  <WeighingPanel
    v-if="precision && !offline && canScan"
    :key="JSON.stringify([batch, device, barcode.trim()])"
    :batch="batch"
    :device="device"
    :lot="barcode.trim()"
    :locked="
      busy || wrongLine || deviceFault || !!qualityWarning || !!uncertain
    "
    @submit="feed"
  />

  <div v-if="canScan && largeScan" class="spread gun">
    <b
      >{{ device }} · {{ offline ? '离线' : '在线' }} · 待上传
      {{ pendingCount }} 笔</b
    >
    <button
      class="btn"
      @click="$emit('report')"
      :disabled="busy || !!uncertain || !!barcode"
    >
      本批报工
    </button>
  </div>
  <div class="spread gun">
    <button class="link" @click="toggleGun" :aria-pressed="gunMode">
      {{ gunMode ? '扫码枪模式 · 切换手输' : '手输模式 · 切换扫码枪' }}</button
    ><small>{{ busy ? '正在核对，请稍候' : '等回执后再扫下一件' }}</small>
  </div>
  <div class="recent-scans" v-if="recentScans.length">
    <small>本次操作 · 最近扫码结果</small>
    <div class="spread" v-for="r in recentScans" :key="r.id">
      <small>{{ r.time }}</small
      ><b>{{ r.lot }}</b
      ><span :class="r.failed ? 'dangertext' : ''">{{ r.status }}</span>
    </div>
  </div>
</template>
