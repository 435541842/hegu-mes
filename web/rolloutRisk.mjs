import { createServer } from 'node:http';
import assert from 'node:assert/strict';
import { randomUUID } from 'node:crypto';
import { setTimeout as pause } from 'node:timers/promises';
import { writeFileSync } from 'node:fs';

// Only called from the isolated rollout rehearsal, with its validated test schema.
export async function exerciseRisks({
  admin,
  peer,
  qa,
  client,
  sql,
  read,
  schema,
}) {
  assert.match(schema, /^test_[0-9a-f]{32}$/);
  const route = 'operations/alerts';
  const scan = (who = admin) => who.api(route + '/scan', {});
  const list = async () =>
    (await admin.api(route + '?rollout=true&tab=全部')).rows;
  const messages = async (c) =>
    (await c.api('messages?category=operations')).items.filter(
      (m) => m.title.includes('灰度预警') && m.title.includes('安灯'),
    );
  await qa.api(route + '?rollout=true', undefined, 403);
  await qa.api(route + '/scan', {}, 403);
  const worker = client();
  await worker.login('worker');
  const call = (action = 'call', ticket = 0) =>
    worker.api('andon', {
      id: randomUUID(),
      line: 10,
      device: 'D01',
      kind: '缺料',
      note: '灰度监控隔离演练',
      action,
      ticket,
      revision: ticket ? 1 : 0,
    });
  const delivered = [];
  const hook = createServer(async (req, res) => {
    let body = '';
    for await (const part of req) body += part;
    if (req.url !== '/rollout') return res.writeHead(404).end();
    delivered.push(JSON.parse(body).text.content);
    res
      .writeHead(200, { 'Content-Type': 'application/json' })
      .end('{"errcode":0}');
  });
  await new Promise((ok, fail) =>
    hook.once('error', fail).listen(5396, '127.0.0.1', ok),
  );
  hook.unref();
  const targets = (minutes) => ({
    minutes,
    day: ['@review.73', 'LAB74'],
    night: ['@review.73', 'LAB74'],
  });
  await admin.api('operations/notifications', {
    id: randomUUID(),
    severity: '关注',
    revision: 0,
    spec: {
      enabled: true,
      template: '值班 {单号} {标题} {阶段}',
      levels: [targets(0), targets(10), targets(30)],
    },
  });
  // Shorten the wait in the disposable schema only. No system time or existing history is edited.
  sql(`create function test_risk_clock() returns trigger language plpgsql as $$
    begin
      if new.kind='andon' then
        new.raised=new.raised-case when new.event=1 then interval '9 minutes 55 seconds' else interval '31 minutes' end;
      end if;
      return new;
    end $$;
    create trigger test_accelerated before insert on rollout_incidents for each row execute function test_risk_clock()`);
  const first = await call();
  // No scan request or browser action: wait for the background sampler.
  const limit = Date.now() + 32000;
  while (!(await list()).some((r) => r.active && r.risk.kind === 'andon')) {
    assert(Date.now() < limit, '后台巡检未发现灰度安灯');
    await pause(450);
  }
  await Promise.all([scan(), scan(peer)]);
  const hits = (await list()).filter((r) => r.risk.kind === 'andon');
  assert.equal(hits.length, 1);
  const { id, risk } = hits[0];
  assert.equal(
    (await admin.api(route + '?rollout=true&severity=严重')).rows.some(
      (r) => r.id === id,
    ),
    false,
  );
  const detail = async () => (await admin.api(route + '?alert=' + id)).detail;
  const handle = async (who, action, status = 200) =>
    who.api(
      route,
      {
        id: randomUUID(),
        alert: id,
        revision: (await detail()).revision,
        action,
        note: '灰度风险隔离测试证据',
      },
      status,
    );
  assert.deepEqual(
    [risk.line, risk.wave, risk.operator_login, risk.approver],
    [10, 1, 'admin', 'review.73'],
  );
  assert.deepEqual(
    risk.notices.map((n) => [n.stage, n.recipient]),
    [[0, 'admin']],
  );
  const m = await messages(admin);
  assert.equal(m.length, 1);
  await admin.api('messages/read', { tokens: [m[0].token], seen: true });
  assert.equal((await messages(admin))[0].seen, true);
  assert.equal((await messages(qa)).length, 0);
  await handle(admin, '认领');
  assert.equal(sql('select count(*) from notify_queue where alert=' + id), '3');
  await pause(Math.max(0, Date.parse(risk.next_due) - Date.now() + 150));
  await Promise.all([scan(), scan(peer)]);
  const escalated = (await detail()).risk;
  assert.equal(Date.parse(risk.next_due) - Date.parse(risk.raised), 600000);
  assert.equal(
    Date.parse(escalated.next_due) - Date.parse(risk.raised),
    1800000,
  );
  assert.equal(escalated.raised, risk.raised);
  assert.deepEqual(
    escalated.notices.map((n) => n.recipient),
    ['admin', 'review.73'],
  );
  assert.equal((await messages(peer)).length, 1);
  assert.equal(
    sql(
      'select count(*) from notify_queue where alert=' +
        id +
        " and stage>0 and state='待发送'",
    ),
    '2',
  );
  assert(
    delivered.some(
      (text) => text.includes('#' + id + ' ') && text.includes('安灯'),
    ),
  );
  assert.equal(
    sql(
      'select count(*) from notify_queue where alert=' +
        id +
        " and channel='站内信'",
    ),
    '0',
  );
  await handle(admin, '提交处理');
  await handle(admin, '复核关闭', 403);
  await handle(peer, '复核关闭', 409);
  await call('cancel', first.ticket);
  await scan();
  assert.equal((await detail()).active, false);
  assert.equal(
    sql(
      'select count(*) from notify_queue where alert=' +
        id +
        " and stage>0 and state='已取消'",
    ),
    '2',
  );
  const repeat = await call();
  await scan(peer);
  const next = await detail();
  assert.equal(next.state, '处理中');
  assert(next.risk.event > risk.event);
  assert.deepEqual(
    next.risk.notices.map((n) => [n.stage, n.recipient]),
    [
      [0, 'admin'],
      [1, 'review.73'],
      [2, 'admin'],
      [2, 'review.73'],
    ],
  );
  assert.equal((await messages(admin)).filter((n) => !n.seen).length, 2);
  assert.deepEqual((await read()).rollout.allowed, [9, 10]);
  assert.throws(() => sql('delete from rollout_notices where alert=' + id));
  assert.throws(() => sql('delete from rollout_incidents where alert=' + id));
  const endpoint = 'operations/rollout-review';
  await qa.api(endpoint, undefined, 403);
  for (const bad of ['days=4', 'wave=-1', 'before=4', 'revision=2', 'kind=123'])
    await admin.api(endpoint + '?' + bad, undefined, 422);
  const review = (more = '') =>
    peer.api(endpoint + '?line=10&wave=1&kind=andon' + more);
  const report = await review();
  const s = report.summary;
  assert.deepEqual(
    [
      s.tickets,
      s.cycles,
      s.active,
      s.repeated,
      s.reopened,
      s.escalated,
      s.broadcast,
      s.deliveries,
      s.missing,
    ],
    [1, 2, 1, 1, 0, 2, 1, 6, 1],
  );
  assert.equal(report.lines[0].line, 10);
  assert.equal(report.rows[0].responded, null);
  assert.equal(report.rows[0].recovered, null);
  assert(report.rows[1].responded && report.rows[1].recovered);
  assert.equal(s.response, report.rows[1].response_seconds);
  assert.equal(s.recovery, report.rows[1].recovery_seconds);
  const older = await review(
    '&days=7&before=' + id + '&revision=' + next.risk.event,
  );
  assert.deepEqual(older.rows, [report.rows[1]]);
  assert.deepEqual(older.summary, s);
  assert.equal((await review('&pilot=99999999')).summary.cycles, 0);
  assert.equal(
    (await admin.api(endpoint + '?days=90&line=9&kind=andon')).rows.length,
    0,
  );
  return {
    id,
    async close() {
      await call('cancel', repeat.ticket);
      await scan();
      assert.equal((await review()).summary.pending, 1);
      await handle(admin, '提交处理');
      await handle(peer, '退回');
      await handle(admin, '提交处理');
      await handle(peer, '复核关闭');
      assert.equal((await detail()).state, '已关闭');
      sql(
        'drop trigger test_accelerated on rollout_incidents;drop function test_risk_clock()',
      );
      const after = await review();
      assert.deepEqual(
        [
          after.summary.closed,
          after.summary.pending,
          after.summary.missing,
          after.summary.returned,
        ],
        [1, 0, 0, 1],
      );
      const third = await call();
      await scan();
      const relapse = await review();
      const newId = relapse.rows[0].alert;
      assert.notEqual(newId, id);
      assert.equal(relapse.rows[0].prior_alert, id);
      assert.deepEqual(
        [
          relapse.summary.repeated,
          relapse.summary.reopened,
          relapse.summary.tickets,
        ],
        [1, 1, 2],
      );
      assert.match(relapse.lines[0].advice, /未恢复/);
      await call('cancel', third.ticket);
      await scan();
      for (const [who, action] of [
        [admin, '认领'],
        [admin, '提交处理'],
        [peer, '复核关闭'],
      ]) {
        const detail = (await who.api(route + '?alert=' + newId)).detail;
        await who.api(route, {
          id: randomUUID(),
          alert: newId,
          revision: detail.revision,
          action,
          note: '复盘结案后再次触发验证',
        });
      }
      const done = (await review()).summary;
      assert.deepEqual(
        [done.closed, done.active, done.cycles, done.reopened],
        [2, 0, 3, 1],
      );
      writeFileSync(
        '.local/rollout-review.json',
        JSON.stringify(
          {
            release: next.release,
            demo: report.demo,
            cycles: done.cycles,
            closed: done.closed,
            repeated: done.repeated,
            reopened: done.reopened,
            returned: done.returned,
            firstTwo: {
              broadcast: s.broadcast,
              deliveries: s.deliveries,
              missing: s.missing,
            },
            cursor: true,
            roleChecked: true,
          },
          null,
          2,
        ),
      );
      hook.close();
      writeFileSync(
        '.local/rollout-risk.json',
        JSON.stringify(
          {
            release: next.release,
            demo: true,
            syntheticClock: true,
            backgroundScan: true,
            line: risk.line,
            wave: risk.wave,
            oneCase: hits.length === 1,
            first: [0, 'admin'],
            escalation: [10, 30],
            firstCycle: escalated.notices.length,
            secondCycle: next.risk.notices.length,
            independentReview: true,
            policyCancelled: true,
            loopback: true,
            unchangedScope: true,
          },
          null,
          2,
        ),
      );
      console.log(
        '灰度风险首报、并发去重、两级升级、认领不重计、恢复取消、复发与独立复核通过',
      );
    },
  };
}
