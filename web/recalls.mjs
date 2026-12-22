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
  await page.goto(base + '/#config')
  await btn('试点自检').click()
  await btn('导出自检表').waitFor()
  await page.getByLabel('试点产线').selectOption('2')
  const download = page.waitForEvent('download')
  await btn('导出自检表').click()
  assert.match((await download).suggestedFilename(), /试点自检-2号线/)
  await page.screenshot({ path: '.local/v10-readiness.png', fullPage: true })
  await btn('登录审计').click()
  await page.getByLabel('只看登录失败').check()
  await page.locator('.readiness').getByText('auditcheck').first().waitFor()
  await page.locator('nav').getByText('食安质检').click()
  await btn('成品召回').click()
  await page.getByLabel('召回状态').selectOption('全部')
  const closed = page
    .locator('.recalls article')
    .filter({ hasText: '已结案' })
    .first()
  await closed.getByText('连锁店').first().waitFor()
  const xlsx = page.waitForEvent('download')
  await closed.getByText('导出记录').click()
  assert.match((await xlsx).suggestedFilename(), /成品召回/)
  const code = await page
    .getByLabel('成品批号')
    .locator('option')
    .filter({ hasText: 'W-P' })
    .first()
    .getAttribute('value')
  await page.getByLabel('成品批号').selectOption(code)
  await btn('发起隔离').click()
  await page.getByLabel('原因或凭证编号').fill('手机复核留样 QA-110')
  await btn('确认记录').click()
  await page
    .locator('.recalls article')
    .getByText('隔离中', { exact: true })
    .first()
    .waitFor()
  assert.equal(await btn('确认召回').count(), 0)
  await page.setViewportSize({ width: 390, height: 844 })
  await page.screenshot({ path: '.local/v10-recall.png', fullPage: true })
  assert(
    await page.evaluate(
      () => document.documentElement.scrollWidth <= innerWidth,
    ),
  )
  await page.goto(base + '/#incidents')
  await page.getByLabel('异常类型').selectOption('召回')
  await page
    .locator('.incidents article')
    .first()
    .getByText('前往处理', { exact: false })
    .click()
  await page.locator('.recalls').waitFor()
  assert.equal(await page.getByLabel('成品批号').inputValue(), code)
  await page.context().setOffline(true)
  await page.getByText('召回清单未更新', { exact: false }).waitFor()
  assert.deepEqual(errors, [])
  console.log(
    'Single-line readiness, login audit, recall export, containment, incident navigation and offline interlock passed',
  )
} finally {
  await browser.close()
}
