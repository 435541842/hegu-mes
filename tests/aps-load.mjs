import { execFileSync } from "node:child_process";
import assert from "node:assert/strict";
const schema = process.argv[2];
assert.equal(process.env.BASE, "http://127.0.0.1:5281");
assert.match(schema, /^test_[0-9a-f]{32}$/);
function sql(q) {
  execFileSync(
    "psql",
    [
      "-Xqw",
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
    ],
    {
      input:
        'begin;set local search_path to "' + schema + '";' + q + ";commit;",
    },
  );
}
sql(`
do $$
declare t text;
begin
 foreach t in array array['aps_lines','aps_runs','aps_targets'] loop
   begin
     execute format('delete from %I',t);
     raise exception 'missing fixture or writable %',t;
   exception when insufficient_privilege then null; end;
   begin
     execute format('truncate %I cascade',t);
     raise exception 'truncate enabled %',t;
   exception when insufficient_privilege then null; end;
 end loop;
end $$;
insert into lots(code,material,supplier,made,expires,received,qty,zone)
 values ('F28-LOAD','F28','隔离验证',current_date,current_date+30,2000,2000,'原料库');
insert into orders(code,product,line,plan,day)
 select 'APS-LOAD-'||n,'A28',11,1,current_date from generate_series(1,494) n`);
const base = process.env.BASE + "/api/v1/";
const login = await fetch(base + "login", {
  method: "POST",
  headers: { "Content-Type": "application/json", "X-Mes": "1" },
  body: JSON.stringify({ login: "admin" }),
});
const headers = {
  Cookie: login.headers.get("set-cookie").split(";")[0],
  "X-Mes": "1",
};
async function simulate() {
  const res = await fetch(base + "aps?days=14", { headers });
  const text = await res.text();
  assert.equal(res.status, 200, text.slice(0, 125));
  return JSON.parse(text);
}
const start = performance.now();
const data = await simulate();
const elapsed = Math.round(performance.now() - start);
assert.equal(data.jobs.length, 500);
assert.equal(data.plans.length, 3);
for (const plan of data.plans) {
  assert.equal(plan.slots.length + plan.waiting.length, 500);
  const seen = new Set(),
    end = new Map();
  for (const s of plan.slots) {
    assert(!seen.has(s.job.code));
    seen.add(s.job.code);
    const key = s.day + "/" + s.line;
    assert(s.start >= (end.get(key) ?? 480) && s.end <= 1020);
    end.set(key, s.end);
  }
}
sql(
  "insert into orders(code,product,line,plan) values ('APS-LOAD-501','B28',11,1)",
);
const over = await simulate();
assert.equal(over.overflow, true);
assert.deepEqual(over.plans, []);
console.log(
  "APS protected history and 500 jobs x 3 plans passed in",
  elapsed,
  "ms, overflow refused",
);
