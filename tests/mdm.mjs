import assert from "node:assert/strict";
import { randomUUID } from "node:crypto";
assert.equal(process.env.BASE, "http://127.0.0.1:5281");
let checks = 0;
async function client(port, login = "admin") {
  let cookie = "";
  const api = async (path, body, status = 200) => {
    const res = await fetch("http://127.0.0.1:" + port + "/api/v1/" + path, {
      method: body ? "POST" : "GET",
      headers: {
        "X-Mes": "1",
        "Content-Type": "application/json",
        Cookie: cookie,
      },
      body: JSON.stringify(body),
    });
    const text = await res.text();
    if (status === "race") return res.status;
    assert.equal(res.status, status, path + " " + text.slice(0, 230));
    if (res.headers.get("set-cookie"))
      cookie = res.headers.get("set-cookie").split(";")[0];
    checks++;
    return text ? JSON.parse(text) : {};
  };
  await api("login", { login });
  const act = (name, body, status) =>
    api(
      "actions/" + name,
      {
        id: randomUUID(),
        terminal: "test-a",
        device: "D01",
        note: "集团验收",
        ...body,
      },
      status,
    );
  return { api, act, cookie };
}
const { api: a, act } = await client(5281),
  { api: l } = await client(5281, "leader"),
  { api: e } = await client(5286);
const d = l;
const { api: w } = await client(5281, "worker"),
  { api: v } = await client(5281, "viewer");
const note = "集团主档试验",
  customer = "主数据客户49",
  supplier = "主数据供方49";
const contact = {
  contact: "测试员",
  phone: "000-12345678",
  enabled: true,
  revision: 0,
  note,
};
await act("customerSave", {
  ...contact,
  customer,
  address: "测试地址",
  credit: 50,
  days: 20,
});
await act("vendorSave", {
  ...contact,
  supplier,
  certificate: "CERT-MDM49",
  valid: new Date(Date.now() + 40 * 86400000).toISOString().slice(0, 10),
});
const post = (api, op, body = {}, status = 200) =>
  api("mdm", { op, id: randomUUID(), note, ...body }, status);
const detail = (api, kind, code) =>
  api("mdm?" + new URLSearchParams({ kind, code }));
const read = (api, filter) => api("mdm?filter=" + encodeURIComponent(filter));
const row = {
  kind: "物料",
  code: "raw49",
  name: "  实验　原料  ",
  category: "主料",
  local: "RM01",
};
const rows = [
  row,
  { ...row, code: "ANOTHER49", local: "", name: "实验原料" },
  {
    kind: "产品",
    code: "PRO49",
    name: "集团产品",
    category: "产品",
    local: "P001",
  },
  {
    kind: "客户",
    code: "C49",
    name: customer,
    category: "客户",
    local: customer,
  },
  {
    kind: "供应商",
    code: "V49",
    name: supplier,
    category: "供应商",
    local: supplier,
  },
];
await w("mdm", undefined, 403);
await post(v, "submit", { rows }, 403);
assert.equal((await v("mdm")).canReview, false);
const clean = await post(d, "preview", { rows });
assert.equal(clean.rows[0].name, "实验 原料");
assert.equal(clean.rows[0].code, "RAW49");
await post(a, "submit", { rows: [row, row] }, 422);
await post(
  d,
  "submit",
  { rows: [row, { ...row, code: "ERR", local: "unknown-key" }] },
  409,
);
const { id } = await post(a, "submit", { rows });
const inbox = async (api) => (await api("messages?category=mdm")).items;
assert((await inbox(l)).some((x) => x.code === id));
assert(!(await inbox(a)).some((x) => x.code === id));
assert.equal((await inbox(v)).length, 0);
await post(a, "approve", { id }, 403);
await post(v, "approve", { id }, 403);
assert.equal((await a("mdm?ticket=" + id)).entries.length, 5);
assert.equal((await a("mdm?q=RAW49")).matched, 0);
const race = await Promise.all([
  post(l, "approve", { id }, "race"),
  post(l, "approve", { id }, "race"),
]);
assert.deepEqual(race.sort(), [200, 409]);
assert(!(await inbox(l)).some((x) => x.code === id));
assert(
  (await inbox(a)).some((x) => x.code === id && x.title.includes("已批准")),
);
assert((await read(d, "重复")).duplicates >= 2);
assert.equal((await detail(a, "客户", "C49")).original, customer);
assert.equal((await detail(a, "供应商", "V49")).original, supplier);
assert.equal((await detail(a, "产品", "PRO49")).local, "P001");
const raw = await detail(a, "物料", "RAW49");
assert(raw.impact.some((x) => x.label === "产品配方"));
assert.equal(raw.targets[0].code, "ANOTHER49");
const submit = async (rows) => (await post(d, "submit", { rows })).id;
const alias = await submit([
  { ...clean.rows[1], redirect: "RAW49", targetVersion: 1, version: 1 },
]);
await post(a, "approve", { id: alias });
const resolved = await detail(a, "物料", "ANOTHER49");
assert.equal(resolved.redirect, "RAW49");
assert.equal(resolved.family.length, 2);
assert.equal(resolved.history.length, 2);
assert.deepEqual(resolved.impact, raw.impact);
const change = { ...row, version: 1, name: "实验原料新版" };
const stale = await submit([
  change,
  { ...row, code: "DO_NOT_CREATE", local: "" },
]);
const dispatch = {
  kind: "物料",
  code: "RAW49",
  destination: "EAST",
  version: 1,
};
await post(l, "send", dispatch, 403);
await post(a, "send", dispatch);
await post(a, "send", dispatch, 409);
const send1 = (await read(e, "分发")).deliveries[0];
await post(a, "accept", { id: send1.id }, 403);
await post(e, "accept", { id: send1.id, local: "RM01" });
assert.equal((await detail(e, "物料", "RAW49")).upstream, 1);
await post(e, "accept", { id: send1.id }, 409);
await post(a, "approve", { id: await submit([change]) });
await post(a, "approve", { id: stale }, 409);
assert.equal((await d("mdm?q=DO_NOT_CREATE")).matched, 0);
await post(a, "reject", { id: stale });
assert.equal((await a("mdm?ticket=" + stale)).approved, false);
await post(a, "send", { ...dispatch, version: 2 });
const send2 = (await read(e, "分发")).deliveries[0];
await post(e, "accept", { id: send2.id, version: 1, local: "RM01" });
assert.equal((await detail(e, "物料", "RAW49")).name, change.name);
assert.equal((await read(a, "分发")).deliveries[0].accepted, true);
assert.equal((await detail(a, "物料", "RAW49")).version, 2);
const retry={...dispatch,code:'C49',kind:'客户'}
await post(a,'send',retry)
const delivery=async()=> (await read(e,'分发')).deliveries.find(x=>x.code==='C49'&&x.accepted==null)
await post(e,'decline',{id:(await delivery()).id})
await post(a,'send',retry)
const obsolete=await delivery()
const revise=await submit([{...clean.rows[3],name:'客户修订版',version:1}])
await post(a,'approve',{id:revise})
await post(e,'accept',{id:obsolete.id},409)
await post(e,'decline',{id:obsolete.id})
await post(a,'send',{...retry,version:2})
await post(e,'accept',{id:(await delivery()).id})
assert.equal((await detail(e,'客户','C49')).upstream,2)
assert.equal((await detail(e,'客户','C49')).local,'')
const bulk = Array.from({ length: 500 }, (_, i) => ({
  ...row,
  local: "",
  code: "LOAD49-" + i,
  name: "批量清洗 " + i,
}));
const batch = await submit(bulk);
await post(a, "approve", { id: batch });
assert.equal((await d("mdm?q=LOAD49-")).matched, 500);
assert.equal((await d("mdm?q=LOAD49-&page=24")).items.length, 20);
console.log(
  "MDM passed: four sources, normalization, separation, race, lineage, alias, stale batch, 500 rows and two factory revisions",
  checks,
);
