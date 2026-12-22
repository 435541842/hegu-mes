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

const note = "隔离班组验收";
const unit = (
  await api("security", {
    kind: "unit",
    name: "烘焙一部",
    lines: [1, 11, 12],
    zones: ["原料库"],
    note,
  })
).id;
const { today } = await api("hr?section=people");
const day = (n) =>
  new Date(Date.parse(today) + 86400000 * n).toISOString().slice(0, 10);
const past = day(-3),
  shift = "白班";
const period = "&from=" + past + "&to=" + past;
const preview = () => api("payroll?section=preview" + period);
const employee = {
  employee: "E29",
  name: "何小禾",
  unit,
  joined: day(-20),
  enabled: true,
  post: "操作员",
  revision: 0,
  note,
};
const skill = {
  employee: "E29",
  line: 1,
  station: "投料岗",
  grade: "独立",
  validFrom: day(-10),
  validTo: day(30),
  evidence: "培训 2901",
  enabled: true,
  revision: 0,
  note,
};
const roster = {
  employee: "E29",
  line: 1,
  station: "投料岗",
  team: "烘焙一组",
  day: past,
  shift,
  revision: 0,
  note,
};
const clock = {
  employee: "E29",
  day: past,
  shift,
  revision: 1,
  status: "出勤",
  arrival: past + "T08:00",
  departure: past + "T17:00",
  breakMinutes: 60,
  note,
};
const rate = {
  employee: "E29",
  hourly: 20,
  piece: 1.5,
  mode: "计时加计件",
  effective: day(-10),
  revision: 0,
  note,
};
await act("hrEmployee", employee);
await act("hrEmployee", employee, 409);
await act("hrEmployee", { ...employee, employee: "E30", name: "林小谷" });
await act("hrRoster", roster, 422);
await act("hrSkill", { ...skill, station: "不存在" }, 422);
await act("hrSkill", { ...skill, line: 10 }, 422);
await act("hrSkill", { ...skill, grade: "学习" });
await act("hrRoster", roster, 422);
await act("hrSkill", { ...skill, revision: 1 });
await act("hrSkill", { ...skill, employee: "E30", station: "包装岗" });
assert.equal((await preview()).unmatched.length, 1);
await act("hrRoster", roster);
await act("hrRoster", { ...roster, line: 11 }, 409);
await act(
  "hrRoster",
  { ...roster, employee: "E30", station: "包装岗", team: "另一组" },
  422,
);
await act("hrRoster", { ...roster, employee: "E30", station: "包装岗" });
assert.equal((await preview()).rows[0].issue, "待补考勤");
await act("hrTime", { ...clock, arrival: past + "T07:59" }, 422);
await act("hrTime", { ...clock, breakMinutes: 540 }, 422);
await act("hrTime", clock);
await act("hrTime", clock, 409);
await act("hrTime", {
  ...clock,
  employee: "E30",
  departure: past + "T12:00",
  breakMinutes: 0,
});
const stats = (await api("performance?section=teams" + period)).rows[0];
assert.deepEqual(
  [
    stats.people,
    stats.minutes,
    stats.boxes,
    stats.scrap,
    stats.pass,
    stats.loss,
  ],
  [2, 720, 100, 2, 90, 20],
);
assert.equal((await preview()).rows[0].issue, "缺少有效单价");
await act("hrRate", { ...rate, mode: "计件" }, 422);
await act("hrRate", rate);
await act("hrRate", { ...rate, employee: "E30", mode: "计件", hourly: 0 });
const calc = await preview();
assert.equal(calc.total, 310);
assert.deepEqual(
  calc.rows.map((r) => r.total),
  [260, 50],
);
const close = { from: past, to: past, token: calc.token, revision: 0, note };
await act("hrRate", { ...rate, hourly: 25, revision: 1 });
await act("hrClose", close, 409);
const final = await preview();
assert.equal(final.total, 350);
const receipt = { ...close, token: final.token, id: randomUUID() };
await act("hrClose", receipt);
assert.equal((await act("hrClose", receipt)).revision, 1);
await act("hrClose", { ...receipt, id: randomUUID() }, 409);
await act("hrTime", { ...clock, revision: 2 }, 409);
await act("hrRoster", { ...roster, revision: 2, cancel: true }, 409);
const key = receipt.id;
const detail = await api("payroll?section=detail&key=" + key);
assert.equal(detail.changed, false);
assert.equal(detail.details[0].total, 300);
await api("payroll?section=export&key=" + key, undefined, 409);
const ex = await act("hrExport", { statement: key, note });
assert.equal(
  (await api("payroll?section=export&key=" + ex.id)).details.length,
  2,
);
const night = { ...roster, day: day(-2), shift: "夜班" };
await act("hrRoster", night);
await act("hrTime", {
  ...clock,
  day: night.day,
  shift: night.shift,
  arrival: night.day + "T20:00",
  departure: day(-1) + "T05:00",
});
assert.equal(
  (await api("hr?section=roster&from=" + night.day)).rows[0].minutes,
  480,
);
await act("hrSkill", { ...skill, line: 11 });
const aps = await api("aps");
const target = new Date(Date.parse(aps.today) + 86400000)
  .toISOString()
  .slice(0, 10);
const future = { ...roster, day: target, line: 11 };
await act("hrRoster", future);
const cfg = {
  line: 11,
  revision: 0,
  enabled: true,
  products: ["P001"],
  machine: "",
  start: 480,
  end: 1020,
  speed: 60,
  people: 5,
  required: 1,
  setup: 10,
  clean: 15,
  calendar: [],
  useRoster: true,
  requiredStations: ["投料岗"],
  note,
};
await act("apsLine", cfg);
const count = async () =>
  (await api("aps")).profiles[0].staffing.find((c) => c.day === target).people;
assert.equal(await count(), 1);
await act("apsLine", { ...cfg, revision: 1, requiredStations: ["包装岗"] });
assert.equal(await count(), 0);
await act("apsLine", { ...cfg, revision: 2 });
await act("hrSkill", { ...skill, line: 11, revision: 1, enabled: false });
assert.equal(await count(), 0);
await act("hrSkill", { ...skill, line: 11, revision: 2 });
await act("hrTime", {
  employee: "E29",
  day: target,
  shift,
  status: "请假",
  breakMinutes: 0,
  revision: 1,
  note,
});
assert.equal(await count(), 0);
const race = { ...roster, day: day(6) };
assert.deepEqual(
  (await Promise.all([1, 2].map(() => act("hrRoster", race, "race")))).sort(),
  [200, 409],
);
await act("hrRoster", { ...race, cancel: true, revision: 1 });
await login("leader");
await api("hr?section=people");
await api("payroll?section=rates", undefined, 403);
await api("payroll?section=export&key=" + ex.id, undefined, 403);
await act("hrRate", rate, 403);
await act("hrExport", { statement: key, note }, 403);
await login("viewer");
await api("performance?section=teams");
await api("hr?section=people", undefined, 403);
await api("payroll?section=detail&key=" + key, undefined, 403);
console.log(
  "Workforce, skill, payroll, performance, privacy and APS passed",
  checks,
  "HTTP checks",
);
