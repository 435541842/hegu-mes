import assert from 'node:assert/strict';
import { randomUUID } from 'node:crypto';
const base = process.env.BASE;
assert.equal(base, 'http://127.0.0.1:5281');
let cookie = '',
  checks = 0;
async function api(path, body, expected = 200) {
  const res = await fetch(base + '/api/v1/' + path, {
    method: body ? 'POST' : 'GET',
    headers: {
      Cookie: cookie,
      'Content-Type': 'application/json',
      'X-Mes': '1',
    },
    body: JSON.stringify(body),
  });
  const text = await res.text();
  if (expected === 'race') return res.status;
  assert.equal(res.status, expected, path + ' ' + text.slice(0, 300));
  if (res.headers.has('set-cookie'))
    cookie = res.headers.get('set-cookie').split(';')[0];
  checks++;
  return text ? JSON.parse(text) : {};
}
const login = (login) => api('login', { login });
const path = 'launch';
const read = () => api(path);
await api(path, undefined, 401);
await login('leader');
await api(path, undefined, 403);
await api('launch/purchase?po=PO-TEST', undefined, 403);
const evidence = '验收编号 A40',
  sign = { item: '整体验收', decision: '签核', evidence };
await api(path, { id: randomUUID(), revision: 0, ...sign }, 403);
await login('admin');
const admin2 = { login: 'second.40', password: 'Aa!' + randomUUID() };
await api('accounts', {
  ...admin2,
  fullName: '上线验收员',
  enabled: true,
  roleKey: 'admin',
  emergency: false,
  note: evidence,
});
const initial = await read();
assert(initial.demo && !initial.ready && !initial.signed);
assert.equal(initial.items.length, 15);
assert.equal(initial.facts.migration, 56);
assert(initial.facts.worker);
assert.deepEqual(initial.blockers, []);
assert.equal(Object.keys(initial.facts.refs).length, 17);
assert(initial.admins.includes(admin2.login));
assert.equal(initial.release, '7.6.0');
const write = (revision, data, status = 200) =>
  api(path, { id: randomUUID(), revision, ...data }, status);
await write(0, sign, 409);
const record = {
  id: randomUUID(),
  decision: '通过',
  item: initial.items[0],
  evidence,
};
const scope = {
  id: randomUUID(),
  item: '试点产线',
  decision: '通过',
  line: 1,
  evidence,
};
const pilot = { ...sign, item: '单线试点' };
const result = {
  item: '试点运行复盘',
  decision: '通过',
  evidence: '试点复盘记录',
};
await write(0, record, 409);
await write(0, { ...scope, line: 0 }, 422);
await write(0, { ...scope, line: 9999 }, 422);
const selected = await write(0, scope);
assert.deepEqual(selected, await write(0, scope));
await write(0, { ...scope, line: 2 }, 409);
const baseRevision = selected.revision;
await write(baseRevision, result, 409);
await write(baseRevision, { ...record, item: '自定义' }, 422);
await write(0, { ...record, evidence: ' ' }, 422);
const first = await write(baseRevision, record);
assert.deepEqual(await write(baseRevision, record), first);
await write(baseRevision, { ...record, evidence: '修改编号' }, 409);
const race = await Promise.all(
  ['通过', '通过'].map((decision) =>
    write(first.revision, { ...record, id: randomUUID(), decision }, 'race'),
  ),
);
assert.deepEqual(race.sort(), [200, 409]);
const fix = {
  id: randomUUID(),
  decision: '整改',
  item: initial.items.at(-1),
  owner: admin2.login,
  hours: 12,
  evidence: '点检缺少凭据',
};
const rev = (await read()).revision;
await write(rev, { ...fix, owner: 'leader' }, 422);
await write(rev, { ...fix, hours: 0 }, 422);
await write(rev, { ...fix, hours: 721 }, 422);
const assigned = await write(rev, fix);
assert.deepEqual(await write(rev, fix), assigned);
await write(rev, { ...fix, hours: 24 }, 409);
const progress = (decision) => ({
  item: fix.item,
  decision,
  evidence: '整改结果及凭据',
});
await write(assigned.revision, { ...scope, line: 2, id: randomUUID() }, 409);
await write(assigned.revision, progress('通过'), 409);
await write(assigned.revision, progress('提交复验'), 403);
await api('login', admin2);
const submitted = await write(assigned.revision, progress('提交复验'));
await write(submitted.revision, progress('通过'), 403);
await write(submitted.revision, progress('复验退回'), 403);
await write(submitted.revision, { ...fix, id: randomUUID() }, 409);
await login('admin');
const back = await write(submitted.revision, progress('复验退回'));
const due = (await read()).entries[0].due;
await api('login', admin2);
const again = await write(back.revision, progress('提交复验'));
await login('admin');
await write(again.revision, progress('通过'));
assert.equal((await read()).entries[0].due, due);
for (const item of initial.items.slice(0, -1))
  await write((await read()).revision, { item, decision: '通过', evidence });
const done = await read();
assert(done.complete && !done.signed);
await write(done.revision, sign, 409);
await write(done.revision, pilot, 403);
await api('login', admin2);
const trial = await write(done.revision, pilot);
const stage = await read();
assert(stage.pilotSigned && !stage.ready && !stage.pilotReady && !stage.signed);
assert.equal(stage.report.snapshot.scope.id, 1);
await write(trial.revision, sign, 409);
await write(trial.revision, { ...scope, id: randomUUID(), line: 2 }, 409);
await login('admin');
const reviewed = await write(trial.revision, result);
await write(reviewed.revision, sign, 403);
await api('login', admin2);
const approval = await write(reviewed.revision, sign);
const signed = await read();
assert(signed.signed && !signed.ready);
const proofs = signed.history[0].snapshot.proofs;
assert.equal(proofs.length, initial.items.length + 1);
assert.deepEqual(
  signed.report.snapshot.corrections.map((x) => x.decision),
  ['复验退回', '提交复验'],
);
assert.equal(signed.report.seq, approval.revision);
assert(proofs.every((r) => r.decision === '通过'));
assert.equal(proofs.find((r) => r.item === fix.item).owner, admin2.login);
await write(approval.revision, { ...record, id: randomUUID() }, 409);
await write(approval.revision, { ...pilot, decision: '撤回' }, 409);
const gate = (decision) => ({
  item: '扩线准入',
  decision,
  evidence,
  ...(decision === '撤回' ? {} : { assessment: signed.facts.assessment.token }),
});
assert.equal(signed.facts.assessment.shifts.length, 0);
assert(!signed.expansion.admitted);
await write(approval.revision, gate('签核'), 409);
await write(approval.revision, { ...gate('通过'), assessment: 'old' }, 409);
const filing = { ...gate('通过'), id: randomUUID() };
const applied = await write(approval.revision, filing);
assert.deepEqual(await write(approval.revision, filing), applied);
await write(approval.revision, { ...filing, assessment: 'changed' }, 409);
await write(applied.revision, gate('签核'), 403);
await login('admin');
const admitted = await write(applied.revision, gate('签核'));
const demoGate = await read();
assert.equal(demoGate.expansion.status, '签核');
assert(!demoGate.expansion.admitted);
assert.equal(demoGate.report.snapshot.fullSeq, approval.revision);
const incident = (decision) => ({ item: '试运行异常', decision, evidence });
const assignedIssue = await write(admitted.revision, {
  ...incident('整改'),
  owner: admin2.login,
  hours: 2,
});
const stopped = await read();
assert(
  stopped.expansion.unresolved &&
    !stopped.expansion.qualified &&
    !stopped.expansion.status,
);
await write(assignedIssue.revision, gate('通过'), 409);
await write(assignedIssue.revision, incident('提交复验'), 403);
await api('login', admin2);
const submittedIssue = await write(
  assignedIssue.revision,
  incident('提交复验'),
);
await write(submittedIssue.revision, incident('通过'), 403);
await login('admin');
const fixed = await write(submittedIssue.revision, incident('通过'));
await write(fixed.revision, gate('签核'), 409);
const newCheck = await write(fixed.revision, gate('通过'));
await api('login', admin2);
await write(newCheck.revision, gate('签核'), 403);
const cancelled = await write(newCheck.revision, gate('撤回'));
const withdrawn = await write(cancelled.revision, {
  ...sign,
  decision: '撤回',
});
await write(withdrawn.revision, { ...pilot, decision: '撤回' });
assert(!(await read()).reviewed);
assert(!(await read()).signed);
for (let k = 0; k < 11; k++)
  await write((await read()).revision, {
    ...record,
    id: randomUUID(),
    decision: '整改',
    owner: 'admin',
    hours: 12,
  });
const last = await read();
assert.equal(last.history.length, 20);
assert(last.more && !last.complete);
let page = last;
const archive = [...last.history];
while (page.more) {
  const cursor = archive.at(-1).seq;
  page = await api(path + '?before=' + cursor);
  assert(
    page.history.length &&
      page.history[0].seq < cursor &&
      page.history.length <= 20,
  );
  archive.push(...page.history);
}
assert(archive.length > 40 && archive.at(-1).item === '试点产线');
assert.equal(new Set(archive.map((e) => e.seq)).size, archive.length);
assert.deepEqual(
  archive.find((e) => e.seq === approval.revision).snapshot.proofs,
  proofs,
);
await api('launch/purchase?po=missing', undefined, 404);
const headers = (await fetch(base + '/')).headers;
assert.match(headers.get('content-security-policy'), /frame-ancestors 'none'/);
assert.equal(headers.get('referrer-policy'), 'no-referrer');
console.log(
  'Launch readiness, Worker, separation, race, retry, rehearsal, withdrawal and cursor passed',
  checks,
);
