import assert from 'node:assert/strict';
import { randomUUID } from 'node:crypto';
import { writeFileSync } from 'node:fs';

export async function verifyIndustry(main, east, viewer) {
  const read = async (c) => c.api('industry');
  const start = await read(main);
  assert.equal(start.demo, true);
  assert.equal(start.board.factory, 'MAIN');
  assert.equal(start.production.code, 'food');
  assert.equal(start.board.latest, null);
  assert.equal(start.templates.length, 3);
  const options = ['实验室管理', '稳定性考察'];
  const profile = { code: 'cosmetics', unit: 'kg', mode: 'ODM', options };
  const job = (action, revision, extra = {}) => ({
    action,
    revision,
    id: randomUUID(),
    factory: 'MAIN',
    note: '行业方案独立核验',
    ...extra,
  });
  const save = job('保存', 0, { profile });
  await viewer.api('industry', undefined, 403);
  await viewer.api('industry', save, 403);
  await east.api('industry', save, 409);
  await main.api('industry?before=-1', undefined, 422);
  for (const wrong of [
    { unit: '箱' },
    { options: ['冷链暂存'] },
    { code: 'unknown' },
    { mode: '随意' },
  ]) {
    await main.api(
      'industry',
      { ...save, profile: { ...profile, ...wrong } },
      422,
    );
  }
  const account = { login: 'industry.76', password: randomUUID() + '!aB1' };
  await main.api('accounts', {
    ...account,
    fullName: '行业配置复核',
    roleKey: 'admin',
    enabled: true,
    emergency: false,
    note: '行业验证',
  });
  let cookie = '';
  const review = async (input, status = 200) => {
    const res = await fetch(
      process.env.BASE + '/api/v1/' + (input ? 'industry' : 'login'),
      {
        method: 'POST',
        headers: { 'Content-Type': 'application/json', 'X-Mes': '1', cookie },
        body: JSON.stringify(input || account),
      },
    );
    assert.equal(res.status, status, await res.text());
    if (!input) cookie = res.headers.get('set-cookie').split(';')[0];
  };
  await review();
  const outputs = await Promise.all([
    main.api('industry', save),
    main.api('industry', save),
  ]);
  assert.deepEqual(outputs, [{ revision: 1 }, { revision: 1 }]);
  await main.api('industry', { ...save, note: '伪造提交内容' }, 409);
  await main.api('industry', job('发布', 1), 403);
  await review(job('发布', 1, { profile }), 422);
  await review(job('发布', 1));
  const pub = (await read(main)).board.published;
  assert.equal(pub.revision, 2);
  assert.equal(pub.profile.code, 'cosmetics');
  assert.deepEqual(pub.profile.options, ['稳定性考察', '实验室管理']);
  assert(pub.snapshot.modules.includes('客户配方保密'));
  assert.equal((await read(east)).board.latest, null);
  await east.api('industry', {
    ...save,
    factory: 'EAST',
    profile: { code: 'household', mode: '自主生产', unit: '桶', options: [] },
  });
  assert.equal((await read(east)).board.latest.profile.code, 'household');
  const race = await Promise.all(
    [1, 2].map(() => main.api('industry', job('恢复', 2), 'race')),
  );
  assert.deepEqual(race.sort(), [200, 409]);
  await review(job('退回', 3));
  assert.equal((await read(main)).board.published.revision, 2);
  await main.api('industry', job('恢复', 4, { source: 1 }), 409);
  await main.api('industry', job('恢复', 4));
  await review(job('发布', 5));
  assert.equal((await read(main)).board.published.profile.code, 'food');
  await main.api('industry', job('恢复', 6, { source: 2 }));
  await review(job('发布', 7));
  const after = await read(main);
  assert.deepEqual(after.board.published.snapshot, pub.snapshot);
  assert.equal(after.production.code, 'food');
  assert.deepEqual(
    [after.board.running, after.board.grants, after.board.waiting],
    [start.board.running, start.board.grants, start.board.waiting],
  );
  assert.equal(after.board.history.length, 8);
  assert.equal((await main.api('industry?before=3')).board.history.length, 2);
  assert.equal((await read(east)).board.history.length, 1);
  assert.deepEqual(await main.api('industry', save), { revision: 1 });
  writeFileSync(
    '.local/industry.json',
    JSON.stringify(
      {
        release: after.release,
        demo: after.demo,
        factories: 2,
        templates: start.templates.length,
        revision: after.board.published.revision,
        production: after.production.code,
        target: pub.profile.code,
        isolated: true,
        independent: true,
        restored: true,
        conflict: true,
        idempotent: true,
      },
      null,
      2,
    ),
  );
  console.log('行业配置跨厂隔离、并发、复核、发布、恢复及生产规则隔离通过');
}
