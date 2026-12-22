import { chromium } from './browser.mjs'
import assert from 'node:assert/strict'
import { unzipSync, strFromU8 } from 'fflate'
import { readFileSync } from 'node:fs'
const base = process.env.BASE
assert.equal(base, 'http://127.0.0.1:5281')
const browser = await chromium.launch({
  executablePath:
    process.env.CHROME ||
    '/Applications/Google Chrome.app/Contents/MacOS/Google Chrome',
  args: [
    '--disable-background-timer-throttling',
    '--disable-renderer-backgrounding',
  ],
})
const page = await browser.newPage({ viewport: { width: 1440, height: 1000 } })
const errors = []
page.on('pageerror', (e) => errors.push(e.message))
page.setDefaultTimeout(14000)
try {
  const click = (parent, name) =>
    parent.getByRole('button', { name, exact: true }).click()
  const form = page.locator('form.dialog')
  const state = async () =>
    await (await page.request.get(base + '/api/v1/state')).json()
  await page.goto(base + '/#stock')
  await page.waitForSelector('nav')
  const s = await state()
  const planned = s.batches.find(
    (b) => b.product === 'W17-1' && b.state === '已结批',
  )
  const final = s.batches.find((b) => b.product === 'W17-3')
  assert.ok(planned && final)
  await click(
    page.locator('[data-staging="' + planned.code + '"]'),
    '半成品入库',
  )
  await form.locator('select').selectOption('冷库')
  await click(form, '确认半成品入库')
  await form.waitFor({ state: 'hidden' })
  const id = (await state()).batches.find(
    (b) => b.code === planned.code,
  ).wip_lot
  assert.match(id, /^WIP-/)
  await page.getByRole('button', { name: /自制半成品/ }).click()
  const row = page.locator('[data-lot="' + id + '"]')
  await row.getByText('冻结待检').waitFor()
  assert(await row.getByText('发料', { exact: true }).isDisabled())
  assert.equal(await row.getByText('解冻', { exact: true }).count(), 0)
  await click(row, '标签')
  await form
    .locator('.sticker')
    .getByText(/自制半成品/)
    .waitFor()
  await page.reload()
  await page.goto(base + '/#qc')
  const qc = page.locator('[data-batch="' + planned.code + '"]')
  await click(qc, '核码放行')
  await form.locator('[name=lot]').fill(id)
  await click(form, '确认半成品放行')
  await qc.getByText('已放行', { exact: true }).waitFor()
  await page.goto(base + '/#stock')
  await page.getByRole('button', { name: /自制半成品/ }).click()
  await row.getByText('冷库', { exact: true }).waitFor()
  await page
    .locator('.stock-board')
    .screenshot({ path: '.local/v17-stock.png' })
  await page.goto(base + '/#trace')
  await page.locator('form.trace input').fill(final.code)
  await click(page.locator('form.trace'), '查询')
  const graph = page.locator('.process-trace')
  await graph.getByText('调味', { exact: true }).waitFor()
  assert.equal(await graph.locator('article').count(), 3)
  await graph.screenshot({ path: '.local/v17-process.png' })
  const pending = page.waitForEvent('download')
  await click(page, '导出 Excel')
  const xml = strFromU8(
    unzipSync(readFileSync(await (await pending).path()))[
      'xl/worksheets/sheet1.xml'
    ],
  )
  assert(
    xml.includes('未解释差额 kg') &&
      xml.includes('WIP-') &&
      xml.includes('禾谷试验门店'),
  )
  await page.setViewportSize({ width: 390, height: 844 })
  assert(await graph.evaluate((el) => el.scrollWidth <= el.clientWidth))
  await page.locator('.toast').waitFor({ state: 'hidden' })
  await page.setViewportSize({ width: 390, height: 1250 })
  await graph.scrollIntoViewIfNeeded()
  await graph.screenshot({ path: '.local/v17-mobile.png' })
  await page.goto(base + '/#management')
  await page.getByLabel('产出类型').selectOption('半成品')
  await page
    .locator('.management tbody')
    .first()
    .getByText('调味', { exact: true })
    .first()
    .waitFor()
  assert.equal(
    await page
      .locator('.management tbody')
      .first()
      .getByText('成品', { exact: true })
      .count(),
    0,
  )
  assert.deepEqual(errors, [])
  console.log(
    'WIP browser passed: cold storage, physical lot verification, three-stage mass, XLSX, mobile and management filter',
  )
} catch (e) {
  console.error((await page.locator('body').innerText()).slice(-640))
  await page.screenshot({ path: '.local/v17-failed.png' })
  throw e
} finally {
  await browser.close()
}
