import assert from "node:assert/strict";
import { randomUUID } from "node:crypto";
import { writeFileSync } from "node:fs";
import { photo } from "./inspection-photo.mjs";
const base = process.env.BASE;
assert.equal(base, "http://127.0.0.1:5281");
let cookie = "",
  checks = 0;
async function api(path, body, expected = 200, token = "") {
  const res = await fetch(base + "/api/v1/" + path, {
    method: body ? "POST" : "GET",
    headers: {
      "Content-Type": "application/json",
      "X-Mes": "1",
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
  product = "R78",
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
const design = {
  name: "试点路线",
  steps: [first, { ...first, name: "静置", mode: "加工", device: "" }],
};
await login("admin");
await act("product", {
  code: product,
  name: "工艺试点",
  mode: "手动",
  bom: "RM01",
  rates: "1",
});
await route("提交", 0, { ...design, factory: "EAST" }, 403);
await route("提交", 0, { ...design, steps: [first, first] }, 422);
const proposal = { ...design, id: randomUUID() };
await route("提交", 0, proposal);
await route("提交", 0, proposal);
await route("提交", 0, design, 409);
await route("发布", 1, {}, 403);
await login("worker");
await route("发布", 1, {}, 403);
assert.equal((await api("process?line=12&product=R78")).design, undefined);
await login("qc");
assert.equal((await api("process")).pending[0].product, product);
await route("发布", 1);
await login("admin");
const { wo } = await act("order", { line, product, qty: 10 });
const { batch } = await act("start", { wo });
const read = async () => (await api("process?batch=" + batch)).current;
assert.equal((await read()).state, "待开始");
const step = (action, revision, extra = {}, status) =>
  api(
    "process/steps",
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
await step("开始", 0, {}, 422);
await act("inspect", { batch, kind: "清场", passed: true, photo });
await step("开始", 0, { device: "D02" }, 403);
assert.deepEqual(
  (await Promise.all([1, 2].map(() => step("开始", 0, {}, "race")))).sort(),
  [200, 409],
);
await step("记录", 1, { values: [] }, 422);
await step("记录", 1, { values: ["10"] });
const { lot } = await act("receive", {
  material: "RM01",
  made: (await api("state")).today,
  qty: 10,
  supplier: "参数验证",
});
await act("issue", { batch, lot, target: device, qty: 2 });
const ref = { batch, lot, terminal, qty: 1 };
const grant = (await act("reserve", ref)).id;
const invalid = { values: ["20.000001"], id: randomUUID() };
assert.equal((await step("记录", 2, invalid)).state, "超限");
assert.equal((await step("记录", 2, invalid)).revision, 3);
await step("记录", 2, { ...invalid, values: ["15"] }, 409);
await step("完成", 3, {}, 409);
await step("复核", 3, {}, 409);
await act("feed", ref, 409);
await act("reserve", ref, 409);
await act("report", { batch, qty: 1 }, 409);
await act("split", { batch, mode: "同版分批" }, 409);
await act("sync", {
  batch,
  terminal,
  grant,
  qty: 1,
  occurred: new Date().toISOString(),
});
await act("report", {
  batch,
  terminal,
  grant,
  qty: 1,
  occurred: new Date().toISOString(),
});
await step("记录", 3, { values: ["20"] });
await step("完成", 4, {}, 409);
await step("复核", 4, {}, 403);
await login("leader");
await step("复核", 4, {}, 403);
await login("admin");
await act("supervisor", { value: true, note });
await login("leader");
await step("退回", 4);
await login("admin");
await step("记录", 5, { values: ["15"] });
await login("leader");
await step("复核", 6);
await login("admin");
assert.equal((await read()).outstanding, true);
await step("完成", 7, {}, 409);
await act("settle", { batch, terminal, grant });
await act("feed", ref);
await step("完成", 7);
await act("feed", ref, 409);
await step("开始", 8);
await step("记录", 9, { values: ["16"] });
await step("完成", 10);
assert.equal((await read()).state, "已完成");
const ebr = (await api("ebr?batch=" + batch + "&section=工艺参数")).rows;
assert.equal(ebr.length, 12);
assert.equal(ebr.find((x) => x.结果 === "超限").参数[0].passed, false);
assert.equal(ebr.find((x) => x.动作 === "复核").人员, "leader");
await route("提交", 2, { ...design, name: "二期路线" });
await login("qc");
await route("发布", 3);
await login("admin");
const next = (await act("split", { batch, mode: "同版分批" })).batch;
assert.equal((await read()).version, 1);
await route("提交", 4, { retire: true });
await login("qc");
await route("发布", 5);
await login("admin");
assert.equal((await api("process?batch=" + next)).current.version, 2);
await act("inspect", { batch: next, kind: "清场", passed: true, photo });
writeFileSync(".local/process-fixture.json", JSON.stringify({ batch, next }));
console.log(
  checks +
    " 次工艺请求通过，覆盖并发流转、超限复测、独立复核、离线核账、批次版本与 EBR",
);
