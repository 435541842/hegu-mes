<script setup lang="ts">
import { ref, nextTick } from 'vue';
import QRCode from 'qrcode';
import { date, request, terminal, type Row } from './api';
import CameraScan from './CameraScan.vue';
const props = defineProps<{ paired?: Row; offline: boolean; last?: Row }>();
const emit = defineEmits(['back', 'reload']);
const mode = ref('扫码枪'),
  reference = ref(''),
  scan = ref(''),
  note = ref(''),
  image = ref(''),
  trial = ref(''),
  error = ref(''),
  result = ref(''),
  busy = ref(false),
  input = ref<HTMLInputElement>();
async function save(failure = false) {
  if (!props.paired || busy.value || props.offline) return;
  busy.value = true;
  error.value = '';
  result.value = '';
  const { line, device } = props.paired;
  const start = !trial.value,
    id = crypto.randomUUID();
  try {
    const r = await request(
      'actions/' + (start ? 'scannerStart' : 'scannerFinish'),
      {
        line,
        device,
        terminal,
        id,
        mode: mode.value,
        reference: reference.value,
        trial: trial.value,
        scan: failure ? '' : scan.value,
        note: note.value,
      },
    );
    if (!r.ok || r.id !== id) throw Error('回执未确认，请刷新核对联调记录');
    if (start) {
      image.value = reference.value
        ? ''
        : await QRCode.toDataURL(r.expected, { width: 360, margin: 4 });
      trial.value = id;
    } else {
      result.value = r.passed
        ? '回扫一致，联调通过'
        : '联调未通过，请排查后重测';
      trial.value = '';
      scan.value = '';
      note.value = '';
      image.value = '';
    }
    emit('reload');
  } catch (e: any) {
    error.value = e.message;
  } finally {
    busy.value = false;
    await nextTick();
    input.value?.focus();
  }
}
</script>
<template>
  <section class="station-test">
    <div class="spread">
      <h1>扫码联调</h1>
      <button class="btn" @click="emit('back')">返回投料</button>
    </div>
    <div class="card padded">
      <h2>
        {{ paired ? paired.line + ' 号线 · ' + paired.device : '本机未配对' }}
      </h2>
      <p>联调只记录读码结果，不投料、不扣库存。请使用实际设备测试。</p>
      <p class="warning" v-if="offline">请连接厂内网络后再试</p>
      <p v-if="!paired">
        请管理员在产线配置中生成配对码，并在本机完成设备配对。
      </p>
      <template v-else>
        <p class="latest" v-if="last">
          最近测试 · {{ last.mode }} ·
          {{ date(last.finished || last.started) }} ·
          {{ last.passed ? '通过' : last.note || '未完成' }}
        </p>
        <p
          v-if="result"
          role="status"
          :class="{ warning: result.includes('未通过') }"
        >
          {{ result }}
        </p>
        <form v-if="!trial" @submit.prevent="save()">
          <label
            >读码设备<select v-model="mode">
              <option>扫码枪</option>
              <option>相机</option>
            </select></label
          >
          <label
            >实物样本批号（可选）<input
              v-model.trim="reference"
              placeholder="留空生成一次性测试二维码"
              maxlength="80"
          /></label>
          <button class="primary" :disabled="busy || offline">开始联调</button>
        </form>
        <template v-else>
          <div v-if="image" class="sample">
            <img :src="image" alt="测试二维码" /><a
              :href="image"
              download="MES-test.png"
              >下载测试码，在另一台设备上展示</a
            >
          </div>
          <p>
            请在 15 分钟内用{{ mode }}回扫{{
              reference ? '实物标签' : '测试码'
            }}。
          </p>
          <form @submit.prevent="save()">
            <CameraScan
              v-if="mode === '相机'"
              trial
              :disabled="busy || offline"
              @read="(code) => (scan = code)"
            />
            <input
              ref="input"
              v-model="scan"
              :readonly="mode === '相机'"
              autocomplete="off"
              spellcheck="false"
              placeholder="等待读码"
              aria-label="回扫内容"
            />
            <button class="primary" :disabled="busy || offline || !scan">
              核对读码
            </button>
          </form>
          <form class="fault" @submit.prevent="save(true)">
            <input
              placeholder="无法识读时填写故障现象"
              maxlength="200"
              v-model.trim="note"
            />
            <button class="btn" :disabled="busy || offline || !note">
              登记失败
            </button>
            <button
              class="link"
              type="button"
              :disabled="busy"
              @click="
                trial = '';
                note = '';
                scan = '';
                error = '';
              "
            >
              重新开始
            </button>
          </form>
        </template>
      </template>
      <p v-if="error" role="alert" class="warning">{{ error }}</p>
    </div>
  </section>
</template>
<style scoped>
.station-test {
  max-width: 620px;
  margin: auto;
}
.card {
  margin-top: 16px;
}
p {
  font-size: 14px;
  line-height: 1.6;
}
h1 {
  font-size: 22px;
}
form,
label {
  display: grid;
  gap: 10px;
  font-size: 14px;
}
form {
  gap: 16px;
}
input,
select,
button {
  min-height: 46px;
}
.sample {
  display: grid;
  justify-items: center;
  font-size: 14px;
}
.sample img {
  width: min(210px, 100%);
}
.latest {
  padding: 10px;
  background: #edf5f7;
  border-radius: 8px;
}
.fault {
  border-top: 1px solid #dae4ed;
  margin-top: 18px;
  padding-top: 18px;
}
</style>
