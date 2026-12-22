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
import { execFileSync } from "node:child_process";
import { readFileSync } from "node:fs";
import { setTimeout as delay } from "node:timers/promises";
const schema = readFileSync(".local/test-server.log", "utf8").match(
  /^MES_TEST_SCHEMA=(test_[0-9a-f]{32})$/m,
)?.[1];
assert(schema);
const sql = (s) =>
  execFileSync(
    "psql",
    [
      "-XAtqw",
      "-h",
      "127.0.0.1",
      "-p",
      process.env.HEGU_TEST_PORT || '55437',
      "-U",
      "hegu",
      "-d",
      "postgres",
      "-v",
      "ON_ERROR_STOP=1",
      "-c",
      "set search_path=" + schema + ";" + s,
    ],
    { encoding: "utf8", stdio: ["ignore", "pipe", "pipe"] },
  ).trim();
const { api: a } = await client(5281),
  { api: l } = await client(5281, "leader"),
  { api: e } = await client(5286);
const note = "自动编排验证",
  code = "FLOW47",
  form = "SAMPLE47";
const design = {
  title: "设备巡检",
  menu: "设备巡检",
  section: "生产",
  sort: 1,
  columns: 2,
  prefix: "AT",
  cycle: "连续",
  digits: 4,
  roles: ["leader"],
  link: "无",
  share: false,
  fields: [
    { key: "temp", label: "温度", kind: "数字", required: true },
    { key: "memo", label: "备注", kind: "文本" },
  ],
  rules: [],
};
const editForm = async (rev) => {
  await a("extensions/design", {
    op: "save",
    code: form,
    revision: rev,
    note,
    design,
  });
  await a("extensions/design", {
    op: "publish",
    code: form,
    revision: rev + 1,
    note,
  });
};
await editForm(0);
const approval = "维修申请";
const publishTemplate = (revision) =>
  a("workflow", {
    id: randomUUID(),
    action: "publish",
    kind: approval,
    note,
    enabled: true,
    revision,
    branches: [
      {
        minimum: 0,
        steps: [
          { name: "主管复核", mode: "会签", minutes: 1, people: ["admin"] },
        ],
      },
    ],
  });
await publishTemplate(0);
const report = await a("analytics", {
  revision: 0,
  design: {
    name: "巡检工单概览",
    query: { kind: "orders", q: "", zone: "", status: "", sort: "day" },
    rows: "place",
    columns: "",
    metric: "sum",
    chart: "line",
    frequency: "",
    hour: 0,
  },
});
const snapshot = { kind: "报表", report: report.id, revision: 1 };
const notify = { kind: "通知", text: "现场巡检已复核" };
const yes = { approval, version: 1, show: ["temp"], steps: [notify, snapshot] };
const no = { steps: [{ kind: "通知", text: "正常登记" }] };
const plan = {
  name: "巡检分流",
  trigger: "表单",
  form,
  formVersion: 1,
  hour: 0,
  condition: { field: "temp", op: "大于", value: "50" },
  yes,
  no,
};
const act = (op, revision, p = {}, status = 200) =>
  a("automation", { code, op, revision, note, ...p }, status);
const runs = async (filter) => (await a("automation?" + filter)).runs;
async function wait(filter, state) {
  let list;
  for (let n = 0; n < 50; n++) {
    list = await runs(filter);
    if (list[0]?.state === state) return list[0];
    await delay(300);
  }
  assert.fail(JSON.stringify(list?.[0]));
}
await l("automation", undefined, 403);
await l("automation", { op: "publish", code, revision: 0, plan, note }, 403);
assert.equal(
  (await act("test", 0, { plan, values: { temp: "50" } })).match,
  false,
);
assert((await act("test", 0, { plan, values: { temp: "50.1" } })).match);
assert.equal((await runs("")).length, 0);
await act(
  "publish",
  0,
  { plan: { ...plan, yes: { ...yes, approval: "付款" } } },
  422,
);
await act(
  "publish",
  0,
  { plan: { ...plan, yes: { steps: [{ kind: "脚本" }] } } },
  422,
);
await act("publish", 0, { plan });
await act("publish", 0, { plan }, 409);
await act("publish", 0, { plan, code: "DOUBLE" }, 409);
assert.deepEqual((await e("automation")).flows, []);
const submit = (temp, status = 200, id = randomUUID(), api = l, version = 1) =>
  api(
    "extensions/submit",
    { code: form, version, id, values: { temp, memo: "仅录入可见" } },
    status,
  );
await submit("60", 403, randomUUID(), a);
const id = randomUUID();
const pair = await Promise.all([submit("61", 200, id), submit("61", 200, id)]);
assert.equal(pair[0].number, "AT-0001");
assert.equal(pair[0].number, pair[1].number);
const initial = await runs("");
assert.equal(initial.length, 1);
const ticket = initial[0].ticket;
assert(ticket && initial[0].state === "待审批");
const wf = async () => (await a("workflow?q=" + ticket)).board.items[0];
assert.deepEqual((await wf()).payload.fields, [{ label: "温度", value: "61" }]);
sql("update wf_cases set due=now()-interval '1 minute' where kind='维修申请'");
const vote = (action, ticket, revision = 1, user = a, status = 200) =>
  user(
    "workflow",
    { id: randomUUID(), action, ticket, revision, note },
    status,
  );
await vote("approve", ticket, 1, l, 403);
const normal = await submit("50");
const result = await wait("q=" + normal.number, "已完成");
assert(!result.ticket && !result.matched);
const rejected = await submit("51");
await vote("reject", rejected.ticket);
await wait("q=" + rejected.number, "已驳回");
const withdrawn = await submit("52");
await vote("withdraw", withdrawn.ticket, 1, l);
await wait("q=" + withdrawn.number, "已撤销");
await act("pause", 1);
for (let i = 0; i < 65 && !(await wf()).reminded; i++) await delay(300);
assert((await wf()).history.some((h) => h.decision === "超时催办"));
await vote("approve", ticket);
await vote("approve", ticket, 1, a, 409);
const done = await wait("q=AT-0001", "已完成");
assert.equal(done.step, 2);
const notices = (await l("messages?category=automation")).items;
assert.equal(notices.length, 2);
assert.equal((await a("messages?category=automation")).items.length, 0);
await l("messages/read", { tokens: [notices[0].token], seen: true });
assert((await l("messages?category=automation")).items.some((x) => x.seen));
assert(
  (await a("messages?category=analytics")).items.some((x) =>
    x.title.includes("巡检工单概览"),
  ),
);
assert.equal(
  (await l("extensions?code=" + form)).items.find((x) => x.number === "AT-0001")
    .automation.state,
  "已完成",
);
await act("publish", 2, { plan });
await publishTemplate(1);
await submit("75", 409);
await editForm(2);
await submit("20", 409, randomUUID(), l, 2);
await act("pause", 3);
// A transaction failure must roll back only the current action. Force one
// report write failure in the isolated schema, then allow the retry to commit.
const probe = {code:"PROBE47"};
await act("publish",0,{...probe,plan:{name:"重试验证",trigger:"每日",hour:23,yes:{steps:[notify,snapshot]}}});
sql("alter table report_deliveries add constraint auto_probe check(false) not valid");
try {
  await act("today",1,probe);
  const failedStep=await wait("flow=PROBE47","重试中");
  assert.equal(failedStep.step,1);
} finally {
  sql("alter table report_deliveries drop constraint auto_probe");
}
const recovered=await wait("flow=PROBE47","已完成");
assert.equal(recovered.step,2);
assert.equal(sql("select count(*) from auto_notices where run="+recovered.id),"1");
assert.equal(sql("select count(*) from report_deliveries where report='"+report.id+"'"),"2");
await act("pause",1,probe);
const clock = {
  name: "每日任务",
  trigger: "每日",
  hour: 9,
  yes: { steps: [{ kind: "等待", minutes: 1 }, notify, snapshot] },
};
const daily = { code: "CLOCK47" };
await act("publish", 0, { ...daily, plan: clock });
sql("update auto_flows set due=now()-interval '1 second' where code='CLOCK47'");
await wait("flow=CLOCK47", "等待中");
await act("today", 1, daily, 409);
await a("analytics", { id: report.id, revision: 1, delete: true });
for (const state of ["重试中", "重试中", "失败"]) {
  const count = Number(
    sql("select failures from auto_runs where code='CLOCK47'"),
  );
  sql("update auto_runs set due=now() where code='CLOCK47'");
  for (
    let i = 0;
    i < 45 &&
    Number(sql("select failures from auto_runs where code='CLOCK47'")) ===
      count;
    i++
  )
    await delay(200);
  await wait("flow=CLOCK47", state);
}
const bad = (await runs("flow=CLOCK47"))[0];
assert.equal(bad.failures, 3);
assert.equal(bad.step, 2);
assert((await a("messages?category=automation")).items.some((x) => x.urgent));
await act("retry", bad.revision, { ...daily, run: bad.id });
await act("retry", bad.revision, { ...daily, run: bad.id }, 409);
await wait("flow=CLOCK47", "重试中");
assert.equal(
  sql("select count(*) from auto_notices where run=" + bad.id + " and step>=0"),
  "1",
);
assert.throws(() => sql("delete from auto_logs"));
console.log(
  "Automation passed: branches, concurrent replay, vote outcomes, overdue, reports, timers, retry, isolation",
  checks,
);
