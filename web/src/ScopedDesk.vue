<script setup lang="ts">
import { defineAsyncComponent } from 'vue';
const WeighingPanel=defineAsyncComponent(()=>import('./production/WeighingPanel.vue'));
const precision=ref(false);
import { computed, ref } from 'vue';
import { actions, type Row } from './api';
const p = defineProps<{
  s: Row;
  roles: Row[];
  focus?: string;
  widgets?:string[];
  page: string;
  allowed: (k: string) => boolean;
  device: string;
  offline: boolean;
  grants: Row[];
  selected: string;
  feedback: string;
  warning: string;
  busy: boolean;
}>();
const emit = defineEmits(['open', 'pick', 'scan', 'stop', 'weigh']);
const code = ref('');
const focus = ref(p.focus || '');
const shownLots = computed(()=>rows('lots').filter(l=>!focus.value || l.code===focus.value));
const rows = (key: string): Row[] => p.s[key] || [];
const running = computed(() =>
  rows('batches').filter((b) => b.state === '生产中'),
);
const lineCards = computed(() => {
  const active = new Map(
    rows('orders')
      .filter((o) => o.state === '生产中')
      .map((o) => [o.line, o]),
  );
  const done = new Map<string, number>();
  for (const b of rows('batches'))
    done.set(b.wo, (done.get(b.wo) || 0) + b.qty);
  const batches = new Map(running.value.map((b) => [b.wo, b]));
  return rows('lines').map((line) => {
    const order = active.get(line.id),
      qty = order ? (order.done ?? done.get(order.code) ?? 0) : 0;
    return {
      line,
      order,
      qty,
      batch: order && batches.get(order.code),
      rate: order ? Math.round((qty * 100) / order.plan) : 0,
    };
  });
});
const work = computed(() =>
  rows('batches').filter((b) => p.page === 'qc' || !b.rules.wipMaterial),
);
const allocations = computed(() =>
  rows('allocations').filter((a) => a.batch === p.selected),
);
const picks = computed(() => allocations.value.filter((a) => a.qty > 0));
const unsettled = computed(() => {
  const byId = new Map(allocations.value.map(a => [a.id, a]));
  return rows('grants').filter(g => byId.has(g.allocation))
    .map(g => ({ ...g, allocationRow: byId.get(g.allocation)! } as Row));
});
const next = (zone: string) => (zone === '原料库' ? '冷库' : '原料库');
function open(k: string, params: Row = {}) {
  if (p.allowed(k)) emit('open', k, params);
}
function scan() {
  if (code.value.trim() && !p.busy && !p.warning) {
    emit('scan', code.value);
    code.value = '';
  }
}
</script>
<template>
  <div class="desk">
    <section class="card padded">
      <div class="spread">
        <h2>{{ s.access?.department }} · {{ s.access?.post }}</h2>
        <small>{{ device }}</small>
      </div>
      <div class="group">
        <span v-for="role in roles" :key="role.name"
          >{{ role.name }}
          {{
            role.until ? ' · 至 ' + new Date(role.until).toLocaleString() : ''
          }}</span
        >
      </div>
      <p v-if="!page">
        当前页面未授权，请从菜单选择可用功能。没有可用菜单时请联系管理员。
      </p>
    </section>
    <slot v-if="page==='home'"/>
    <section v-if="page === 'home' && (!widgets||widgets.includes('lines'))" :style="{order:widgets?.indexOf('lines')??1}" class="card padded">
      <div class="spread">
        <h2>产线进度</h2>
        <span
          >生产中 {{ lineCards.filter((c) => c.order).length }} /
          {{ lineCards.length }} 条</span
        >
      </div>
      <div class="line-list">
        <article
          v-for="{ line, order, qty, batch, rate } in lineCards"
          :key="line.id"
          :class="{ running: order }"
        >
          <div class="spread">
            <b>{{ line.name }}</b
            ><small>{{ order ? order.code : '待开工' }}</small>
          </div>
          <template v-if="order">
            <p v-if="batch">
              {{ batch.code }} · {{ batch.product }} · 已报 {{ batch.qty }} 箱
            </p>
            <div class="scope-meter">
              <i :style="{ width: Math.min(rate, 100) + '%' }" />
            </div>
            <div class="spread">
              <span>工单累计 {{ qty }} / {{ order.plan }} 箱</span
              ><b>{{ rate }}%</b>
            </div>
          </template>
        </article>
      </div>
    </section>
    <section v-if="page === 'reports'" class="card padded">
      <h2>报工与退料</h2>
      <div v-for="r in rows('reports')" class="item">
        <b>{{ r.batch }}</b
        >{{ r.device }} · {{ r.qty }} 箱 · {{ r.confirmed ? '已审核' : '未审核'
        }}<button
          v-if="!r.confirmed && allowed('confirm')"
          :disabled="offline"
          class="link"
          @click="
            open('confirm', {
              batch: r.batch,
              report: r.id,
              revision: r.revision,
              qty: r.qty,
            })
          "
        >
          审核报工
        </button>
      </div>
      <p v-if="!rows('reports').length">当前范围暂无报工记录</p>
      <div
        v-for="a in rows('allocations').filter((a) => a.qty > 0)"
        class="item"
      >
        {{ a.batch }} · {{ a.device }} · {{ a.lot }} · 余 {{ a.qty }} 件<button
          v-if="allowed('return')"
          class="link"
          :disabled="offline"
          @click="
            open('return', {
              batch: a.batch,
              lot: a.lot,
              target: a.device,
              qty: a.qty - a.reserved,
            })
          "
        >
          退料
        </button>
      </div>
    </section>
    <section class="card padded" v-if="page === 'orders'">
      <div class="spread">
        <h2>生产工单</h2>
        <button
          v-if="allowed('order')"
          :disabled="offline"
          class="primary"
          @click="open('order')"
        >
          新建工单
        </button>
      </div>
      <p v-if="focus">{{focus}} <button class="link" @click="focus=''">显示全部工单</button></p>
      <div class="item" v-for="o in rows('orders').filter(x=>!focus||x.code===focus)" :key="o.code">
        <b>{{ o.code }}</b
        ><span
          >{{ o.line }} 号线 · {{ o.product }} · {{ o.plan }} 箱 ·
          {{ o.state }}</span
        >
        <button
          class="link"
          v-if="o.state === '待开工' && allowed('start')"
          :disabled="offline"
          @click="open('start', { wo: o.code })"
        >
          开工
        </button>
        <template
          v-for="b in running.filter((b) => b.wo === o.code)"
          :key="b.code"
          ><span>{{ b.code }}</span>
          <template v-for="k in ['split', 'close']"
            ><button
              v-if="allowed(k)"
              class="link"
              :disabled="offline"
              @click="open(k, { batch: b.code })"
            >
              {{ actions[k] }}
            </button></template
          ></template
        >
      </div>
      <p v-if="!rows('orders').length">授权产线暂无工单</p>
    </section>
    <section
      class="card padded"
      v-if="
        page === 'feed' ||
        (page === 'stock' && (allowed('return') || allowed('remainder')))
      "
    >
      <label
        >生产批次<select
          :value="selected"
          @change="emit('pick', ($event.target as HTMLSelectElement).value)"
        >
          <option v-for="b in running" :value="b.code">
            {{ b.code }} · {{ b.product }}
          </option>
        </select></label
      >
      <p v-if="!running.length">暂无在产批次</p>
      <template v-if="selected && page === 'feed'">
        <p class="warning" v-if="warning">{{ warning }}</p>
        <button v-if="allowed('feed')" type="button" class="btn" :disabled="busy || (offline && !precision)" @click="precision=!precision">{{precision?'返回整包扫码':'精密称量'}}</button>
        <form v-if="allowed('feed')" @submit.prevent="!precision && scan()" class="item">
          <input v-model.trim="code" placeholder="扫描或输入物料批号" /><button v-if="!precision"
            class="primary"
            :disabled="busy || !!warning || !code"
          >
            确认投料
          </button>
        </form>
        <p v-if="precision && offline">精密称量需要联网，请恢复连接后重试。</p>
        <WeighingPanel v-if="precision && allowed('feed') && !offline" :key="JSON.stringify([selected,device,code])" :batch="selected" :device="device" :lot="code" :locked="busy || !!warning" @submit="emit('weigh',$event);code=''"/>
        <p role="status">{{ feedback }}</p>
        <button
          v-if="allowed('report')"
          :disabled="busy"
          class="primary"
          @click="open('report')"
        >
          提交报工
        </button>
        <div
          v-for="g in grants.filter((g) => g.a.batch === selected)"
          class="item"
        >
          {{ g.a.lot }} · 预留 {{ g.qty }} ·
          {{
            g.blocked
              ? '已停用'
              : g.cutoff ? '授权已截止，停止投料' : new Date(g.expires).toLocaleTimeString() + ' 到期'
          }}
          <button class="link" @click="emit('stop', g)" :disabled="g.blocked">
            紧急停用
          </button>
          <button
            v-if="allowed('settle')"
            class="link"
            :disabled="offline"
            @click="open('settle', { grant: g.id, lot: g.a.lot })"
          >
            结清
          </button>
        </div>
        <section v-if="allowed('reconcile') && unsettled.length" class="grant-review">
          <h3>待核账授权 · {{ unsettled.length }}</h3>
          <div class="item" v-for="g in unsettled" :key="g.id">
            <span>{{ g.allocationRow.device }} · {{ g.allocationRow.lot }} · {{ g.owner_login }}</span>
            <strong>未结 {{ g.qty }} 件</strong>
            <span>{{ g.blocked ? '已停用' : g.cutoff ? '已截止' : '待交账' }}</span>
            <button
              class="link"
              :disabled="offline || busy"
              @click="open('reconcile', { grant: g.id, lot: g.allocationRow.lot, qty: 0 })"
            >
              离线核账
            </button>
          </div>
        </section>
      </template>
      <div v-for="a in picks" class="item">
        {{ a.lot }} · {{ a.device }} · 余 {{ a.qty }} 件
        <template
          v-for="k in page === 'stock'
            ? ['return', 'remainder']
            : ['correct', 'handover', 'reserve']"
          ><button
            v-if="allowed(k) && (k !== 'reserve' || a.device === device)"
            class="link"
            :disabled="offline"
            @click="
              open(k, {
                lot: a.lot,
                target: a.device,
                qty: k === 'handover' ? a.qty : 1,
              })
            "
          >
            {{ actions[k] }}
          </button></template
        >
      </div>
    </section>
    <section class="card padded" v-if="page === 'feed'">
      <h2>报工与投料记录</h2>
      <div
        class="item"
        v-for="r in rows('reports').filter((r) => r.batch === selected)"
      >
        {{ r.device }} · {{ r.qty }} 箱 ·
        {{ r.confirmed ? '已确认' : '待确认' }}
        <button
          class="link"
          v-if="allowed('confirm') && !r.confirmed"
          :disabled="offline"
          @click="
            open('confirm', { report: r.id, qty: r.qty, revision: r.revision })
          "
        >
          审核报工
        </button>
        <button
          class="link"
          v-if="allowed('adjustReport')"
          :disabled="offline"
          @click="
            open('adjustReport', {
              original: r.id,
              revision: r.revision,
              qty: r.qty,
            })
          "
        >
          修正报工
        </button>
      </div>
      <div
        class="item"
        v-for="i in rows('inputs').filter((i) => i.batch === selected)"
      >
        {{ i.lot }} · {{ i.device }} · {{ i.id
        }}<button
          class="link"
          v-if="allowed('undoFeed')"
          :disabled="offline"
          @click="open('undoFeed', { original: i.id, lot: i.lot })"
        >
          撤销投料
        </button>
      </div>
    </section>
    <section class="card padded" v-if="page === 'stock'">
      <div class="spread">
        <h2>批次库存</h2>
        <div>
          <button
            class="primary"
            v-if="allowed('receive')"
            :disabled="offline"
            @click="open('receive')"
          >
            采购收货
          </button>
          <button
            class="btn"
            v-if="allowed('issue')"
            :disabled="offline"
            @click="open('issue')"
          >
            发料
          </button>
        </div>
      </div>
      <template v-if="allowed('stageWip')"
        ><div
          class="item"
          v-for="b in rows('batches').filter(
            (b) => b.state === '已结批' && b.rules.wipMaterial,
          )"
        >
          {{ b.code }} · {{ b.rules.wipMaterial
          }}<button
            class="link"
            :disabled="offline"
            @click="
              open('stageWip', {
                batch: b.code,
                description: b.rules.wipMaterial,
              })
            "
          >
            半成品入库
          </button>
        </div></template
      >
      <template v-if="allowed('review')"
        ><div class="item" v-for="c in rows('counts')">
          {{ c.lot }} · 账面 {{ c.book }} · 实盘 {{ c.counted
          }}<button
            class="link"
            :disabled="offline"
            @click="
              open('review', {
                lot: c.lot,
                count: c.id,
                book: c.book,
                counted: c.counted,
                stale: c.stale,
                decision: c.stale ? '驳回' : '',
              })
            "
          >
            盘点复核
          </button>
        </div></template
      >
      <p v-if="focus">{{focus}} · {{ shownLots.length?'已定位预警批次':'当前已载入的库存中没有该批次' }}
        <button class="btn" @click="focus=''">显示全部批次</button>
      </p>
      <div class="item" v-for="l in shownLots">
        <b>{{ l.code }}</b
        ><span
          >{{ l.material }} · {{ l.zone }} · {{ l.qty }} 件
          {{ l.frozen ? '已冻结' : '' }}</span
        >
        <button
          class="link"
          v-if="allowed('count')"
          :disabled="offline"
          @click="
            open('count', {
              lot: l.code,
              revision: l.revision,
              book: l.qty,
              qty: '',
            })
          "
        >
          盘点
        </button>
        <button
          class="link"
          v-if="
            allowed('move') &&
            l.zone !== '包材库' &&
            s.access.zones.includes(next(l.zone))
          "
          :disabled="offline"
          @click="
            open('move', {
              lot: l.code,
              revision: l.revision,
              previous: l.zone,
              book: l.qty,
              zone: next(l.zone),
            })
          "
        >
          移库
        </button>
        <button
          class="link"
          v-if="allowed('freeze') && !l.wip_pending"
          :disabled="offline"
          @click="open('freeze', { lot: l.code, value: !l.frozen })"
        >
          {{ l.frozen ? '解冻' : '冻结' }}
        </button>
          <button class="link" v-if="allowed('freeze') && l.frozen && !l.wip_pending" :disabled="offline"
            @click="open('freeze', { lot: l.code, value: true, emergency: true })">紧急冻结</button>
      </div>
    </section>
    <section v-if="page === 'qc' || page === 'ship'" class="card padded">
      <h2>{{ page === 'qc' ? '批次质检' : '成品出入库' }}</h2>
      <p v-if="focus">{{focus}} <button class="link" @click="focus=''">显示全部批次</button></p>
      <div class="item" v-for="b in work.filter(x=>!focus||x.code===focus)">
        <b>{{ b.code }}</b
        >{{ b.product }} · {{ b.state }} · {{ b.qty }} 箱
        <template v-if="page === 'qc'">
          <button
            class="link"
            v-if="
              allowed('inspect') &&
              ['生产中', '已结批', '待放行'].includes(b.state)
            "
            :disabled="offline"
            @click="open('inspect', { batch: b.code })"
          >
            质检登记
          </button>
          <template
            v-for="k in [b.rules.wipMaterial ? 'releaseWip' : 'release']"
            ><button
              class="link"
              v-if="b.state === '待放行' && allowed(k)"
              :disabled="offline"
              @click="open(k, { batch: b.code, qty: 2 })"
            >
              {{ actions[k] }}
            </button></template
          >
          <small v-for="c in rows('checks').filter((c) => c.batch === b.code)"
            >{{ c.kind }} · {{ c.passed ? '合格' : c.status }}
            <span v-if="c.photo" :title="c.details?.photoEvidence?.sha256">
              {{ c.details?.photoEvidence ? ' · 照片已校验' : ' · 历史照片无摘要' }}
            </span>
            <button
              v-if="!c.passed && !c.recheck && !c.remedy && allowed('remedy')"
              :disabled="offline"
              class="link"
              @click="
                open('remedy', { batch: b.code, issue: c.id, context: c.note })
              "
            >
              登记整改
            </button>
            <button
              v-if="!c.passed && !c.recheck && c.remedy && allowed('recheck')"
              :disabled="offline"
              class="link"
              @click="
                open('recheck', {
                  batch: b.code,
                  issue: c.id,
                  kind: c.kind,
                  context: c.measure,
                })
              "
            >
              登记复验
            </button></small
          >
        </template>
        <template v-else
          ><button
            class="link"
            v-if="b.state === '已结批' && allowed('stock')"
            :disabled="offline"
            @click="open('stock', { batch: b.code })"
          >
            成品入库
          </button>
          <button
            class="link"
            v-if="b.state === '已放行' && allowed('ship')"
            :disabled="offline"
            @click="open('ship', { batch: b.code })"
          >
            成品出货
          </button></template
        >
      </div>
    </section>
  </div>
</template>
<style scoped>
.line-list {
  margin-top: 16px;
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(min(280px, 100%), 1fr));
  gap: 12px;
}
.line-list article {
  background: #f5f8fb;
  border: 1px solid #e4edf1;
  padding: 14px;
  border-radius: 10px;
  overflow-wrap: anywhere;
}
.line-list .running {
  background: #f4fbf9;
  border-color: #cdeae5;
}
.line-list .spread {
  flex-wrap: wrap;
}
.scope-meter {
  height: 7px;
  border-radius: 6px;
  overflow: hidden;
  margin: 14px 0 8px;
  background: #d9ece7;
}
.scope-meter i {
  height: 100%;
  display: block;
  background: #009785;
}
.line-list .running .spread:last-child {
  font-size: 12px;
  color: #066f60;
}
.desk {
  display: grid;
  gap: 16px;
  min-width: 0;
}
.desk section {
  min-width: 0;
}
.item,
.group {
  display: flex;
  flex-wrap: wrap;
  gap: 12px;
  align-items: center;
  overflow-wrap: anywhere;
}
.item {
  padding: 14px 0;
  border-bottom: 1px solid #e6eceb;
}
.item span {
  flex: auto;
}
.desk h2 {
  margin: 0;
}
.group {
  margin-top: 12px;
}
.group span {
  background: #e4f5ef;
  color: #126854;
  border-radius: 6px;
  padding: 5px 10px;
}
.desk input,
.desk select {
  max-width: 100%;
}
.desk .spread {
  gap: 10px;
  flex-wrap: wrap;
}
</style>
