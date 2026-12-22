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
  const download = async (name) => {
    const file = page.waitForEvent('download')
    await btn(name).click()
    return await file
  }
  const width = async () =>
    assert(
      await page.evaluate(
        () => document.documentElement.scrollWidth <= window.innerWidth,
      ),
    )
  page.on('pageerror', (e) => console.error(e.message))
  await page.goto(base + '/#base')
  await btn('业务导入').click()
  const file = await download('业务模板')
  await file.saveAs('.local/v11-template.xlsx')
  const choose = () =>
    page
      .locator('.business input[type=file]')
      .setInputFiles('.local/v11-template.xlsx')
  await choose()
  await page.getByText(/预检通过/).waitFor()
  await page.screenshot({ path: '.local/v11-import.png' })
  await page.getByPlaceholder('来源单据或导入说明').fill('浏览器试导')
  await btn('确认整表导入').click()
  await page.getByText('已导入 4 行', { exact: false }).waitFor()
  await choose()
  await page.getByText('4 行有误', { exact: false }).waitFor()
  assert.match(
    (await download('导出错误清单')).suggestedFilename(),
    /业务导入错误/,
  )
  await page.goto(base + '/#home')
  await btn('管理报表').click()
  await page.locator('.management .metrics').waitFor()
  await page.getByLabel('起始生产日').fill('2025-01-02')
  await page.getByLabel('截止生产日').fill('2025-01-02')
  await page.getByText(/工单累计达成率 · 100.0%/).waitFor()
  const metrics = page.locator('.management .metrics strong').first()
  assert.equal(await metrics.innerText(), '720')
  assert(
    (await page.locator('.management .output-row i').first().boundingBox())
      .width > 250,
  )
  await page.screenshot({ path: '.local/v11-management.png' })
  const filters = page.locator('.filters select')
  await filters.nth(0).selectOption('10')
  await filters.nth(1).selectOption('白班')
  assert.equal(await metrics.innerText(), '0')
  await filters.nth(1).selectOption('夜班')
  assert.equal(await metrics.innerText(), '48')
  const out = await download('导出报表')
  const { readFileSync } = await import('node:fs')
  const { unzipSync, strFromU8 } = await import('fflate')
  const xml = strFromU8(
    unzipSync(readFileSync(await out.path()))['xl/worksheets/sheet1.xml'],
  )
  assert.match(xml, /NIGHT-WO-10/)
  assert.match(xml, /夜班/)
  assert.doesNotMatch(xml, /NIGHT-WO-11/)
  await page.setViewportSize({ width: 390, height: 844 })
  await width()
  await page.goto(base + '/#feed')
  await btn('大字模式').click()
  await page.reload()
  await btn('标准字号').waitFor()
  assert((await page.locator('.scanform .primary').boundingBox()).height >= 60)
  await width()
  await page.screenshot({ path: '.local/v11-large.png' })
  await page.evaluate(async () => {
    const post = async (data) => {
      const r = await fetch('/api/v1/terminal', {
        method: 'POST',
        headers: {
          'X-Terminal': localStorage.terminal,
          'X-Mes': '1',
          'Content-Type': 'application/json',
        },
        body: JSON.stringify(data),
      })
      if (!r.ok) throw Error(await r.text())
      return r.json()
    }
    const { code } = await post({
      line: 10,
      mode: 'enroll',
      target: 'D02',
      note: '测试实物样本',
    })
    await post({ mode: 'activate', code })
  })
  await page.reload()
  await btn('扫码联调').click()
  await page.getByPlaceholder(/留空生成/).fill('DEMO-LOT-001')
  await btn('开始联调').click()
  await page.getByLabel('回扫内容').fill('DEMO-LOT-001')
  await page.getByLabel('回扫内容').press('Enter')
  await page.getByText('回扫一致，联调通过').waitFor()
  await page.getByPlaceholder(/留空生成/).fill('')
  await btn('开始联调').click()
  await page.getByAltText('测试二维码').waitFor()
  await width()
  await page.screenshot({ path: '.local/v11-scanner.png' })
  await page.getByPlaceholder(/无法识读时/).fill('未连接硬件')
  await btn('登记失败').click()
  await page.getByText(/联调未通过/).waitFor()
  await page.getByLabel('读码设备').selectOption('相机')
  await btn('开始联调').click()
  await page.getByAltText('测试二维码').waitFor()
  await page.evaluate(async () => {
    const image = document.querySelector('.sample img')
    await image.decode()
    navigator.mediaDevices.getUserMedia = async () => {
      const canvas = document.createElement('canvas')
      canvas.width = canvas.height = 360
      const stream = canvas.captureStream(10)
      const id = setInterval(() => {
        if (stream.getTracks()[0].readyState === 'ended')
          return clearInterval(id)
        canvas.getContext('2d').drawImage(image, 0, 0)
      }, 80)
      return stream
    }
  })
  await btn('相机扫码').click()
  await page.waitForFunction(()=>document.querySelector('.sample img')&&!document.querySelector('dialog[open]'),null,{timeout:15000})
  await btn('核对读码').click()
  await page.getByText('回扫一致，联调通过').waitFor()
  assert.deepEqual(errors, [])
  console.log(
    'Business XLSX round trip and duplicate rejection, filtered export, 390px large controls and scanner outcomes passed',
  )
} finally {
  await browser.close()
}
