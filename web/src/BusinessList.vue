<script setup lang="ts">
import { ref, computed, watch } from "vue";
import { X, ChevronRight, FileText } from "lucide-vue-next";
import { type Row, date } from "./api";
const p = defineProps<{ spec: Row; items: Row[]; preview?: boolean }>();
const detail = ref<Row>();
const modal = ref<HTMLDialogElement>();
const cols = computed<string[]>(() => p.spec.page.columns);
const name = (key: string) =>
  p.spec.fields.find((f: Row) => f.key === key)?.label || key;
function show(row: Row) {
  detail.value = row;
  modal.value?.showModal();
}
watch(
  () => p.items,
  () => {
    modal.value?.close();
    detail.value = undefined;
  },
);
</script>
<template>
  <section class="records48">
    <div class="table48" v-if="spec.page.style === '表格'">
      <table>
        <thead>
          <tr>
            <th>单据编号</th>
            <th v-for="k in cols" :key="k">{{ name(k) }}</th>
            <th>登记人</th>
          </tr>
        </thead>
        <tbody>
          <tr v-for="r in items" :key="r.id" @click="show(r)">
            <td>
              <button>{{ r.number }}</button
              ><small v-if="r.automation">{{ r.automation.state }}</small>
            </td>
            <td v-for="k in cols" :key="k" :title="r.payload[k]">
              {{ r.payload[k] || "—" }}
            </td>
            <td>{{ r.actor }}</td>
          </tr>
        </tbody>
      </table>
    </div>
    <div class="cards48" v-else>
      <button v-for="r in items" :key="r.id" @click="show(r)">
        <strong
          ><FileText :size="16" />{{ r.number }} <ChevronRight :size="16"
        /></strong>
        <span v-for="k in cols" :key="k"
          ><small>{{ name(k) }}</small
          >{{ r.payload[k] || "—" }}</span
        >
        <small
          >{{ r.actor }} · {{ date(r.created) }}　{{
            r.automation?.state
          }}</small
        >
      </button>
    </div>
    <dialog ref="modal" @close="detail = undefined" aria-label="单据详情">
      <template v-if="detail">
        <div class="head48">
          <h2>{{ detail.number }}</h2>
          <button aria-label="关闭详情" @click="modal?.close()">
            <X :size="17" />
          </button>
        </div>
        <small
          >{{ preview ? "设计预览" : "V" + detail.version }}　{{
            detail.actor
          }}
          · {{ date(detail.created) }}</small
        >
        <p v-if="detail.reference">
          来源 {{ detail.link }} · {{ detail.reference }}
        </p>
        <p v-if="detail.automation">
          流程 {{ detail.automation.code }} · {{ detail.automation.state }}　{{
            detail.automation.ticket
          }}
        </p>
        <article
          v-for="g in detail.groups || [
            { name: '原始记录', keys: Object.keys(detail.payload) },
          ]"
          :key="g.name"
        >
          <h3>{{ g.name }}</h3>
          <div v-for="k in g.keys" :key="k">
            <small>{{ detail.labels[k] || k }}</small
            ><span>{{ detail.payload[k] || "—" }}</span>
          </div>
        </article>
      </template>
    </dialog>
  </section>
</template>
<style scoped>
.records48 {
  min-width: 0;
  color: #173e45;
}
.table48 {
  overflow: auto;
  border-radius: 10px;
  border: 1px solid #dfe9ea;
}
.records48 table {
  border-collapse: collapse;
  width: 100%;
  text-align: left;
  font-size: 13px;
  white-space: nowrap;
}
.records48 :is(th, td) {
  padding: 12px;
  text-align: left;
  max-width: 235px;
  text-overflow: ellipsis;
  overflow: hidden;
  border-bottom: 1px solid #e7eeee;
}
.records48 th {
  background: #eff6f6;
  color: #54717a;
  font-weight: 500;
}
.records48 tbody tr {
  cursor: pointer;
}
.records48 tbody tr:hover {
  background: #f6fbfa;
}
.records48 td button {
  padding: 0;
  background: none;
  border: none;
  color: #007665;
  font-weight: 650;
}
.records48 small {
  color: #627884;
  font-size: 12px;
}
.records48 td small {
  display: block;
  margin-top: 5px;
}
.cards48 {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(min(230px, 100%), 1fr));
  gap: 12px;
}
.cards48 button {
  background: white;
  border: 1px solid #dce7e8;
  border-radius: 12px;
  display: grid;
  gap: 10px;
  padding: 16px;
  text-align: left;
  color: inherit;
  font-size: 13px;
  overflow: hidden;
}
.cards48 button:hover {
  border-color: #319e8b;
}
.cards48 span {
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
  width: 100%;
  display: block;
}
.cards48 span small {
  margin-right: 12px;
}
.cards48 strong,
.head48 {
  display: flex;
  align-items: center;
  gap: 6px;
  color: #007665;
}
.cards48 strong svg:last-child,
.head48 button {
  margin-left: auto;
}
.records48 dialog {
  width: min(540px, 94vw);
  max-height: 84vh;
  border: 0;
  border-radius: 16px;
  padding: 24px;
  color: inherit;
}
.records48 dialog::backdrop {
  background: #102d4266;
}
.head48 button {
  padding: 7px;
  border-radius: 8px;
  background: #eef5f4;
  color: #1b5a59;
  border: none;
}
.records48 article {
  border-top: 1px solid #dfe9e8;
  margin-top: 16px;
  font-size: 14px;
}
.records48 h3 {
  font-size: 14px;
  color: #007665;
  margin: 14px 0;
}
.records48 article div {
  display: grid;
  grid-template-columns: 35% 1fr;
  gap: 12px;
  margin: 10px 0;
  overflow-wrap: anywhere;
  white-space: pre-wrap;
}
</style>
