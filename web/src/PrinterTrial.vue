<script setup lang="ts">
import { ref } from 'vue';
import CameraScan from './CameraScan.vue';
import QRCode from 'qrcode';
import { request, terminal, type Row } from './api';
const props = defineProps<{ printer: Row; device: string; offline: boolean }>();
const emit = defineEmits(['reload', 'close']);
const trial = ref(''),
  image = ref(''),
  scan = ref(''),
  note = ref(''),
  failed = ref(false),
  busy = ref(false),
  error = ref('');
function print() {
  window.print();
}
async function save() {
  if (busy.value || props.offline) return;
  busy.value = true;
  error.value = '';
  try {
    const id = crypto.randomUUID();
    const r = await request(
      'actions/' + (trial.value ? 'trialFinish' : 'trialStart'),
      {
        id,
        terminal,
        device: props.device,
        printer: props.printer.name,
        revision: props.printer.revision,
        trial: trial.value,
        scan: scan.value,
        passed: !failed.value,
        note: note.value,
      },
    );
    if (!r.ok || r.id !== id) throw Error('试打回执未确认');
    if (!trial.value) {
      image.value = await QRCode.toDataURL(r.token, { width: 300, margin: 4 });
      trial.value = id;
    } else emit('close');
    emit('reload');
  } catch (e: any) {
    error.value = e.message;
  } finally {
    busy.value = false;
  }
}
</script>
<template>
  <Teleport to="body">
    <div class="overlay trial">
      <form class="dialog card" @submit.prevent="save">
        <h2>打印机联调 · {{ printer.name }}</h2>
        <p>
          在系统打印窗口手动选择对应设备，使用试验标签。此操作不计入业务出标数量。
        </p>
        <template v-if="trial">
          <div class="sticker">
            <img :src="image" alt="试打二维码" />
            <div>
              <b>试打专用 · 禁止贴箱</b>
              <p>{{ printer.name }}</p>
              <small>{{ trial.slice(0, 8) }}</small>
            </div>
          </div>
          <button
            type="button"
            class="btn"
            :disabled="offline || busy"
            @click="print"
          >
            打印测试标签
          </button>
          <label
            >实测结果<select v-model="failed">
              <option :value="false">纸面清晰，回扫验证</option>
              <option :value="true">未出标或无法识读</option>
            </select></label
          >
          <label v-if="failed"
            >故障说明<input required v-model="note" maxlength="200"
          /></label>
          <label v-else
            >回扫纸面二维码<input
              v-model.trim="scan"
              required
              autocomplete="off"
              placeholder="15 分钟内在此扫码"
          /></label>
          <CameraScan
            v-if="!failed"
            trial
            :disabled="busy || offline"
            @read="(code) => (scan = code)"
          />
          <p>
            请核对实际出标设备和纸面质量。试打失败后可在设备编辑中登记停用。
          </p>
        </template>
        <p v-if="error" class="dangertext">{{ error }}</p>
        <div class="tools end">
          <button
            type="button"
            class="btn"
            :disabled="busy"
            @click="emit('close')"
          >
            关闭
          </button>
          <button :disabled="offline || busy" class="primary">
            {{ trial ? '登记试打结果' : '生成试打标签' }}
          </button>
        </div>
      </form>
    </div>
  </Teleport>
</template>
<style scoped>
.sticker {
  margin: 16px 0;
  border: 1px dashed #a3b1ba;
  padding: 8px;
  overflow-wrap: anywhere;
}
.sticker img {
  width: 124px;
}
@media print {
  .sticker {
    margin: 0;
    border: none;
    color: black;
  }
  .sticker img {
    width: 30mm;
  }
  .sticker p,
  .sticker small {
    color: black;
  }
  .dialog {
    width: 100%;
    max-height: none;
    overflow: visible;
  }
}
</style>
