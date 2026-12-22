import assert from "node:assert/strict";
import { randomUUID } from "node:crypto";
assert.equal(process.env.BASE, "http://127.0.0.1:5281");
async function client(login, port = 5281) {
  let cookie = "";
  const api = async (path, body, status = 200) => {
    const res = await fetch("http://127.0.0.1:" + port + "/api/v1/" + path, {
      method: body ? "POST" : "GET",
      headers: {
        Cookie: cookie,
        "Content-Type": "application/json",
        "X-Mes": "1",
      },
      body: JSON.stringify(body),
    });
    const text = await res.text();
    assert.equal(res.status, status, path + " " + text.slice(0, 200));
    if (res.headers.get("set-cookie"))
      cookie = res.headers.get("set-cookie").split(";")[0];
    return text ? JSON.parse(text) : {};
  };
  await api("login", { login });
  return api;
}
const admin = await client("admin"),
  user = await client("leader"),
  qc = await client("qc"),
  east = await client("admin", 5286);
const parent = "AREA48",
  code = "RECORD48",
  read = "extensions?code=" + code,
  note = "业务应用验收";
const edit = (code, op, revision, design, version = 0, status = 200) =>
  admin(
    "extensions/design",
    { op, code, revision, design, version, note },
    status,
  );
const publish = async (key, spec, revision = 0) => {
  await edit(key, "save", revision, spec);
  await edit(key, "publish", revision + 1);
};
const source = {
  title: "巡检区域",
  menu: "区域登记",
  section: "设备巡检",
  sort: 70,
  columns: 2,
  prefix: "QY",
  cycle: "连续",
  digits: 4,
  link: "无",
  roles: ["leader", "qc"],
  share: false,
  fields: [{ key: "area", label: "区域名称", kind: "文本", required: true }],
  rules: [],
};
const page = {
  style: "卡片",
  columns: ["site", "temp"],
  groups: [
    { name: "区域", keys: ["site"] },
    { name: "检查结果", keys: ["temp"] },
  ],
  writers: ["leader"],
  source: { code: parent, version: 1, copies: [{ from: "area", to: "site" }] },
};
const form = {
  ...source,
  menu: "温度记录",
  title: "区域温度检查",
  prefix: "WD",
  sort: 71,
  page,
  fields: [
    { key: "site", label: "巡检区域", kind: "文本", required: true },
    { key: "temp", label: "温度", kind: "数字", required: true },
  ],
};
const post = (
  client,
  code,
  values,
  reference = "",
  status = 200,
  id = randomUUID(),
  version = 1,
) =>
  client("extensions/submit", { code, values, reference, id, version }, status);
await edit(code, "save", 0, form, 0, 409);
await publish(parent, source);
await edit(
  code,
  "save",
  0,
  { ...form, page: { ...page, writers: ["viewer"] } },
  0,
  422,
);
await edit(
  code,
  "save",
  0,
  { ...form, page: { ...page, columns: ["ghost"] } },
  0,
  422,
);
await publish(code, form);
assert.equal((await east(read)).form, null);
assert(!(await east("extensions")).apps.some((x) => x.code === code));
assert(
  (await user("extensions")).apps.some(
    (x) => x.code === code && x.style === "卡片",
  ),
);
assert.equal((await qc(read)).writable, false);
assert.equal((await user(read)).writable, true);
assert.equal((await user(read)).menus.find((m) => m.code === code).app, "卡片");
const { number } = await post(user, parent, { area: "冷库一区" });
const other = await post(qc, parent, { area: "质检区" });
await post(qc, code, { temp: "20" }, other.number, 403);
await post(user, code, { temp: "20" }, other.number, 409);
await post(user, code, { temp: "20", site: "假记录" }, number, 409);
await post(user, code, { temp: "20" }, "", 409);
const leaf = (text) => ({ version: 0, steps: [{ kind: "通知", text }] });
const fork = (condition, yes, no) => ({
  version: 0,
  steps: [],
  fork: { condition, yes, no },
});
const eq = (value) => ({ field: "temp", op: "等于", value });
const plan = {
  name: "区域复核",
  trigger: "表单",
  hour: 0,
  form: code,
  formVersion: 1,
  condition: {
    field: "site",
    op: "等于",
    value: "冷库一区",
    join: "全部",
    extra: [{ ...eq("0"), op: "大于" }],
  },
  yes: fork(
    { ...eq("5"), join: "任一", extra: [eq("20")] },
    leaf("现场登记"),
    fork(eq("10"), leaf("复核十度"), leaf("其他情况")),
  ),
  no: leaf("常规区"),
};
const automate = (op, extra) =>
  admin("automation", {
    code: "BRANCH48",
    revision: 0,
    op,
    plan,
    note,
    ...extra,
  });
for (const [temp, route] of [
  ["5", "YY"],
  ["20", "YY"],
  ["10", "YNY"],
  ["12", "YNN"],
  ["-1", "N"],
]) {
  const r = await automate("test", { values: { temp, site: "冷库一区" } });
  assert.equal(r.route, route);
}
await automate("publish");
const id = randomUUID();
const submissions = await Promise.all(
  [0, 1].map(() => post(user, code, { temp: "10" }, number, 200, id)),
);
assert.equal(submissions[0].number, submissions[1].number);
assert.notEqual(submissions[0].replayed, submissions[1].replayed);
const ledger = (await user(read + "&q=" + encodeURIComponent("冷库一区")))
  .items;
assert.equal(ledger.length, 1);
assert.equal(ledger[0].payload.site, "冷库一区");
assert.equal(ledger[0].reference, number);
assert.equal(ledger[0].groups[1].name, "检查结果");
assert.equal((await qc(read)).items.length, 0);
for (let i = 0; i < 70; i++) {
  const run = (await admin("automation?flow=BRANCH48")).runs[0];
  assert.equal(run.route, "YNY");
  if (run.state === "已完成") break;
  assert(i < 69);
  await new Promise((r) => setTimeout(r, 250));
}
assert(
  JSON.stringify(await user("messages?category=automation")).includes(
    "复核十度",
  ),
);
await publish(
  code,
  { ...form, page: { ...page, style: "表格", writers: [] } },
  2,
);
await post(user, code, { temp: "10" }, number, 403, randomUUID(), 2);
await edit(code, "rollback", 4, null, 1);
const restored = await user(read);
assert.equal(restored.form.version, 3);
assert.equal(restored.form.definition.page.style, "卡片");
assert.equal(restored.items[0].version, 1);
await publish(parent, source, 2);
await post(user, code, { temp: "10" }, number, 409, randomUUID(), 3);
await edit(code, "rollback", 5, null, 1, 409);
console.log(
  "Application pages passed: mapping, tamper rejection, scope, role changes, concurrent submission, YNY worker, version recovery and stale links",
);
