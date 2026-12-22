// Only the disposable 5281 schema may be used for fault injection.
import assert from 'node:assert/strict'
import { execFileSync } from 'node:child_process'
import { readFileSync } from 'node:fs'
const base = process.env.BASE
assert.equal(base, 'http://127.0.0.1:5281')
const schema = process.argv[2]
assert.match(schema, /^test_[0-9a-f]{32}$/)
assert.ok(
  readFileSync('.local/test-server.log', 'utf8').includes(
    'MES_TEST_SCHEMA=' + schema + '\n',
  ),
)
const sql = (statement) =>
  execFileSync(
    'psql',
    [
      '-Xqw',
      '-h',
      '127.0.0.1',
      '-p',
      process.env.HEGU_TEST_PORT || '55437',
      '-U',
      'hegu',
      '-d',
      'postgres',
      '-v',
      'ON_ERROR_STOP=1',
      '-c',
      statement,
    ],
    {
      env: {
        ...process.env,
        PGPASSWORD: readFileSync('.local/dbpass', 'utf8').trim(),
      },
    },
  )
const login = await fetch(base + '/api/v1/login', {
  method: 'POST',
  headers: { 'X-Mes': '1', 'Content-Type': 'application/json' },
  body: JSON.stringify({ login: 'admin' }),
})
assert.equal(login.status, 200)
const headers = { Cookie: login.headers.get('set-cookie').split(';')[0] }
const read = () => fetch(base + '/api/v1/operations', { headers })
assert.equal((await read()).status, 200)
sql(
  'alter table ' +
    schema +
    '.schema_migrations rename to unavailable_migrations',
)
let trace
try {
  const response = await read()
  assert.equal(response.status, 500)
  const error = await response.json()
  trace = error.traceId
  assert.equal(error.code, 'INTERNAL_ERROR')
  assert.equal(error.traceId, response.headers.get('X-Trace-Id'))
  assert.doesNotMatch(
    JSON.stringify(error),
    /postgres|schema_migrations|42P01|select |Exception|\.cs:/i,
  )
} finally {
  sql(
    'alter table ' +
      schema +
      '.unavailable_migrations rename to schema_migrations',
  )
}
const recovery = await read()
assert.equal(recovery.status, 200)
const stats = (await recovery.json()).performance
assert.ok(stats.total.errors >= 1)
assert.ok(stats.incidents.some(x => x.status === 500 && x.trace === trace && x.route === 'GET /api/v1/operations'))
console.log(
  'Isolated database fault passed: sanitized server error, request correlation and recovery',
)
