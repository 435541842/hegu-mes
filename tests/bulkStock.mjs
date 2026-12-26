import assert from "node:assert/strict";
import { randomUUID } from "node:crypto";

export async function bulkScenario({
  api,
  act,
  batch,
  info,
  note,
  product,
  design,
  route,
  activate,
  login,
  read,
  run,
  step,
  sample,
  lot,
  photo,
  household,
}) {
  const desk = async () => (await api("process/bulk?batch=" + batch)).detail;
  const post = (action, revision, extra = {}, status) =>
    api(
      "process/bulk",
      {
        id: randomUUID(),
        source: batch,
        factory: "MAIN",
        action,
        revision,
        note,
        ...extra,
      },
      status,
    );
  const vessel = "V80",
    intake = {
      id: randomUUID(),
      minutes:
        process.env.BROWSER_TEST === "1" || process.env.BULK_EXPIRY === "1"
          ? 1
          : 600,
    };
  assert.equal((await desk()).revision, 0);
  await login("worker");
  await post("入库", 0, intake, 403);
  await login("warehouse");
  await post("入库", 0, { ...intake, minutes: -1 }, 422);
  await post("入库", 0, intake);
  await post("入库", 0, intake);
  assert.equal((await desk()).kg, 4);
  await login("admin");
  await step("开始", 12, {}, 409);
  const split = { vessel, destination: "DRUM-81", kg: 2 };
  assert.deepEqual(
    (
      await Promise.all([1, 2].map(() => post("分装", 1, split, "race")))
    ).sort(),
    [200, 409],
  );
  assert.equal((await api("process/bulk?q=DRUM-81")).rows[0].bulk, info.bulk);
  const request = randomUUID();
  await post("申请报损", 2, { id: request, vessel, kg: 0.25 });
  await post("批准报损", 3, { request }, 403);
  await post("领用", 3, { batch, vessel, kg: 2 }, 409);
  await login("qc");
  await post("批准报损", 3, { request });
  await login("admin");
  await post("领用", 4, { batch: household.batch, vessel, kg: 1 }, 409);
  await route("提交", 0, { ...design, line: 10 });
  await login("qc");
  await route("发布", 1, { line: 10 });
  await login("admin");
  await activate("提交", 0, { industry: "cosmetics", line: 10 });
  await login("qc");
  await activate("发布", 1, { line: 10 });
  await login("admin");
  const order = await act("order", { line: 10, product, qty: 2 });
  const target = (await act("start", { wo: order.wo })).batch;
  await post("领用", 4, { batch: target, vessel, kg: 1 }, 409);
  await run(
    "clearance",
    "清场",
    0,
    { batch: target, vessel: "DRUM-81", photo, units: 2 },
    409,
  );
  await run("clearance", "清场", 0, {
    batch: target,
    vessel: "V82",
    photo,
    units: 2,
  });
  const use = { batch: target, vessel, kg: 1 };
  const before = await api("state?compact=1");
  await post("领用", 4, use);
  const updated = await api(
    "state?compact=1",
    undefined,
    200,
    "",
    before.cursor,
  );
  assert.equal(updated.partial, true);
  assert.equal(
    updated.batches.find((x) => x.code === target).industry.bulk,
    info.bulk,
  );
  await post("领用", 5, { ...use, kg: 1.5, vessel: "DRUM-81" });
  const current = await read(target);
  assert.equal(current.industry.bulk, info.bulk);
  assert.equal(current.industry.bulk_code, "BULK80");
  assert.equal(current.stage.name, "灌装");
  await act("issue", { batch: target, lot, target: "D01", qty: 1 }, 409);
  const advance = (action, n, extra = {}, status) =>
    run("steps", action, n, { batch: target, ...extra }, status);
  await advance("开始", 1, {}, 409);
  const bottles = await act("receive", {
    material: "PK81",
    made: (await api("state")).today,
    qty: 5,
    supplier: "演练",
    zone: "包材库",
  });
  await act("issue", {
    batch: target,
    lot: bottles.lot,
    target: "D01",
    qty: 2,
  });
  for (let n = 0; n < 2; n++)
    await act("feed", {
      batch: target,
      lot: bottles.lot,
      terminal: "test-a",
      qty: 1,
    });
  await advance("开始", 1);
  await advance("记录", 2, { values: ["15"] });
  await run("clearance", "首件", 3, { batch: target, photo });
  await act("report", { batch: target, qty: 3 }, 409);
  for (let i = 0; i < 2; i++) {
    const report = await act("report", { batch: target, qty: 1 });
    if (!report.confirmed)
      await act("confirm", { batch: target, report: report.id });
  }
  await advance("完成", 3, {}, 409);
  await post("退回", 6, { ...use, kg: 1 }, 409);
  await post("退回", 6, { ...use, kg: 0.5 });
  await advance("完成", 3);
  await act("close", { batch: target });
  await act("stock", { batch: target });
  const job = await act("print", { batch: target, qty: 2 });
  await act("printed", { batch: target, job: job.id, qty: 2 });
  await act("label", { batch: target, qty: 2 });
  const test = async (code, b, stage) => {
    const ready = (await api("lab/samples")).ready.find(
      (x) => x.batch === b && x.stage === stage,
    );
    assert.ok(ready, stage);
    const { line, publication, lot, retest } = ready;
    await sample(code, "登记", 0, {
      line,
      publication,
      lot,
      batch: b,
      retest,
      quantity: "2",
      unit: "份",
      location: "A81",
    });
    await login("qc");
    await sample(code, "检验", 1, {
      point: 1,
      value: "符合",
      evidence: code + "-R",
    });
    await login("leader");
    await sample(code, "复核", 2);
    await login("admin");
    await sample(code, "终审通过", 3);
  };
  await test("FINAL81", target, "成品");
  await act("release", { batch: target, qty: 2 });
  const ship = { batch: target, qty: 1, customer: "演练" };
  await act("ship", ship);
  const state = await desk();
  assert.deepEqual(state.balance, {
    stored: 1.75,
    held: 0,
    lost: 0.25,
    remaining: 0,
    used: 2,
    difference: 0,
  });
  assert.ok(
    (await api("ebr?batch=" + target + "&section=料体库存")).rows.length >= 4,
  );
  await post("料体完工", 7);
  assert.deepEqual((await api("ebr?batch=" + batch)).live.gaps, []);
  assert.equal((await read(target)).industry.managed.used, 2);
  if (process.env.BROWSER_TEST === "1" || process.env.BULK_EXPIRY === "1") {
    const wait = Math.max(0, Date.parse(state.deadline) - Date.now() + 200);
    assert.ok(wait <= 62000);
    await new Promise((resolve) => setTimeout(resolve, wait));
    assert.equal((await desk()).expired, true);
    await post("分装", 8, { ...split, destination: "V83", kg: 0.1 }, 409);
    await test("RETEST81", batch, "到期复检");
    const recheck = (await desk()).pending;
    const extension = { request: recheck, minutes: 120 };
    await post("批准延期", 9, extension, 403);
    const officer = { login: "approve.81", password: randomUUID() + "!Aa1" };
    await api("accounts", {
      ...officer,
      roleKey: "qc",
      fullName: "独立延期审核",
      enabled: true,
      note: "料体延期演练",
    });
    await api("login", officer);
    await post("批准延期", 9, extension);
    await login("admin");
    assert.equal((await desk()).expired, false);
    await post("批准延期", 10, extension, 409);
    console.log("真实到期、复检终审、异人延期与重复使用拦截通过");
  }
  // Same product and recipe, two independently approved lots. The first draw binds even after a return.
  const next = async (line, vessel) => {
    const { wo } = await act("order", { line, product, qty: 1 });
    const { batch: b } = await act("start", { wo });
    await run("clearance", "清场", 0, { batch: b, vessel, photo, units: 1 });
    return b;
  };
  await activate("提交", 2, { industry: "cosmetics" });
  await login("qc");
  await activate("发布", 3);
  await login("admin");
  const second = await next(12, "V83");
  await act("issue", { batch: second, lot, target: "D01", qty: 2 });
  for (let n = 0; n < 12; n += 3) {
    await step("开始", n, { batch: second });
    await step("记录", n + 1, { batch: second, values: ["15"] });
    if (!n)
      for (let k = 0; k < 2; k++)
        await act("feed", { batch: second, lot, terminal: "test-a", qty: 1 });
    await step("完成", n + 2, { batch: second });
  }
  await test("SECOND81", second, "半成品");
  await post("入库", 0, { source: second, minutes: 120 });
  const another = await next(10, "V84");
  const rev = (await desk()).revision;
  await post("领用", rev, { batch: another, vessel, kg: 1 });
  await post("退回", rev + 1, { batch: another, vessel, kg: 1 });
  await post(
    "领用",
    1,
    { batch: another, source: second, vessel: "V83", kg: 1 },
    409,
  );
  await post("领用", rev + 2, { batch: another, vessel, kg: 1 });
  assert.equal((await read(another)).industry.bulk, info.bulk);
  assert.equal((await desk()).balance.difference, 0);
  await login("qc");
  await sample("BULK80", "检验", 4, {
    point: 2,
    value: "异常",
    evidence: "OBS81",
  });
  await login("admin");
  await step("开始", 1, { batch: another }, 409);
  await act("ship", ship, 409);
  assert.equal((await read(target)).industry.bulk_phase, "隔离");
  assert.ok(
    (await api("ebr?batch=" + target)).live.gaps.includes(
      "料体或成品检验未通过",
    ),
  );
}
