import { photo } from './inspection-photo.mjs'
import assert from "node:assert/strict";
import { randomUUID } from "node:crypto";
const base = process.env.BASE;
assert.equal(base, "http://127.0.0.1:5281");
let cookie = "",
  checks = 0;
async function api(path, body, expected = 200) {
  const res = await fetch(base + "/api/v1/" + path, {
    method: body ? "POST" : "GET",
    headers: {
      Cookie: cookie,
      "Content-Type": "application/json",
      "X-Mes": "1",
    },
    body: JSON.stringify(body),
  });
  const text = await res.text();
  if (expected === "race") return res.status;
  assert.equal(res.status, expected, path + " " + text.slice(0, 300));
  if (res.headers.has("set-cookie"))
    cookie = res.headers.get("set-cookie").split(";")[0];
  checks++;
  return text ? JSON.parse(text) : {};
}
const login = (login) => api("login", { login });
const act = (name, p, status) =>
  api(
    "actions/" + name,
    { device: "D01", terminal: "test-a", id: randomUUID(), ...p },
    status,
  );
await login("admin");
const state = await api("state"),
  made = state.today;
const free = state.lines.filter(
  (l) =>
    !state.orders.some((o) => o.line === l.id && o.state === "生产中") &&
    !l.config.stations,
);
const line =
  free.at(-1)?.id ||
  state.lines.find(
    (l) => !state.orders.some((o) => o.line === l.id && o.state === "生产中"),
  )?.id;
assert.ok(line);

const ledger = async (lot) => (await api("lot-ledger?lot=" + lot)).balance;
const inspect = (batch, kind) =>
  act("inspect", {
    batch,
    kind,
    passed: true,
    photo,
    metal: true,
    seal: true,
    weightOk: true,
    grams: 100,
  });

const product = "PLM27",
  note = "研发验收",
  food = "FO27",
  other = "FR27",
  bag = "PK27",
  bag2 = "PT27";
const view = (section, q = "", extra = {}) =>
  api("plm?" + new URLSearchParams({ section, q, ...extra }));
const impact = (version) => view("impact", "", { product, version });
const facts = {
  material: food,
  version: 0,
  energy: 1300,
  protein: 10,
  fat: 3,
  carbs: 60,
  sodium: 120,
  allergens: ["小麦"],
  evidence: "测试报告",
  note,
};
const design = {
  product,
  name: "烘焙麦片",
  packs: 10,
  grams: 100,
  packaging: "A01",
  life: 120,
  processing: 1.2,
  process: "混合后分装",
  parts: [
    { material: food, rate: 1 },
    { material: bag, rate: 10 },
  ],
  note,
};
for (const [code, name, pack, price] of [
  [food, "小麦", false, 8],
  [other, "燕麦", false, 10],
  [bag, "包装袋 A", true, 0.1],
  [bag2, "包装袋 B", true, 0.2],
]) {
  await act("material", {
    code,
    name,
    kind: pack ? "包材" : "主料",
    kg: pack ? undefined : 1,
    unit: pack ? "个" : "袋",
    days: 180,
  });
  await act("costInput", {
    kind: "标准价",
    target: code,
    price,
    revision: 0,
    note,
  });
  await act("receive", {
    lot: "L-" + code,
    material: code,
    qty: 100,
    made,
    zone: pack ? "包材库" : "原料库",
    supplier: "研发测试",
  });
}
const draft = await act("plmCreate", design);
assert.equal(draft.estimate.nutrition, null);
const cmd = (version, revision, extra = {}) => ({
  product,
  version,
  revision,
  note,
  ...extra,
});
const trial = (version, revision = 1, decision = "通过") =>
  cmd(version, revision, {
    decision,
    trial: randomUUID(),
    inputKg: 12,
    outputKg: 10,
  });
await act("plmTrial", trial(1));
await act("plmSubmit", cmd(1, 2), 422);
await act("plmWithdraw", cmd(1, 2));
await act(
  "product",
  {
    code: product,
    name: "绕过审批",
    bom: food,
    rates: "1",
    caseKg: 1,
    mode: "手动",
  },
  409,
);
await act("order", { product, line, qty: 4 }, 422);
await act("plmFacts", { ...facts, protein: 60 }, 422);
await act("plmFacts", { ...facts, allergens: [] }, 422);
await act("plmFacts", { ...facts, material: bag }, 422);
await act("plmFacts", facts);
await act("plmFacts", facts, 409);
await act("plmFacts", {
  ...facts,
  material: other,
  allergens: [],
  confirmedNone: true,
});
assert.equal((await view("facts")).rows.length, 2);
await act(
  "plmCreate",
  { ...design, parts: [design.parts[0], design.parts[0]] },
  422,
);
await act(
  "plmCreate",
  { ...design, parts: [{ material: "INVALID", rate: 1 }] },
  422,
);
const v2 = await act("plmCreate", design);
assert.equal(v2.estimate.totalCost, 10.2);
assert.equal(v2.estimate.nutrition.protein, 10);
assert.deepEqual(v2.estimate.allergens, ["小麦"]);
await act("plmSubmit", cmd(2, 1), 409);
const failed = trial(2, 1, "失败");
await act("plmTrial", failed);
await act("plmSubmit", cmd(2, 2), 409);
await act("plmTrial", { ...failed, revision: 2 }, 409);
await act("plmTrial", trial(2, 2));
await act("plmSubmit", cmd(2, 3));
await act("plmReview", cmd(2, 4, { decision: "通过" }), 403);
await login("qc");
await act("plmReview", cmd(2, 4, { decision: "通过" }));
await login("admin");
const release = {
  ...cmd(2, 5, { token: (await impact(2)).token }),
  id: randomUUID(),
};
assert.equal((await act("plmRelease", release)).status, "生效");
assert.equal((await act("plmRelease", release)).revision, 6);
await act("plmRelease", { ...release, id: randomUUID() }, 409);
await act("caseWeight", { code: product, previousKg: 1, weight: 3, note }, 409);
await act("weight", { code: food, previousKg: 1, weight: 3, note }, 409);
const { wo } = await act("order", { product, line, qty: 10 });
const { batch } = await act("start", { wo });
const before = await impact(2);
assert.equal(before.running, 1);
await act("plmRetire", cmd(2, 6, { token: before.token }), 422);
const newer = {
  ...design,
  packaging: "B02",
  parts: [
    { material: other, replaces: food, rate: 1 },
    { material: bag2, replaces: bag, rate: 10 },
  ],
};
await act(
  "plmCreate",
  { ...newer, parts: [{ material: other, replaces: bag, rate: 1 }] },
  422,
);
async function reviewed(d, decision = "通过") {
  const { version } = await act("plmCreate", d);
  await act("plmTrial", trial(version));
  await act("plmSubmit", cmd(version, 2));
  await login("qc");
  await act("plmReview", cmd(version, 3, { decision }));
  await login("admin");
  return version;
}
const rejected = await reviewed(newer, "驳回");
await act("plmRelease", cmd(rejected, 4, { token: "invalid" }), 409);
const wrong = await reviewed({ ...newer, packaging: "A01" });
await act(
  "plmRelease",
  cmd(wrong, 4, { token: (await impact(wrong)).token }),
  422,
);
await act("plmWithdraw", cmd(wrong, 4));
const stale = await reviewed(design);
const next = await reviewed(newer);
const previous = await impact(next);
assert.equal(previous.changes.length, 4);
await act("qSpec", {
  stage: "FQC",
  item: product,
  version: 0,
  enabled: true,
  samples: 1,
  accept: 0,
  retention: 7,
  tests: [{ name: "净重", unit: "g", low: 98, high: 102 }],
  note,
});
await act("plmRelease", cmd(next, 4, { token: previous.token }), 409);
const go = cmd(next, 4, { token: (await impact(next)).token });
assert.deepEqual(
  (await Promise.all([1, 2].map(() => act("plmRelease", go, "race")))).sort(),
  [200, 409],
);
await act(
  "plmRelease",
  cmd(stale, 4, { token: (await impact(stale)).token }),
  409,
);
const current = (await view("current", product)).rows[0];
assert.deepEqual(current.bom, [other, bag2]);
assert.equal(current.estimate.totalCost, 13.2);
assert.deepEqual(current.estimate.allergens, []);
const plan = await api("planning?days=7");
assert.deepEqual(
  plan.needs.filter((t) => t.source === wo).map((t) => t.material),
  [food, bag],
);
const run = async (batch, code, packing, wrong) => {
  await inspect(batch, "清场");
  await act(
    "issue",
    { batch, lot: "L-" + wrong, qty: 1, target: "D01", overrideReason: note },
    422,
  );
  for (const item of [code, packing]) {
    const lot = "L-" + item;
    await act("issue", {
      batch,
      lot,
      qty: 1,
      target: "D01",
      overrideReason: note,
    });
    await act("feed", { batch, lot, qty: 1 });
  }
  const report = await act("report", { batch, qty: 1, scrap: 0, loose: 0 });
  if (!report.confirmed) await act("confirm", { batch, report: report.id });
};
await run(batch, food, bag, other);
const same = (await act("split", { batch, mode: "同版分批" })).batch;
assert.notEqual(same, batch);
await run(same, food, bag, bag2);
const changed = (await act("split", { batch: same, mode: "原单换版", product }))
  .batch;
assert.notEqual(changed, same);
await run(changed, other, bag2, food);
await act("close", { batch: changed });
assert.equal(
  (await api("qms?section=tasks&q=" + changed)).rows[0].stage,
  "FQC",
);
const lots = (await view("batches", wo)).rows;
assert.equal(lots.length, 3);
assert.equal(lots.find((l) => l.code === same).version, "2");
assert.equal(lots.find((l) => l.code === changed).version, String(next));
const trace = await api("trace/" + batch);
assert.equal(
  trace.batches.find((x) => x.code === batch).rules.packRevision,
  "A01",
);
assert.equal(
  (await view("versions", product)).rows.find((d) => d.version === 2).status,
  "已替换",
);
assert.ok(
  (await view("history", "", { product, version: next })).rows.some(
    (h) => h.trial,
  ),
);
await act("plmRetire", cmd(next, 5, { token: (await impact(next)).token }));
await act("order", { product, line, qty: 1 }, 422);
await act("planOrder", { product, line, day: made, qty: 1 }, 422);
await act("sale", { product, customer: "客户测试", qty: 3, due: made }, 422);
const watchFood = "CHK27";
const extra = await act("plmCreate", {
  ...design,
  product: watchFood,
  name: "过敏原复核",
});
const watchCmd = { product: watchFood, version: extra.version, note };
await act("plmTrial", { ...trial(extra.version), ...watchCmd });
await act("plmSubmit", { ...watchCmd, revision: 2 });
await login("qc");
await act("plmReview", { ...watchCmd, revision: 3, decision: "通过" });
await login("admin");
const signed = await view("impact", "", {
  product: watchFood,
  version: extra.version,
});
await act("plmRelease", { ...watchCmd, revision: 4, token: signed.token });
const pending = await act("order", { product: watchFood, line, qty: 1 });
await act("plmFacts", { ...facts, version: 1, allergens: ["小麦", "乳"] });
assert.deepEqual((await view("current", watchFood)).rows[0].changed, [food]);
await act("start", { wo: pending.wo }, 409);
assert.equal(
  (await api("state")).orders.find((o) => o.code === pending.wo).state,
  "待开工",
);
assert.deepEqual(
  (await api("trace/" + batch)).batches.find((x) => x.code === batch).rules
    .allergens,
  ["小麦"],
);
// A stale declaration on a split must roll back the closing step as well.
await act("plmFacts", { ...facts, version: 2 });
const extraJob = await act("order", { product: watchFood, line, qty: 2 });
const opened = await act("start", { wo: extraJob.wo });
await run(opened.batch, food, bag, other);
await act("plmFacts", { ...facts, version: 3, allergens: ["小麦", "乳"] });
await act("split", { batch: opened.batch, mode: "同版分批" }, 409);
const ongoing = (await view("batches", extraJob.wo)).rows;
assert.equal(ongoing.length, 1);
assert.equal(ongoing[0].state, "生产中");
assert.deepEqual(ongoing[0].allergens, ["小麦"]);
const changedFacts = await reviewed({
  ...newer,
  parts: newer.parts.map(({ material, rate }) => ({ material, rate })),
});
await act("plmFacts", {
  ...facts,
  material: other,
  version: 1,
  allergens: ["燕麦"],
});
await act(
  "plmRelease",
  cmd(changedFacts, 4, { token: (await impact(changedFacts)).token }),
  409,
);
await act("plmWithdraw", cmd(changedFacts, 4));
await login("viewer");
await act("plmCreate", design, 403);
await login("warehouse");
await api("plm?section=designs", undefined, 403);
console.log("PLM passed", checks, "HTTP checks plus concurrent release");
