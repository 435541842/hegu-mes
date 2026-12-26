import assert from "node:assert/strict";
import { randomUUID } from "node:crypto";

import { photo } from "./inspection-photo.mjs";
const base = process.env.BASE;
assert.equal(base, "http://127.0.0.1:5281");
let cookie = "",
  checks = 0;
async function api(path, body, expected = 200, token = "", since = "") {
  const res = await fetch(base + "/api/v1/" + path, {
    method: body ? "POST" : "GET",
    headers: {
      "Content-Type": "application/json",
      "X-Mes": "1",
      ...(since ? {"X-Mes-Since":since} : {}),
      ...(token ? { Authorization: "Bearer " + token } : { cookie }),
    },
    body: JSON.stringify(body),
  });
  const text = await res.text();
  checks++;
  if (expected === "race") return res.status;
  assert.equal(res.status, expected, path + " " + text.slice(0, 230));
  if (res.headers.has("set-cookie"))
    cookie = res.headers.get("set-cookie").split(";")[0];
  return text ? JSON.parse(text) : {};
}
const device = "D01",
  note = "工艺流转演练",
  login = (login) => api("login", { login });
const act = (name, p, status) =>
  api("actions/" + name, { id: randomUUID(), device, ...p }, status);
const factory = "MAIN",
  line = 12,
  product = "C80",
  terminal = "test-a";
const route = (action, revision, extra = {}, status) =>
  api(
    "process/routes",
    {
      id: randomUUID(),
      factory,
      line,
      product,
      action,
      revision,
      note,
      ...extra,
    },
    status,
  );
const limit = { name: "温度", unit: "℃", min: "10", target: "15", max: "20" };
const first = {
  name: "混合",
  device,
  mode: "投料与报工",
  minimumSeconds: 0,
  limits: [limit],
};
const industry = "cosmetics",
  material = "M80";
const design = {
  name: "乳液试点",
  steps: ["配制", "乳化", "均质", "静置", "灌装"].map((name, i) => ({
    ...first,
    name,
    mode: i === 0 ? "投料" : i === 4 ? "报工" : "加工",
  })),
};
const activate = (action, revision, extra = {}, status) =>
  api(
    "process/industry",
    {
      id: randomUUID(),
      factory,
      line,
      product,
      note,
      action,
      revision,
      ...extra,
    },
    status,
  );
const spec = {
  category: "感官",
  name: "演练外观",
  method: "核对报告",
  low: "",
  high: "",
  unit: "",
  expected: "符合",
  blocking: true,
  day: 0,
};
async function publish(stage, n = 0, industry = "cosmetics") {
  const key = { factory, item: product, industry, stage, note };
  await login("admin");
  await api("lab/standards", {
    ...key,
    id: randomUUID(),
    revision: n,
    action: "提交",
    keepDays: 7,
    basis: "内部演练",
    points: [spec, { ...spec, category: "稳定性", blocking: false }],
  });
  await login("qc");
  await api("lab/standards", {
    ...key,
    id: randomUUID(),
    revision: n + 1,
    action: "发布",
  });
  await login("admin");
}
await login("admin");
await act("material", {
  code: material,
  name: "演练原料",
  kind: "主料",
  days: 90,
  kg: 0.5,
  unit: "份",
});
const packaged = process.env.BULK_STOCK_TEST==="1";
if(packaged) await act("material", {code:"PK81",name:"灌装瓶",kind:"包材",unit:"个",days:90});
await act("product", {
  code: product,
  name: "行业演练",
  mode: "手动",
  bom: packaged?"M80,PK81":material,
  rates: packaged?"2,1":"2",
});
await activate("提交", 0, { industry }, 409);
await route("提交", 0, design);
await login("qc");
await route("发布", 1);
await publish("半成品");
await publish("成品");
await activate("提交", 0, { industry, factory: "EAST" }, 403);
await activate("提交", 0, { industry });
await activate("发布", 1, {}, 403);
await login("qc");
assert.equal((await api("process")).activations[0].product, product);
await activate("发布", 1);
await login("admin");
const { wo } = await act("order", { product, line, qty: 4 });
const { batch } = await act("start", { wo });
const read = async (id = batch) =>
  (await api("process?batch=" + encodeURIComponent(id))).current;
const info = (await read()).industry;
assert.equal(info.bulk, "LT-" + batch);
assert.equal(info.industry, industry);
await publish("成品", 2);
const run = (path, action, revision, extra = {}, status) =>
  api(
    "process/" + path,
    {
      id: randomUUID(),
      factory,
      batch,
      revision,
      action,
      terminal,
      device,
      note,
      ...extra,
    },
    status,
  );
const step = (...args) => run("steps", ...args);
await step("开始", 0, {}, 409);
await act("inspect", { batch, kind: "清场", passed: true, photo }, 409);
const start = { photo, units: 4, vessel: "V80", id: randomUUID() };
await run("clearance", "清场", 0, { ...start, photo: "AAAA" }, 422);
await run("clearance", "清场", 0, start);
await run("clearance", "清场", 0, start);
assert.equal((await read("V80")).industry.targets.kg, 4);
// Bind a different industry to the same product on a different line.
const other = { line: 11, product, factory, note };
await route("提交", 0, {
  line: 11,
  name: "日化试点",
  steps: [
    { ...first, name: "调配", mode: "投料" },
    { ...first, name: "灌装", mode: "报工" },
  ],
});
await login("qc");
await route("发布", 1, { line: 11 });
await publish("半成品", 0, "household");
await publish("成品", 0, "household");
await activate("提交", 0, { ...other, industry: "household" });
await login("qc");
await activate("发布", 1, other);
await login("admin");
const householdOrder = await act("order", { line: 11, product, qty: 4 });
const household = await act("start", { wo: householdOrder.wo });
assert.equal((await read(household.batch)).industry.industry, "household");
await run(
  "clearance",
  "清场",
  0,
  { ...start, batch: household.batch, id: randomUUID() },
  409,
);
await run("clearance", "清场", 0, {
  ...start,
  batch: household.batch,
  id: randomUUID(),
  vessel: "V81",
});
assert.equal((await read(info.bulk)).batch, batch);
const { lot } = await act("receive", {
  material,
  made: (await api("state")).today,
  qty: 10,
  supplier: "演练",
});
await act("issue", { batch, lot, target: device, qty: 8 });
const feed = { batch, lot, terminal, qty: 1 };
for (let i = 0; i < 12; i += 3) {
  await step("开始", i);
  await step("记录", i + 1, { values: ["15"] });
  if (!i) {
    for (let n = 0; n < 4; n++) await act("feed", feed);
    await step("完成", 2, {}, 409);
    for (let n = 0; n < 4; n++) await act("feed", feed);
  }
  await step("完成", i + 2);
}
await act("remainder", { batch, lot, target: device, qty: 1, note }, 409);
await step("开始", 12, {}, 409);
const sample = (code, action, revision, extra = {}, status) =>
  api(
    "lab/samples",
    { code, id: randomUUID(), action, revision, factory, note, ...extra },
    status,
  );
async function inspect(stage, code) {
  const ready = (await api("lab/samples")).ready.find((x) => x.batch === batch);
  assert.equal(ready.stage, stage);
  assert.equal(ready.version, 1);
  const entry = {
    batch,
    publication: ready.publication,
    line,
    lot: ready.lot,
    location: "架 1",
    quantity: "2",
    unit: "份",
  };
  await sample(code, "登记", 0, { ...entry, lot: "wrong" }, 409);
  await sample(code, "登记", 0, entry);
  await sample(code + "-duplicate", "登记", 0, entry, 409);
  await login("qc");
  await sample(code, "检验", 1, { point: 1, value: "符合", evidence: "R-80" });
  await sample(code, "复核", 2, {}, 403);
  await login("leader");
  await sample(code, "复核", 2);
  await login("admin");
  await sample(code, "模拟放行", 3, {}, 409);
  if (stage === "半成品") await step("开始", 12, {}, 409);
  else await act("release", { batch, qty: 2 }, 409);
  await sample(code, "终审通过", 3);
}
await inspect("半成品", "BULK80");
if (process.env.BULK_STOCK_TEST==="1") {
  const {bulkScenario}=await import("./bulkStock.mjs");
  await bulkScenario({api,act,batch,info,note,product,design,route,activate,login,read,run,step,sample,lot,photo,household});
  console.log("料体库存与跨线灌装通过",checks,"次请求");
} else {
await step("开始", 12);
await step("记录", 13, { values: ["15"] });
await act("report", { batch, qty: 4 }, 409);
await step("完成", 14, {}, 409);
await run("clearance", "首件", 14, { photo });
const reported = await act("report", { batch, qty: 4 });
if (!reported.confirmed) await act("confirm", { batch, report: reported.id });
await step("完成", 14);
await act("close", { batch });
await act("stock", { batch });
const job = await act("print", { batch, qty: 4 });
await act("printed", { batch, job: job.id, qty: 4 });
await act("label", { batch, qty: 4 });
await inspect("成品", "FIN80");
await act("release", { batch, qty: 2 });
const ship = { batch, customer: "试点客户", qty: 1 };
const gaps = (await api("ebr?batch=" + batch)).live.gaps;
assert.ok(!gaps.includes("缺少检验记录或照片凭据不完整"));
await act("ship", ship);
await login("qc");
await sample("FIN80", "检验", 4, { point: 2, value: "异常", evidence: "R-81" });
await login("admin");
await act("ship", ship, 409);
const after = (await api("state")).batches.find((x) => x.code === batch);
assert.equal(after.shipped, 1);
assert.ok((await api("ebr?batch=" + batch)).live.gaps.includes("料体或成品检验未通过"));
assert.equal(after.industry.finalPhase, "隔离");
assert.equal((await read("FIN80")).industry.final_phase, "隔离");
assert.ok(
  (await api("ebr?batch=" + batch + "&section=行业生产")).rows.length >= 10,
);
const second = await act("order", { line, product, qty: 4 });
await act("start", { wo: second.wo }, 409);
await activate("提交", 2, { industry: "food" });
await login("qc");
await activate("发布", 3);
await login("admin");
const food = await act("start", { wo: second.wo });
assert.equal((await read(food.batch)).industry, null);
await act("ship", ship, 409);
console.log("v8.0 行业生产与出货门禁通过", checks, "项请求");
}
