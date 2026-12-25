import assert from 'node:assert/strict';
import { randomUUID } from 'node:crypto';
import { photo } from './inspection-photo.mjs';
import { writeFileSync } from 'node:fs';

// Exercise the same HTTPS endpoints used on the floor, never manufacture proof rows in SQL.
export async function trialOrder(site, peer) {
  await site.act('material', {
    code: 'RM71',
    name: '试运行物料',
    kind: '主料',
    unit: '袋',
    days: 90,
  });
  await site.act('product', {
    code: 'P71',
    name: '试运行成品',
    bom: 'RM71',
    mode: '手动',
  });
  const { wo } = await site.act('order', { product: 'P71', line: 1, qty: 10 });
  const other = await site.act('order', { product: 'P71', line: 2, qty: 10 });
  await site.act('start', { wo }, 409);
  await peer.act('start', { wo: other.wo }, 409);
  return { wo, other: other.wo };
}

export async function trialRun(site, station, peer, qa, order, revision) {
  const review = (batch) =>
    site.api(
      'launch',
      {
        id: randomUUID(),
        revision,
        item: '试点运行复盘',
        decision: '通过',
        evidence: '缺少完整生产记录',
        batch,
      },
      409,
    );
  await review('');
  await peer.act('start', { wo: order.other }, 409);
  const qty = 10;
  const batch = await produceTrial(site, station, qa, order.wo, review, { routed: true });
  const trial = (await peer.api('launch')).facts.trial;
  assert.equal(trial.batch.code, batch);
  assert.equal(trial.confirmed, qty);
  assert.equal(trial.feeds, 2);
  assert(trial.eligible && trial.inspected && !trial.gaps.length);
  await review('OTHER-BATCH');
  writeFileSync(
    process.env.MES_LAB + '/trial.json',
    JSON.stringify(trial, null, 2),
  );
  console.log(
    '单线试运行通过，跨线拦截、在线投料、离线补传、报工、打印、终检及批次放行已验证',
  );
  return batch;
}

export async function produceTrial(site, station, qa, wo, review, { routed = false } = {}) {
  const lot = 'TRIAL-71',
    qty = 10;
  const { batch } = await site.act('start', { wo });
  await site.act('receive', {
    material: 'RM71',
    qty: 2,
    lot,
    supplier: '隔离演练',
    made: (await site.api('state')).today,
  });
  await qa.act('inspect', { batch, kind: '清场', passed: true, photo });
  await site.act('issue', { batch, lot, qty: 2, target: 'D01' });
  const step = (action, revision, values) =>
    station.api('process/steps', {
      id: randomUUID(), factory: 'MAIN', batch, revision, action, values,
      device: 'D01', terminal: station.terminal, note: '试点工艺参数',
    });
  if (routed) {
    await step('开始', 0);
    await step('记录', 1, ['100']);
  } else {
    // The rollout fixture has no published route and must remain unbound.
    assert.equal((await qa.api('process?batch=' + batch)).current, undefined);
  }
  const feed = { id: randomUUID(), batch, lot, qty: 1 };
  await station.act('feed', feed);
  await station.act('feed', feed);
  const { id: grant } = await station.act('reserve', { batch, lot, qty: 1 });
  const sync = {
    id: randomUUID(),
    batch,
    lot,
    grant,
    qty: 1,
    occurred: new Date().toISOString(),
  };
  await station.act('sync', sync);
  await station.act('sync', sync);
  await station.act('settle', { batch, grant });
  await qa.act('inspect', { batch, kind: '首袋喷码', photo, passed: true });
  await qa.act('inspect', {
    batch,
    kind: '巡检',
    grams: 80,
    metal: true,
    seal: true,
    weightOk: true,
  });
  await station.act('report', { batch, qty });
  if (routed) {
    await step('完成', 2);
    assert.equal((await qa.api('process?batch=' + batch)).current.state, '已完成');
  }
  await review(batch);
  const job = (await station.act('print', { batch, qty })).id;
  await station.act('printed', { batch, job, qty });
  await station.act('label', { batch, qty });
  await station.act('close', { batch });
  await station.act('stock', { batch });
  await qa.act('inspect', { batch, kind: '终检', passed: true });
  await qa.act('release', { batch, qty: 1 });
  return batch;
}
