<script setup lang="ts">
import { ref, onBeforeUnmount, onMounted } from 'vue';
import { Camera } from 'lucide-vue-next';
defineProps<{ disabled: boolean; trial?: boolean; lookup?: boolean }>();
const emit = defineEmits<{ read: [code: string] }>();
const dialog = ref<HTMLDialogElement>(),
  video = ref<HTMLVideoElement>(),
  error = ref('');
let generation = 0,
  timer = 0,
  stream: MediaStream | undefined;
function close() {
  generation++;
  clearTimeout(timer);
  stream?.getTracks().forEach((t) => t.stop());
  stream = undefined;
  if (video.value) video.value.srcObject = null;
  dialog.value?.close();
}
function hide() {
  if (document.hidden) close();
}
onMounted(() => document.addEventListener('visibilitychange', hide));
onBeforeUnmount(() => {
  close();
  document.removeEventListener('visibilitychange', hide);
});
async function start() {
  error.value = '';
  if (!navigator.mediaDevices?.getUserMedia) {
    error.value = '请使用支持摄像头的 HTTPS 浏览器，或改用扫码枪、手输。';
    return;
  }
  const token = ++generation;
  const v = video.value!;
  dialog.value!.showModal();
  try {
    const media = await navigator.mediaDevices.getUserMedia({
      audio: false,
      video: { facingMode: { ideal: 'environment' }, width: { ideal: 1280 } },
    });
    if (token !== generation) {
      media.getTracks().forEach((t) => t.stop());
      return;
    }
    stream = media;
    v.srcObject = media;
    const [{ decode }] = await Promise.all([import('./decode'), v.play()]);
    const canvas = document.createElement('canvas');
    const ctx = canvas.getContext('2d', { willReadFrequently: true })!;
    // Retry from another orientation if the same code stays in view.
    let attempts = 0;
    function scan() {
      if (token !== generation) return;
      if (v.readyState >= 2 && v.videoWidth) {
        const scale = Math.min(1, 960 / Math.max(v.videoWidth, v.videoHeight));
        const w = (canvas.width = Math.round(v.videoWidth * scale)),
          h = (canvas.height = Math.round(v.videoHeight * scale));
        if (attempts++ % 2 === 1) ctx.setTransform(-1, 0, 0, -1, w, h);
        else ctx.resetTransform();
        ctx.drawImage(v, 0, 0, w, h);
        const code = decode(ctx.getImageData(0, 0, w, h));
        if (code) {
          close();
          if (code.length > 200 || /[\r\n]/.test(code))
            error.value = '批号格式异常，请检查物料标签。';
          else emit('read', code);
          return;
        }
      }
      timer = window.setTimeout(scan, 220);
    }
    scan();
  } catch {
    if (token !== generation) return;
    close();
    error.value = '相机不可用，请检查授权或改用扫码枪、手输。';
  }
}
</script>
<template>
  <button type="button" class="btn" :disabled="disabled" @click="start">
    <Camera :size="16" />相机扫码
  </button>
  <p v-if="error" role="alert" class="warning">{{ error }}</p>
  <dialog ref="dialog" aria-label="相机扫码" @cancel.prevent="close">
    <h2>
      {{
        lookup ? '扫描单号或批号' : trial ? '对准测试码' : '对准单个物料条码'
      }}
    </h2>
    <video ref="video" muted playsinline></video>
    <p>
      {{
        lookup
          ? '先核对扫码结果，再选择作业。'
          : trial
            ? '识别后请核对测试结果。'
            : '识别后请核对批号，再点确认投料。'
      }}
    </p>
    <button type="button" class="btn" @click="close">关闭相机</button>
  </dialog>
</template>
<style scoped>
dialog {
  border: 0;
  border-radius: 16px;
  width: min(92vw, 480px);
  padding: 18px;
}
dialog::backdrop {
  background: #0b203cbf;
}
video {
  width: 100%;
  max-height: 56vh;
  background: #0b203c;
  margin-top: 12px;
  border-radius: 10px;
}
</style>
