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
const { api: a } = await client(5281),
  { api: b } = await client(5286);
const { api: l } = await client(5281, "leader"),
  { api: v } = await client(5281, "viewer");
const code = "CHECK46",
  read = "extensions?code=" + code;
const spec = {
  title: "巡检记录",
  menu: "产线巡检",
  section: "现场",
  sort: 5,
  columns: 2,
  prefix: "XC",
  digits: 4,
  cycle: "每日",
  link: "工单",
  roles: ["leader"],
  share: true,
  fields: [
    {
      key: "temperature",
      label: "温度",
      kind: "数字",
      min: 0,
      max: 100,
      required: true,
    },
    { key: "memo", label: "记录", kind: "多行", wide: true },
  ],
  rules: [
    {
      field: "temperature",
      op: "大于",
      value: "65",
      effect: "必填",
      target: "memo",
      message: "请解释原因",
    },
  ],
};
const change = (api, op, revision, design = null, version = 0, status = 200) =>
  api(
    "extensions/design",
    { op, revision, code, design, version, note: "扩展表单验收" },
    status,
  );
await l(
  "extensions/trial",
  { design: spec, values: { temperature: "1" } },
  403,
);
await a(
  "extensions/trial",
  { design: spec, values: { temperature: "80" } },
  422,
);
assert.equal(
  (await a("extensions/trial", { design: spec, values: { temperature: "1" } }))
    .fields,
  1,
);
await change(l, "save", 0, spec, 0, 403);
await change(
  a,
  "save",
  0,
  { ...spec, fields: [...spec.fields, ...spec.fields] },
  0,
  422,
);
await change(a, "save", 0, spec);
await change(a, "save", 0, spec, 0, 409);
assert.equal((await l("extensions")).menus.length, 0);
assert.equal((await b("extensions")).templates.length, 0);
await change(a, "publish", 1);
await v(read, undefined, 403);
const menu = await l(read);
assert(menu.writable && !menu.form.draft && !menu.history);
const reference = (await a("state")).orders[0].code;
assert(reference);
const submit = (
  values,
  status = 200,
  id = randomUUID(),
  version = 1,
  ref = reference,
  api = l,
) =>
  api(
    "extensions/submit",
    { values, code, id, reference: ref, version },
    status,
  );
await submit({ temperature: "-1" }, 422);
await submit({ temperature: "70" }, 422);
await submit({ temperature: "50", other: "x" }, 422);
await submit({ temperature: "50" }, 422, randomUUID(), 1, "ABSENT");
await submit({ temperature: "50" }, 403, randomUUID(), 1, reference, v);
const id = randomUUID(),
  values = { temperature: "70", memo: "已复查" };
const first = await Promise.all([
  submit(values, 200, id),
  submit(values, 200, id),
]);
assert.equal(first[0].number, first[1].number);
assert.notEqual(first[0].replayed, first[1].replayed);
await submit({ ...values, memo: "变化" }, 409, id);
const batch = await Promise.all(
  Array.from({ length: 21 }, () => submit(values)),
);
assert.equal(new Set(batch.map((r) => r.number)).size, 21);
assert.match(first[0].number, /^XC-\d{8}-0001$/);
const page = await a(read);
assert.equal(page.items.length, 21);
assert.equal((await a(read + "&before=" + page.items[19].id)).items.length, 2);
assert.equal((await a(read + "&q=" + first[0].number)).items.length, 1);
assert.equal((await b(read)).standard.menu, spec.menu);
await change(b, "inherit", 0, null, 1);
const child = (await b(read)).form;
assert(!child.draft.share && child.inherited === 1);
await change(b, "save", 1, { ...child.draft, title: "分厂巡检" });
await change(b, "publish", 2);
assert.equal((await b(read)).items.length, 0);
await change(a, "save", 2, {
  ...spec,
  title: "复核表",
  link: "无",
  fields: [{ ...spec.fields[0], label: "记录温度" }, spec.fields[1]],
});
assert.equal((await l(read)).form.definition.title, spec.title);
await change(a, "publish", 3);
await submit(values, 409);
assert.equal((await l(read)).items[0].labels.temperature, "温度");
assert.equal((await b(read)).standard.title, "复核表");
assert.equal((await b(read)).form.definition.title, "分厂巡检");
await change(b, "inherit", 3, null, 1, 409);
await change(a, "rollback", 4, null, 1);
assert.equal((await a(read + "&version=2")).snapshot.title, "复核表");
assert.equal((await a(read)).form.version, 3);
await submit(values, 200, randomUUID(), 3);
await change(a, "pause", 5);
await submit(values, 409, randomUUID(), 3);
assert.equal((await b("extensions")).templates.length, 0);
await change(a, "rollback", 6, null, 3);
await change(a, "save", 7, spec);
await change(a, "discard", 8);
assert.equal((await a(read)).form.draft, null);
assert.equal((await a("governance?kind=变更&q=CHECK46")).items.length, 9);
console.log(
  "Extensions: role, conditions, concurrent serials, retries, history, rollback, isolation, inheritance passed",
  checks,
);
