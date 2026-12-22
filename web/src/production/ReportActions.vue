<script setup lang="ts">
import type { Row } from '../api';

defineProps<{
  selected: string;
  active: boolean;
  onsite: boolean;
  canReconcile: boolean;
  allocations: Row[];
  allGrants: Row[];
  reports: Row[];
  materialName: (lot: string) => string;
}>();
defineEmits<{ action: [key: 'remainder' | 'reconcile' | 'confirm', data: Row] }>();
</script>

<template>
  <section
    v-if="onsite && active"
    class="card padded"
  >
    <h2>已开包余料</h2>
    <div
      class="tracerow spread"
       :key="a.id" v-for="a in allocations.filter(
        (a) => a.batch === selected,
      )"
    >
      <span
        >{{ a.lot }} · {{ a.device }} ·
        {{ materialName(a.lot) }}</span
      ><button
        class="link"
        @click="
          $emit('action', 'remainder', { target: a.device, lot: a.lot, qty: '' })
        "
      >
        开包退料
      </button>
    </div>
  </section>
  <section
    v-if="allGrants.length && canReconcile"
    class="card padded"
  >
    <h2>异常授权核账</h2>
    <div class="tracerow spread" v-for="g in allGrants" :key="g.id">
      <span
        >{{ g.a.device }} · {{ g.a.lot }} · 未结 {{ g.qty }}
        {{ g.blocked ? '授权暂停，需核实' : '' }}</span
      ><button
        class="link"
        @click="
          $emit('action', 'reconcile', { grant: g.id, lot: g.a.lot, qty: '' })
        "
      >
        现场核账
      </button>
    </div>
  </section>
  <section
    v-if="onsite && reports.length"
    class="card padded"
  >
    <h2>待确认报工</h2>
    <div class="spread tracerow" v-for="r in reports" :key="r.id">
      <span
        >{{ r.batch }} · {{ r.device }} · {{ r.qty }} 箱 · 报废
        {{ r.scrap_kg ?? '—' }} kg · 散料
        {{ r.loose_kg ?? '—' }} kg</span
      ><button
        class="link"
        @click="
          $emit('action', 'confirm', {
            batch: r.batch,
            report: r.id,
            qty: r.qty,
            revision: r.revision,
          })
        "
      >
        确认报工
      </button>
    </div>
  </section>
</template>
