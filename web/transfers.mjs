import { chromium } from './browser.mjs'
import assert from 'node:assert/strict'
const base = process.env.BASE
assert.equal(base, 'http://127.0.0.1:5281')
const browser = await chromium.launch({
  executablePath:
    process.env.CHROME ||
    '/Applications/Google Chrome.app/Contents/MacOS/Google Chrome',
  headless: true,
})
try {
  const page = await browser.newPage({ viewport: { width: 1360, height: 900 } })
  page.setDefaultTimeout(9000)
  const errors = []
  page.on('pageerror', (e) => errors.push(e.message))
  const btn = (name) => page.getByRole('button', { name, exact: true })
  await page.goto(base)
  await btn('任务中心').click()
  await btn('提交导出').waitFor()
  const submit = page.waitForResponse(
    (r) =>
      r.url().endsWith('transfers/export') && r.request().method() === 'POST',
  )
  await btn('提交导出').click()
  const { id } = (await (await submit).json()).data
  await page.reload()
  const latest = page
    .locator('.transfer article')
    .filter({ hasText: id.slice(0, 8) })
  await latest.getByText('已完成').waitFor()
  const out = page.waitForEvent('download')
  await latest.locator('a').click()
  assert.match((await out).suggestedFilename(), /操作流水-.*xlsx/)
  const template = page.waitForEvent('download')
  await btn('下载业务模板').click()
  const { unzipSync, zipSync, strFromU8, strToU8 } = await import('fflate')
  const { readFileSync } = await import('node:fs')
  const files = unzipSync(readFileSync(await (await template).path()))
  const name = 'xl/worksheets/sheet1.xml'
  files[name] = strToU8(
    strFromU8(files[name])
      .replaceAll('示例', '二次试导')
      .replaceAll('DEMO-', 'PAGED-'),
  )
  await page.locator('.transfer input[type=file]').setInputFiles({
    name: '样品盘点.xlsx',
    mimeType:
      'application/vnd.openxmlformats-officedocument.spreadsheetml.sheet',
    buffer: Buffer.from(zipSync(files)),
  })
  await btn('上传并预检').click()
  const record = page
    .locator('.transfer article')
    .filter({ hasText: '样品盘点.xlsx' })
  await record.getByText('待确认').waitFor()
  await page.screenshot({ path: '.local/v12-center.png' })
  await btn('核对入账').click()
  await page.getByPlaceholder('来源单据或盘点说明').fill('试盘点 002')
  await btn('确认入账').click()
  await record.getByText('已完成').waitFor()
  await page.setViewportSize({ width: 390, height: 844 })
  assert(
    await page.evaluate(
      () => document.documentElement.scrollWidth <= innerWidth,
    ),
  )
  await page.screenshot({ path: '.local/v12-phone.png' })
  await page.goto(base + '/#stock')
  await page.getByPlaceholder('按编号、名称或状态筛选').fill('PG-ASY-')
  await page.locator('.balances tbody tr').first().waitFor()
  await btn('下一页').click()
  await page.getByText('第 2 页', { exact: false }).waitFor()
  assert.equal(await page.locator('.balances tbody tr').count(), 100)
  assert.deepEqual(errors, [])
  console.log(
    'Browser passed: background export and download after reload, upload, confirmation, mobile view and paged balances',
  )
} finally {
  await browser.close()
}
