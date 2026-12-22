import { chromium } from './browser.mjs'
import assert from 'node:assert/strict'
import { readFileSync } from 'node:fs'
export async function check(base) {
  assert.equal(base, 'http://127.0.0.1:5406')
  const browser = await chromium.launch({
    executablePath:
      process.env.CHROME ||
      '/Applications/Google Chrome.app/Contents/MacOS/Google Chrome',
  })
  try {
    const page = await browser.newPage({
      viewport: { width: 1440, height: 900 },
      acceptDownloads: true,
    })
    const errors = []
    page.on('pageerror', (e) => errors.push(e.message))
    page.setDefaultTimeout(12000)
    assert.equal(
      (
        await page.request.post(base + '/api/v1/login', {
          headers: { 'X-Mes': '1' },
          data: { login: 'admin' },
        })
      ).status(),
      200,
    )
    await page.goto(base + '/#config')
    await page.getByRole('button', { name: '运行状态', exact: true }).click()
    const recovery = page.getByRole('region',{name:'容灾与业务连续性'})
    await recovery.getByText('未接入',{exact:true}).waitFor()
    const download = page.waitForEvent('download')
    await recovery.getByRole('button',{name:'下载容灾报告'}).click()
    const report=JSON.parse(readFileSync(await (await download).path(),'utf8'))
    assert.equal(report.recovery.rpoMinutes,15)
    assert.equal(report.recovery.rtoMinutes,60)
    assert.equal(report.recovery.ageSeconds,null)
    const panel = page.getByRole('region', { name: '运行诊断' })
    await panel.getByText(/采样正常/).waitFor()
    for (const name of ['慢操作', '最长锁等待', '接口 P95']) {
      await panel.getByRole('button', { name, exact: true }).click()
      assert.equal(await panel.locator('.plot > div').count(), 60)
      assert((await panel.locator('.plot i').count()) > 0)
    }
    await panel.locator('summary').click()
    const saved = page.waitForEvent('download')
    await panel.getByRole('button', { name: '下载诊断报告' }).click()
    const file = await saved
    const payload = JSON.parse(readFileSync(await file.path(), 'utf8'))
    assert(payload.telemetry.tracing && payload.telemetry.history.length)
    assert(
      !/Cookie|Bearer|password|traceparent|secret-|SELECT |INSERT INTO /i.test(
        JSON.stringify(payload),
      ),
    )
    for (const width of [1440, 390]) {
      await page.setViewportSize({ width, height: 900 })
      assert(await recovery.evaluate(el=>el.scrollWidth<=el.clientWidth+1))
      await panel.scrollIntoViewIfNeeded()
      assert(
        await panel.evaluate(
          (el) =>
            el.getBoundingClientRect().right <= innerWidth + 1 &&
            el.scrollWidth <= el.clientWidth + 1,
        ),
      )
    }
    await page.route('**/api/v1/operations', async (route) => {
      const response = await route.fetch()
      const body = await response.json()
      ;(body.data ?? body).telemetry.latest.at = '2020-01-01T00:00:00Z'
      await route.fulfill({ response, json: body })
    })
    await page.getByRole('button', { name: '刷新状态' }).click()
    await panel.getByText(/采样不可用/).waitFor()
    assert.deepEqual(errors, [])
    console.log(
      'Admin diagnosis, trends, stale state and JSON download passed on desktop and 390px',
    )
  } finally {
    await browser.close()
  }
}
