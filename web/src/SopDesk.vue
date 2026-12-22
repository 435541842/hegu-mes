<script setup lang="ts">
import { ref, computed, watch, onMounted, onUnmounted } from 'vue';
import {
  BookOpenCheck,
  ScanLine,
  ChevronRight,
  Check,
  RefreshCw,
  Download,
  Plus,
  FileCheck2,
  ListChecks,
  HardDrive,
} from 'lucide-vue-next';
import QRCode from 'qrcode';
import { request, db, date, type Row } from './api';
const props = defineProps<{
  session: Row;
  onsite: boolean;
  offline: boolean;
  device: string;
  pairedLine?: number;
  shortcut?: Row;
}>();
const emit = defineEmits(['toast', 'back']);
const tab = ref(
  props.shortcut?.doc ? 'library' : props.shortcut?.tab || 'work',
);
const data = ref<Row>({}),
  current = ref<Row>(),
  run = ref<Row>(),
  editor = ref<Row>();
const line = ref<number>(props.pairedLine || 0),
  batch = ref(props.shortcut?.batch || ''),
  q = ref(''),
  scan = ref('');
const note = ref(''),
  error = ref(''),
  busy = ref(false),
  media = ref(''),
  qr = ref('');
const copies = ref<Row[]>([]),
  cursors = ref<number[]>([]),
  file = ref<File>();
const can = computed(() => data.value.permissions || {});
const context = computed(() =>
  props.pairedLine ? props.device : props.shortcut?.device || '',
);
const tabs = computed(() => [
  { key: 'work', name: '现场执行', icon: ListChecks },
  { key: 'library', name: '指导书库', icon: BookOpenCheck },
  ...(can.value.first
    ? [{ key: 'first', name: '首件复核', icon: FileCheck2 }]
    : []),
  ...(props.onsite
    ? [{ key: 'local', name: '离线副本', icon: HardDrive }]
    : []),
]);
const rows = computed<Row[]>(() =>
  tab.value === 'local'
    ? copies.value.map((x) => x.work)
    : tab.value === 'library'
      ? data.value.items?.slice(0, 20) || []
      : tab.value === 'first'
        ? data.value.pending || []
        : data.value.work || [],
);
const stations = computed(() => [
  ...new Set<string>(
    (data.value.stations || [])
      .filter((s: Row) => s.line === editor.value?.line)
      .map((s: Row) => s.station),
  ),
]);
const title = (x: Row) =>
  x.withdraw
    ? '停用 · ' + x.status
    : x.live
      ? '现行'
      : x.status === '批准'
        ? '历史版'
        : x.status;
const key = (x: Row) => [x.doc || x.id, x.batch, x.device, x.subject].join('/');
const signed = computed(() =>
  run.value?.state !== '退回' ? run.value?.step || 0 : 0,
);
let seq = 0,
  retry: Row | undefined;
function clear() {
  seq++;
  current.value = run.value = editor.value = file.value = undefined;
  note.value = error.value = qr.value = '';
  retry = undefined;
  URL.revokeObjectURL(media.value);
  media.value = '';
}
function display(d: Row, r?: Row) {
  current.value = d;
  run.value = r;
  if (d.media) {
    const binary = atob(d.media);
    const bytes = Uint8Array.from(binary, (c) => c.charCodeAt(0));
    media.value = URL.createObjectURL(new Blob([bytes], { type: d.mime }));
  }
  const ticket = seq;
  QRCode.toDataURL('SOP-' + d.id, { width: 160, margin: 1 }).then((x) => {
    if (ticket === seq) qr.value = x;
  });
}
async function readLocal() {
  const item = await (await db).get('cache', 'sopCopies');
  if (
    item?.scope === props.session.offlineScope &&
    item?.copies?.some((x: Row) => x.expires <= Date.now())
  ) {
    item.copies = item.copies.filter((x: Row) => x.expires > Date.now());
    await (await db).put('cache', item, 'sopCopies');
  }
  copies.value =
    props.onsite && item?.scope && item.scope === props.session.offlineScope
      ? item.copies.filter(
          (x: Row) =>
            x.expires > Date.now() &&
            (!props.pairedLine ||
              (x.work.line === props.pairedLine &&
                x.work.device === props.device)),
        )
      : [];
}
async function cache(save: boolean) {
  try {
    await readLocal();
    const list = save
      ? [
          {
            doc: current.value,
            work: { ...run.value, expires: Date.now() + 8 * 3600000 },
          },
          ...copies.value.filter((x) => key(x.work) !== key(run.value!)),
        ].slice(0, 6)
      : [];
    const record = {
      scope: props.session.offlineScope,
      copies: list.map((x) => ({ ...x, expires: x.work.expires })),
    };
    await (
      await db
    ).put('cache', JSON.parse(JSON.stringify(record)), 'sopCopies');
    await readLocal();
    emit('toast', save ? '本批次指导书已缓存 8 小时' : '已清除本机副本');
  } catch {
    error.value = '本机存储不可用，请检查浏览器剩余空间';
  }
}
async function load(id = 0, r?: Row, history = 0, scanned = false) {
  const reuse =
    id > 0 &&
    id === current.value?.id &&
    !props.offline &&
    tab.value !== 'local';
  const saved = reuse ? current.value?.media : undefined;
  if (reuse) {
    seq++;
    note.value = error.value = '';
    retry = undefined;
  } else clear();
  const ticket = seq;
  busy.value = true;
  try {
    if (props.offline) tab.value = 'local';
    if (tab.value === 'local') {
      await readLocal();
      if (ticket !== seq) return;
      if (r) {
        const copy = copies.value.find((x) => key(x.work) === key(r!));
        if (!copy) throw Error('副本已过期，请联网更新');
        display(copy.doc, copy.work);
      }
      return;
    }
    const query = new URLSearchParams({
      line: String(
        tab.value === 'work' && props.pairedLine
          ? props.pairedLine
          : line.value,
      ),
      q: q.value,
      doc: String(id),
      omitMedia: String(reuse),
      before: String(cursors.value.at(-1) || 0),
      history: String(history),
      batch: batch.value,
      device: context.value,
    });
    const result = await request('sop?' + query);
    if (ticket !== seq) return;
    data.value = result;
    if (id) {
      if (scanned) {
        const found = result.work.filter((x: Row) => x.doc === id);
        if (found.length > 1) {
          error.value = '有多个执行批次，请选择对应批次和设备';
          return;
        }
        r = found[0];
        if (!r && (batch.value || context.value || line.value))
          throw Error('此版本未绑定所选设备或批次，请核对标签');
        if (!r) tab.value = 'library';
      } else if (r) {
        r = rows.value.find((x) => key(x) === key(r!));
        if (!r) {
          clear();
          busy.value = false;
          emit('toast', '该任务已处理或批次已结束');
          return;
        }
      }
      if (reuse) {
        current.value = { ...result.document, media: saved };
        run.value = r;
      } else display(result.document, r);
    }
  } catch (e: any) {
    if (ticket === seq) {
      clear();
      busy.value = false;
      data.value = {};
      error.value = e.message;
    }
  } finally {
    if (ticket === seq) busy.value = false;
  }
}
function change(to: string) {
  tab.value = to;
  line.value = to === 'work' ? props.pairedLine || 0 : 0;
  cursors.value = [];
  q.value = '';
  scan.value = '';
  load();
}
function search() {
  const value = scan.value.trim();
  scan.value = '';
  if (/^SOP-[1-9]\d*$/i.test(value))
    load(Number(value.slice(4)), undefined, 0, true);
  else {
    batch.value = value;
    load();
  }
}
function draft() {
  const d = current.value;
  editor.value = {
    doc: d?.id || 0,
    line: d?.line || line.value || data.value.lines[0]?.id,
    station: d?.station || '',
    product: d?.product || data.value.products[0]?.code,
    process: d?.process || '投料',
    title: d?.title || '',
    steps: d ? [...d.steps] : [''],
    qualification: !!d?.qualification,
    firstPiece: !!d?.first_piece,
    withdraw: false,
    copyMedia: d?.media ? d.id : 0,
  };
  if (!d) editor.value!.station = stations.value[0] || '';
  note.value = error.value = '';
}
function attachment(e: Event) {
  file.value = (e.target as HTMLInputElement).files?.[0];
}
async function submit(action: string) {
  if (busy.value || props.offline || !props.onsite) return;
  busy.value = true;
  error.value = '';
  try {
    const r = run.value,
      d = current.value;
    let fields: Row;
    if (action === 'save') {
      fields = { ...editor.value };
      if (file.value) {
        const f = file.value;
        if (f.size > 12 * 1024 * 1024) throw Error('附件不能超过 12 MiB');
        fields.copyMedia = 0;
        fields.mime = f.type;
        fields.media = await new Promise<string>((resolve, reject) => {
          const reader = new FileReader();
          reader.onerror = () => reject(Error('读取附件失败'));
          reader.onload = () => resolve(String(reader.result).split(',')[1]);
          reader.readAsDataURL(f);
        });
      }
    } else if (r) {
      fields = {
        line: r.line,
        doc: r.doc,
        revision: r.revision,
        batch: r.batch,
        device: r.device,
        subject: r.subject,
        step: action === 'check' ? signed.value + 1 : 0,
      };
    } else fields = { line: d!.line, doc: d!.id, revision: d!.revision };
    const payload = { ...fields, action, note: note.value.trim() };
    const signature = JSON.stringify(payload);
    if (retry?.signature !== signature)
      retry = { signature, id: crypto.randomUUID() };
    const result = await request('sop', { ...payload, id: retry!.id });
    emit(
      'toast',
      action === 'save' ? '草稿已保存，核对后请提交审批' : '已记录',
    );
    if (action === 'save') line.value = 0;
    if (action === 'pass' || action === 'fail') await load();
    else await load(result.doc, r);
  } catch (e: any) {
    error.value = e.message;
  } finally {
    busy.value = false;
  }
}
function init() {
  if (props.offline) change('local');
  else load(props.shortcut?.doc || 0);
}
onMounted(init);
watch(
  () => props.offline,
  (v) => {
    if (v || tab.value === 'local') change(v ? 'local' : 'work');
  },
);
watch(
  () => [props.device, props.pairedLine, props.onsite],
  () => {
    line.value = props.pairedLine || 0;
    change('work');
  },
);
const timer = setInterval(() => {
  if (
    tab.value === 'local' &&
    copies.value.some((x) => x.expires <= Date.now())
  )
    load();
}, 15000);
onUnmounted(() => {
  clear();
  clearInterval(timer);
});
</script>
<template>
  <div class="sop">
    <div class="sop-bar">
      <div role="group" aria-label="作业指导书功能" class="sop-bar sop-tabs">
        <button
          v-for="t in tabs"
          :key="t.key"
          :class="{ active: tab === t.key }"
          :disabled="busy || !!editor || (offline && t.key !== 'local')"
          @click="change(t.key)"
        >
          <component :is="t.icon" :size="17" />{{ t.name }}
          <b v-if="t.key === 'first' && data.pending?.length">{{
            data.pending.length
          }}</b>
        </button>
      </div>
      <button
        class="btn"
        v-if="!editor"
        :disabled="busy"
        @click="load(current?.id, run)"
      >
        <RefreshCw :size="15" />刷新
      </button>
    </div>
    <p v-if="offline || !onsite" class="sop-warning">
      {{
        offline
          ? '断网只读 · 请核对批次与版本，签收和确认须联网。'
          : '厂外只读 · 请在厂内操作。'
      }}
    </p>
    <div v-if="error" role="alert" class="sop-warning">{{ error }}</div>
    <form v-if="editor" class="panel" @submit.prevent="submit('save')">
      <fieldset :disabled="busy">
        <div class="sop-bar">
          <h3>{{ editor.doc ? '修订版本' : '新建指导书' }}</h3>
          <button
            type="button"
            class="btn"
            @click="
              editor = undefined;
              file = undefined;
              note = error = '';
            "
          >
            取消
          </button>
        </div>
        <label
          >指导书名称<input
            required
            v-model.trim="editor.title"
            placeholder="填写作业名称"
            maxlength="80"
        /></label>
        <div class="fields">
          <label
            >产线<select
              :disabled="!!editor.doc"
              v-model="editor.line"
              @change="editor.station = stations[0] || ''"
              required
            >
              <option v-for="l in data.lines" :key="l.id" :value="l.id">
                {{ l.name }}
              </option>
            </select></label
          >
          <label
            >工位<select
              required
              v-model="editor.station"
              :disabled="!!editor.doc"
            >
              <option v-for="s in stations" :key="s">{{ s }}</option>
              <option v-if="editor.doc && !stations.includes(editor.station)">
                {{ editor.station }}
              </option>
            </select></label
          >
          <label
            >产品<select
              required
              :disabled="!!editor.doc"
              v-model="editor.product"
            >
              <option v-for="p in data.products" :key="p.code" :value="p.code">
                {{ p.code }} · {{ p.name }}
              </option>
            </select></label
          >
          <label
            >工序<select :disabled="!!editor.doc" v-model="editor.process">
              <option>投料</option>
              <option>报工</option>
            </select></label
          >
        </div>
        <p>
          保存时锁定产品配方，审批通过后从下一批生效。工位来自安灯工位配置。
        </p>
        <div class="sop-bar left">
          <label class="check"
            ><input
              type="checkbox"
              v-model="editor.firstPiece"
            />首件独立复核</label
          >
          <label class="check"
            ><input
              type="checkbox"
              v-model="editor.qualification"
            />限制独立或带教资格</label
          >
          <label class="check" v-if="editor.doc"
            ><input
              type="checkbox"
              v-model="editor.withdraw"
            />申请停用本组指导书</label
          >
        </div>
        <h4>作业步骤 · 按序确认</h4>
        <div class="step" v-for="(_, i) in editor.steps" :key="i">
          <b>{{ Number(i) + 1 }}</b>
          <textarea
            required
            v-model.trim="editor.steps[i]"
            :aria-label="'步骤' + (Number(i) + 1)"
            maxlength="400"
            placeholder="操作要求、检查标准与异常处置"
          />
          <button
            class="btn"
            type="button"
            :disabled="editor.steps.length === 1"
            @click="editor.steps.splice(i, 1)"
          >
            删除
          </button>
        </div>
        <button
          class="btn"
          type="button"
          :disabled="editor.steps.length >= 30"
          @click="editor.steps.push('')"
        >
          <Plus :size="15" />添加步骤
        </button>
        <label
          >示范附件 · JPG、PNG、MP4 或 PDF，最多 12 MiB<input
            type="file"
            accept="image/jpeg,image/png,video/mp4,application/pdf"
            @change="attachment"
        /></label>
        <label v-if="current?.media && !file" class="check"
          ><input
            type="checkbox"
            v-model="editor.copyMedia"
            :true-value="editor.doc"
            :false-value="0"
          />沿用原附件</label
        >
        <label>变更说明<input v-model="note" required maxlength="300" /></label>
        <button class="primary">保存草稿</button>
      </fieldset>
    </form>
    <template v-else-if="current">
      <div class="sop-bar">
        <button class="btn" :disabled="busy" @click="load()">返回列表</button>
        <div class="sop-bar" v-if="onsite && !offline">
          <button
            class="btn"
            v-if="tab === 'work' && run && session.offlineScope"
            @click="cache(true)"
            :disabled="busy"
          >
            <Download :size="16" />缓存本批指导书
          </button>
          <template
            v-if="tab === 'library' && can.edit && current.status !== '待审'"
          >
            <button class="btn" :disabled="busy" @click="draft">修订</button>
            <button
              class="primary"
              v-if="
                current.author === session.user && current.status === '草稿'
              "
              :disabled="busy"
              @click="submit('submit')"
            >
              提交审批
            </button>
          </template>
        </div>
      </div>
      <section class="panel">
        <div class="sop-bar">
          <div style="flex: 1; min-width: 0">
            <div class="meta">
              SOP-{{ current.id }} · V{{ current.version }}　<span>{{
                tab === 'local' ? '缓存副本' : title(current)
              }}</span>
            </div>
            <h2>{{ current.title }}</h2>
            <p>
              {{ current.line }} 号线　{{ current.station }} ·
              {{ current.process }}　{{ current.product }}　{{
                current.qualification ? '需上岗资格' : ''
              }}
              {{ current.first_piece ? '需首件复核' : '' }}
            </p>
          </div>
          <a
            v-if="qr"
            :href="qr"
            :download="'SOP-' + current.id + '.png'"
            title="下载指导书二维码"
            ><img :src="qr" width="76" alt="版本二维码"
          /></a>
        </div>
        <div v-if="run" class="strip sop-bar">
          <strong
            >{{ run.batch }}　{{ run.device }}　{{
              run.subject || session.user
            }}</strong
          >
          <span v-if="tab === 'local'"
            >有效至 {{ date(new Date(run.expires).toISOString()) }}</span
          >
          <span v-else
            >{{ tab === 'first' ? '待首件' : run.state || '待签收' }} ·
            {{ tab === 'first' ? current.steps.length : signed }} /
            {{ current.steps.length }}</span
          >
        </div>
        <p v-if="current.note">
          {{ current.author }} 编制 · {{ current.note }}
        </p>
        <details>
          <summary>配方快照 · {{ current.recipe.plm ?? '基础版' }}</summary>
          <p>
            物料 {{ current.recipe.bom?.join('、') }}　用量
            {{ current.recipe.rates }}
          </p>
        </details>
        <div class="body" :class="{ twin: !!media }">
          <div v-if="media" class="attachment">
            <img
              v-if="current.mime.startsWith('image/')"
              :src="media"
              alt="作业示范"
            />
            <video
              v-if="current.mime === 'video/mp4'"
              controls
              :src="media"
              playsinline
            />
            <a
              :href="media"
              :download="'SOP-' + current.id + '.' + current.mime.split('/')[1]"
              >下载附件 · {{ current.mime.split('/')[1].toUpperCase() }} ·
              {{ Math.ceil(current.bytes / 1024) }} KB</a
            >
          </div>
          <div>
            <h3>作业步骤</h3>
            <div
              v-for="(s, i) in current.steps"
              :key="i"
              class="step"
              :class="{
                done: run && tab === 'work' && Number(i) < signed,
                now:
                  run?.state === '执行中' &&
                  Number(i) === signed &&
                  tab === 'work',
              }"
            >
              <b
                ><Check
                  v-if="tab === 'work' && Number(i) < signed"
                  :size="16"
                /><template v-else>{{ Number(i) + 1 }}</template></b
              >
              <div>{{ s }}</div>
              <button
                class="primary"
                v-if="
                  onsite &&
                  !offline &&
                  tab === 'work' &&
                  can.sign &&
                  run?.qualified &&
                  run.state === '执行中' &&
                  Number(i) === signed
                "
                :disabled="busy"
                @click="submit('check')"
              >
                确认步骤 {{ Number(i) + 1 }}
              </button>
            </div>
            <template v-if="tab === 'work' && run && onsite && !offline">
              <p v-if="!can.sign || !run.qualified" class="sop-warning">
                {{
                  !can.sign
                    ? '当前账号无签收权限'
                    : '缺少本工位有效的独立或带教资格'
                }}
              </p>
              <button
                class="primary"
                v-else-if="!run.state || run.state === '退回'"
                :disabled="busy"
                @click="submit('sign')"
              >
                我已学习，电子签收
              </button>
              <p v-else-if="run.state === '待首件'">
                请另一位授权人员复核首件，复核后刷新。
              </p>
              <button
                class="btn"
                v-else-if="run.state === '完成'"
                @click="emit('back')"
              >
                返回投料
              </button>
            </template>
          </div>
        </div>
        <div
          v-if="
            onsite &&
            !offline &&
            (tab === 'first' ||
              (tab === 'library' &&
                current.status === '待审' &&
                can.review &&
                session.user !== current.author))
          "
        >
          <label
            >{{ run ? '首件实测与复核意见' : '审核意见'
            }}<input maxlength="300" v-model="note"
          /></label>
          <div class="sop-bar left">
            <button
              class="primary"
              :disabled="busy || !note.trim()"
              @click="submit(run ? 'pass' : 'approve')"
            >
              {{
                run ? '首件通过' : current.withdraw ? '批准停用' : '批准发布'
              }}
            </button>
            <button
              class="btn"
              :disabled="busy || !note.trim()"
              @click="submit(run ? 'fail' : 'reject')"
            >
              {{ run ? '退回重做' : '驳回修订' }}
            </button>
          </div>
        </div>
      </section>
      <section class="panel" v-if="tab !== 'local'">
        <h3>变更与学习记录</h3>
        <div v-for="e in data.events.slice(0, 20)" :key="e.id" class="event">
          <span>{{ e.action }} {{ e.step ? '· ' + e.step : '' }}</span>
          <div>
            {{ e.actor }}
            {{ e.actor !== e.subject ? '复核 ' + e.subject : '' }}　{{
              e.batch
            }}
            {{ e.device }} {{ e.note }}
            <p v-if="e.skill">资格凭据 {{ e.skill }}</p>
          </div>
          <small>{{ date(e.created) }}</small>
        </div>
        <button
          v-if="data.events.length > 20"
          class="btn"
          :disabled="busy"
          @click="load(current.id, run, data.events[19].id)"
        >
          更早记录
        </button>
      </section>
    </template>
    <template v-else>
      <section class="panel">
        <div class="sop-bar">
          <h3>
            {{
              tab === 'library'
                ? '版本管理'
                : tab === 'first'
                  ? '待复核首件'
                  : tab === 'local'
                    ? '本机作业资料'
                    : '在产批次'
            }}
            <small v-if="tab === 'work'">{{ context || '全部设备' }}</small>
          </h3>
          <button
            v-if="tab === 'library' && can.edit && onsite"
            class="primary"
            :disabled="busy"
            @click="draft"
          >
            <Plus :size="16" />新建指导书
          </button>
          <button
            v-if="tab === 'local' && rows.length"
            class="btn"
            @click="cache(false)"
          >
            清空副本
          </button>
        </div>
        <p v-if="tab === 'local'">
          仅供本人本次登录查阅，保留最近 6 份，每份有效 8
          小时。生产仍须有效离线授权。
        </p>
        <form
          v-else
          class="sop-bar filters"
          @submit.prevent="
            cursors = [];
            tab === 'work' ? search() : load();
          "
        >
          <select
            aria-label="产线筛选"
            v-model="line"
            :disabled="busy || (!!pairedLine && tab === 'work')"
            @change="
              cursors = [];
              load();
            "
          >
            <option :value="0">全部产线</option>
            <option v-for="l in data.lines" :key="l.id" :value="l.id">
              {{ l.name }}
            </option>
          </select>
          <template v-if="tab === 'work'"
            ><input
              v-model="scan"
              class="sop-scan"
              placeholder="扫码学习 · SOP 编号或批号"
              maxlength="100"
            />
            <button class="primary" :disabled="busy">
              <ScanLine :size="17" />扫码匹配
            </button></template
          >
          <template v-if="tab === 'library'"
            ><input
              v-model="q"
              placeholder="标题、产品、工位或编号"
              maxlength="96"
            /><button class="btn" :disabled="busy">查询</button></template
          >
        </form>
        <button
          v-if="tab === 'work' && batch"
          class="btn"
          @click="
            batch = '';
            load();
          "
        >
          {{ batch }} ×
        </button>
        <div v-if="!rows.length" class="sop-empty">
          <BookOpenCheck :size="34" />{{
            busy
              ? '正在读取…'
              : tab === 'work'
                ? '暂无匹配的在产指导书'
                : tab === 'first'
                  ? '暂无待复核首件'
                  : tab === 'local'
                    ? '暂无有效副本'
                    : '暂无匹配版本'
          }}
        </div>
        <button
          v-for="x in rows"
          :key="key(x)"
          class="entry"
          :disabled="busy"
          @click="load(x.doc || x.id, x.doc ? x : undefined)"
        >
          <div class="mark">{{ x.process }}</div>
          <div>
            <strong>{{ x.title }}</strong
            >　<small>V{{ x.version }} · SOP-{{ x.id || x.doc }}</small>
            <p>
              {{ x.line }} 号线 · {{ x.station }}　{{ x.product }}
              {{ x.batch }} {{ x.device }}
              {{ x.subject || (!x.doc ? x.author : '') }}
            </p>
          </div>
          <span>{{
            tab === 'library'
              ? title(x)
              : tab === 'first'
                ? '待复核'
                : tab === 'local'
                  ? '只读'
                  : x.state || '待签收'
          }}</span
          ><ChevronRight :size="17" />
        </button>
        <div class="sop-bar" v-if="tab === 'library'">
          <button
            class="btn"
            v-if="cursors.length"
            @click="
              cursors.pop();
              load();
            "
          >
            上一页</button
          ><button
            class="btn"
            v-if="data.items?.length > 20"
            @click="
              cursors.push(rows[19].id);
              load();
            "
          >
            下一页
          </button>
        </div>
      </section></template
    >
  </div>
</template>
<style scoped>
.sop {
  color: #19354a;
  max-width: 1260px;
  margin: auto;
  display: grid;
  grid-template-columns: minmax(0, 1fr);
  gap: 16px;
  font-size: 14px;
  overflow-wrap: anywhere;
}
.sop-bar,
button,
.step,
.check {
  display: flex;
  align-items: center;
  gap: 10px;
}
.sop-bar {
  justify-content: space-between;
  flex-wrap: wrap;
}
.left,
.filters {
  justify-content: flex-start;
}
.sop-tabs button,
.entry {
  color: #52687a;
  background: transparent;
  border: none;
  text-align: left;
  padding: 12px 10px;
  border-radius: 9px;
  font-weight: 500;
}
.sop-tabs button.active,
.entry:hover,
.strip,
.done {
  background: #e5f6f1;
  color: #037561;
}
.panel {
  background: white;
  border-radius: 15px;
  box-shadow: 0 3px 12px #29486306;
  border: 1px solid #dfe8ec;
  padding: 23px;
}
h2,
h3,
h4,
p {
  margin: 8px 0;
  line-height: 1.5;
}
h2 {
  font-size: 22px;
}
h3 {
  font-size: 17px;
}
p,
small,
summary,
.meta {
  color: #63798d;
  font-size: 13px;
  font-weight: 400;
}
.strip,
.sop-warning,
.step {
  border-radius: 10px;
  padding: 13px;
  margin: 12px 0;
}
.sop-warning {
  background: #fff1dc;
  color: #9b4505;
}
span,
.mark,
b {
  background: #ecf5f9;
  color: #23698c;
  font-size: 13px;
  padding: 5px 9px;
  border-radius: 7px;
  white-space: nowrap;
}
.entry {
  width: 100%;
  border-top: 1px solid #e7edf2;
  border-radius: 0;
  padding: 18px 4px;
  gap: 15px;
  font-size: 15px;
}
.entry strong {
  color: #20364f;
}
.entry p {
  margin-bottom: 0;
}
.entry span {
  margin-left: auto;
}
.entry svg,
.step button {
  flex-shrink: 0;
}
.mark {
  padding: 13px 9px;
  background: #e7f7f2;
  color: #087968;
  font-weight: 600;
}
.filters {
  margin: 16px 0;
}
.filters input,
.step > div,
.step textarea {
  flex: 1;
  min-width: 0;
}
.filters select {
  max-width: 200px;
}
.filters input {
  min-width: 190px;
  max-width: 520px;
}
.sop-empty {
  padding: 65px 0;
  color: #788ea1;
  display: grid;
  justify-items: center;
  gap: 14px;
}
.body,
.fields,
.event {
  display: grid;
  gap: 16px;
  margin: 18px 0;
}
.fields {
  grid-template-columns: repeat(auto-fit, minmax(166px, 1fr));
}
.twin {
  grid-template-columns: minmax(220px, 35%) minmax(0, 1fr);
}
.attachment {
  background: #f4f8fa;
  padding: 14px;
  border-radius: 12px;
  align-self: start;
  text-align: center;
}
.attachment img,
video {
  width: 100%;
  max-height: 380px;
  object-fit: contain;
  display: block;
  margin-bottom: 12px;
}
.attachment a {
  color: #007769;
}
.event {
  grid-template-columns: 115px 1fr auto;
  align-items: center;
  border-top: 1px solid #edf2f4;
  margin: 0;
  padding: 13px 0;
}
.event span {
  justify-self: start;
}
.step {
  background: #f5f8fa;
  white-space: pre-line;
  line-height: 1.6;
}
.now {
  box-shadow: inset 3px 0 #088876;
  background: #edf9f6;
}
.done b,
.now b {
  color: white;
  background: #0b8a79;
}
fieldset {
  min-width: 0;
  padding: 0;
  border: 0;
}
label {
  margin: 12px 0;
  gap: 8px;
}
label:not(.check) {
  display: grid;
}
.check input {
  width: auto;
}
textarea {
  resize: vertical;
}
input,
select,
textarea {
  max-width: 100%;
  min-width: 0;
}
summary {
  cursor: pointer;
}
@media (max-width: 740px) {
  .panel {
    padding: 14px;
  }
  .sop-tabs.sop-bar {
    display: grid;
    grid-template-columns: 1fr 1fr;
    gap: 4px;
  }
  .sop-tabs button {
    padding: 9px 6px;
  }
  .twin,
  .event {
    grid-template-columns: 1fr;
  }
  .step {
    flex-wrap: wrap;
  }
  .step > div {
    min-width: 70%;
  }
  .entry {
    gap: 6px;
    font-size: 14px;
  }
  .entry .mark {
    padding: 8px 4px;
  }
  .entry svg {
    display: none;
  }
  .filters select,
  .filters input {
    width: 100%;
    max-width: none;
  }
}
</style>
