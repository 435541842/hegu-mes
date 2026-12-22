import { chromium } from './browser.mjs'
import assert from 'node:assert/strict'
import { X509Certificate, createHash } from 'node:crypto'
import { readFileSync } from 'node:fs'
const cert = new X509Certificate(readFileSync(process.env.NODE_EXTRA_CA_CERTS))
const pin = createHash('sha256')
  .update(cert.publicKey.export({ format: 'der', type: 'spki' }))
  .digest('base64')
const base = 'https://127.0.0.1:5912'
const browser = await chromium.launch({
  executablePath:
    process.env.CHROME ||
    '/Applications/Google Chrome.app/Contents/MacOS/Google Chrome',
  headless: true,
  args: ['--ignore-certificate-errors-spki-list=' + pin],
})
try {
  const page = await browser.newPage({
    viewport: { width: 1380, height: 850 },
  })
  page.setDefaultTimeout(6000)
  await page.goto(base + '/#config')
  await page
    .getByPlaceholder('密码', { exact: true })
    .fill(process.env.MES_PASS_ADMIN)
  await page.getByRole('button', { name: '登录工作台' }).click()
  await page.getByText('远程管理入口', { exact: false }).first().waitFor()
  await page.getByRole('button', { name: '运行状态' }).click()
  await page.getByText('可读写').waitFor()
  assert.equal(await page.locator('a[href="/docs/"]').count(), 0)
  assert.equal(
    (await page.request.get(base + '/openapi/v1.json')).status(),
    403,
  )
  assert.equal((await page.request.get(base + '/docs/')).status(), 403)
  assert.equal((await page.request.get(base + '/docs/scalar.js')).status(), 403)
  await page
    .locator('.stats')
    .getByText(/2\s*\/\s*2/)
    .waitFor()
  assert.equal((await page.request.get(base+'/api/v1/production-board')).status(),200)
  const ebrApi=base+'/api/v1/ebr'
  assert.equal((await page.request.get(ebrApi)).status(),200)
  assert.equal((await page.request.post(ebrApi,{headers:{'X-Mes':'1'},data:{id:crypto.randomUUID(),batch:'B-1',action:'submit'}})).status(),403)
  const sopApi=base+'/api/v1/sop'
  assert.equal((await page.request.get(sopApi)).status(),200)
  assert.equal((await page.request.post(sopApi,{headers:{'X-Mes':'1'},data:{id:crypto.randomUUID(),line:1,action:'sign'}})).status(),403)
  const andonApi=base+'/api/v1/andon'
  assert.equal((await page.request.get(andonApi)).status(),200)
  assert.equal((await page.request.post(andonApi,{headers:{'X-Mes':'1'},data:{
    id:crypto.randomUUID(),line:1,action:'call',device:'D01',kind:'质量'
  }})).status(),403)
  const linesApi=base+'/api/v1/line-cases'
  assert.equal((await page.request.get(linesApi)).status(),200)
  assert.equal((await page.request.post(linesApi,{headers:{'X-Mes':'1'},data:{
    id:crypto.randomUUID(),line:1,action:'stop',cause:'设备',note:'远程禁止停线'
  }})).status(),403)
  const stopApi=base+'/api/v1/freezes'
  assert.equal((await page.request.get(stopApi)).status(),200)
  assert.equal((await page.request.post(stopApi,{headers:{'X-Mes':'1'},data:{
    id:crypto.randomUUID(),ticket:1,revision:1,action:'request',note:'远程不得办理现场签收'
  }})).status(),403)
  await page.screenshot({ path: '.local/v06-remote.png' })
  // A write on the other app must invalidate the first app's read model via PostgreSQL.
  const api = 'https://127.0.0.1:5921/api/v1/'
  const post = async (path, data, cookie = '') => {
    const res = await fetch(api + path, {
      method: 'POST',
      headers: {
        'X-Mes': '1',
        Cookie: cookie,
        'Content-Type': 'application/json',
      },
      body: JSON.stringify(data),
    })
    assert.equal(res.status, 200)
    return res
  }
  const login = await post('login', {
    login: 'admin',
    password: process.env.MES_PASS_ADMIN,
  })
  const cookie = login.headers.get('set-cookie').split(';')[0]
  const response = page.waitForResponse(
    async (r) => {
      if (!r.url().includes('/api/v1/state?compact') || !r.ok()) return false
      const { data } = await r.json()
      return (
        data.partial &&
        (data.delta?.partners ?? data.partners)?.some((p) => p.name === '双节点通知测试') &&
        !data.orders
      )
    },
    { timeout: 5000 },
  )
  await post(
    'actions/partner',
    {
      id: crypto.randomUUID(),
      device: 'HA',
      partnerKind: '客户',
      name: '双节点通知测试',
    },
    cookie,
  )
  await response
  console.log('Cross-node change notification and incremental refresh passed')
  await page.getByRole('button', { name: '工位设备' }).click()
  assert.equal(await page.getByText('绑定本机').count(), 0)
  await page.locator('nav').getByText('扫码投料').click()
  await page.getByText('当前批次').waitFor()
  assert.equal(await page.locator('.scanform').count(), 0)
  await page.locator('nav').getByText('生产工单').click()
  await page.getByText('新建工单').waitFor()
  assert.equal(await page.getByRole('button', { name: '确认开工' }).count(), 0)
  await page.waitForFunction(
    () => !!navigator.serviceWorker.controller,
    undefined,
    { timeout: 5000 },
  )
  await page.context().setOffline(true)
  await page.locator('.signal.bad').waitFor()
  await page.reload()
  await page.getByPlaceholder('密码', { exact: true }).waitFor()
  console.log(
    'Remote browser passed: management, live replication view, site controls hidden, offline re-entry denied',
  )
} finally {
  await browser.close()
}
