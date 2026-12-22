import { chromium } from './browser.mjs'
import assert from 'node:assert/strict'
import { randomUUID } from 'node:crypto'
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
try {
  const page = await browser.newPage({ viewport: { width: 1440, height: 930 } })
  const errors = []
  page.on('pageerror', (e) => errors.push(e.message))
  page.setDefaultTimeout(14000)
  await page.goto(base)
  await page.waitForSelector('nav')
  const made = (await (await page.request.get(base + '/api/v1/state')).json())
    .today
  const lot = 'TH-RM01-' + randomUUID().slice(0, 5)
  const res = await page.request.post(base + '/api/v1/actions/receive', {
    headers: { 'X-Mes': '1' },
    data: {
      id: randomUUID(),
      device: 'D01',
      lot,
      qty: 20,
      material: 'RM01',
      supplier: '丰谷原料',
      made,
    },
  })
  assert.equal(res.status(), 200)
  await page.goto(base + '/#stock')
  await page.reload()
  const row = page.locator('[data-lot="' + lot + '"]')
  await row.getByText('退换货', { exact: true }).click()
  const desk = page.locator('dialog.supplier')
  const click = (name) =>
    desk.getByRole('button', { name, exact: true }).click()
  await desk.getByLabel('处理方式').selectOption('换货')
  await desk.getByLabel('退货数量').fill('5')
  await desk.getByLabel('退货单号').fill('TH-2026-0208')
  await desk.getByLabel('退货原因').fill('外袋印刷规格不符，供应商确认换货')
  await page.route(
    '**/api/v1/actions/supplierReturn',
    async (route) => {
      const saved = await route.fetch()
      assert.equal(saved.status(), 200)
      await route.abort()
    },
    { times: 1 },
  )
  await click('确认退货出库')
  await click('原单重试')
  await desk.getByText(/仓内余量 15 袋/).waitFor()
  await click('登记到货')
  await desk.getByLabel('到货数量').fill('3.25')
  await desk.getByLabel('送货单号').fill('DH-2026-309')
  await desk.getByLabel('新货生产日期').fill(made)
  await click('确认到货并冻结')
  await desk.getByText(/待到货 1.75 袋/).waitFor()
  await desk.getByLabel('到货筛选').selectOption('待到货')
  await desk.getByText('TH-2026-0208', { exact: true }).waitFor()
  const sheet = page.waitForEvent('download')
  await click('导出本页')
  const xml = strFromU8(
    unzipSync(readFileSync(await (await sheet).path()))[
      'xl/worksheets/sheet1.xml'
    ],
  )
  assert.match(xml, /TH-2026-0208/)
  assert.match(xml, /<v>1.75<\/v>/)
  await desk.screenshot({ path: '.local/v16-orders.png' })
  await page.setViewportSize({ width: 390, height: 844 })
  const fits = async () =>
    assert(await desk.evaluate((el) => el.scrollWidth <= el.clientWidth))
  await fits()
  await page.screenshot({ path: '.local/v16-phone.png' })
  await click('到货明细')
  await desk.getByText('DH-2026-309').waitFor()
  await fits()
  await desk.getByText('已冻结', { exact: true }).waitFor()
  await desk.locator('article button.link').click()
  const ledger = page.locator('dialog.ledger')
  await ledger.getByText('收支平衡').waitFor()
  await ledger.getByText('已冻结').waitFor()
  await ledger.getByText('换货到货', { exact: true }).waitFor()
  await page.keyboard.press('Escape')
  await ledger.waitFor({ state: 'hidden' })
  await row.getByText('对账', { exact: true }).click()
  await ledger.getByText('供应商退货', { exact: true }).waitFor()
  await ledger.getByText('收支平衡').waitFor()
  await ledger.getByText('退给供应商').waitFor()
  await page.keyboard.press('Escape')
  await ledger.waitFor({ state: 'hidden' })
  await row.getByText(lot, { exact: true }).click()
  const links = page.locator('.tracerow').filter({ hasText: 'DH-2026-309' })
  await links.getByRole('button', { name: /^L-/ }).click()
  await page
    .locator('.tracerow')
    .filter({ hasText: 'TH-2026-0208' })
    .getByRole('button', { name: lot })
    .click()
  await page.locator('.tracerow').filter({ hasText: '换货出库' }).waitFor()
  assert.deepEqual(errors, [])
  console.log(
    'Supplier UI passed: lost receipt replay, partial receipt, XLSX, 390px, frozen replacement, both ledgers',
  )
} finally {
  await browser.close()
}
