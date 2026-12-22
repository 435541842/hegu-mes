<script setup lang="ts">
import { date, type Row } from './api';
import { download } from './excel';
defineProps<{ items: Row[]; paged?: boolean }>();
defineEmits(['open', 'lookup', 'transfer']);
function exportSlips(items: Row[]) {
  download('成品出货单', [
    [
      '出货单号',
      '客户',
      '成品批次',
      '产品',
      '工单',
      '版本',
      '产线',
      '发货箱数',
      '经手人',
      '时间',
    ],
    ...items.map((s) => [
      s.slip,
      s.customer,
      s.batch,
      s.product_name,
      s.wo,
      s.version,
      s.line,
      s.qty,
      s.actor,
      s.at,
    ]),
  ]);
}
</script>
<template>
  <section class="card tablecard dispatch">
    <div class="spread cardhead">
      <h2>成品库 · 出货单</h2>
      <button
        class="btn"
        :disabled="!items.length"
        @click="paged ? $emit('transfer') : exportSlips(items)"
      >
        {{ paged ? '后台导出全部' : '导出 Excel' }}
      </button>
    </div>
    <div class="scroll" v-if="items.length">
      <table>
        <thead>
          <tr>
            <th>单号</th>
            <th>客户</th>
            <th>成品</th>
            <th>成品批号</th>
            <th>箱数</th>
            <th>发货时间</th>
            <th>操作</th>
          </tr>
        </thead>
        <tbody>
          <tr v-for="s in items" :key="s.id">
            <td>{{ s.slip }}</td>
            <td>{{ s.customer }}</td>
            <td>{{ s.product_name }}</td>
            <td>
              <button class="link" @click="$emit('lookup', s.batch)">
                {{ s.batch }}
              </button>
            </td>
            <td>{{ s.qty }}</td>
            <td>{{ date(s.at) }}</td>
            <td>
              <button
                class="link"
                @click="$emit('open', 'slip', { shipment: s })"
              >
                查看出货单
              </button>
            </td>
          </tr>
        </tbody>
      </table>
    </div>
    <div v-else class="empty">暂无出货记录</div>
  </section>
</template>
<style scoped>
.dispatch {
  margin-top: 18px;
}
</style>
