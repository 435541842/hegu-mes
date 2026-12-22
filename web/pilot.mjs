import { chromium } from './browser.mjs'
import QRCode from 'qrcode'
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
  const p = await browser.newPage({ viewport: { width: 390, height: 844 } })
  p.setDefaultTimeout(9500)
  const errors = []
  p.on('pageerror', (e) => errors.push(e.message))
  await p.addInitScript(
    (url) => {
      navigator.mediaDevices.getUserMedia = async () => {
        if (window.deny) throw new Error('denied')
        const c = document.createElement('canvas')
        c.width = c.height = 360
        const image = new Image()
        image.src = url
        await image.decode()
        const stream = c.captureStream(12)
        window.track = stream.getVideoTracks()[0]
        const timer = setInterval(() => {
          if (window.track.readyState === 'ended') return clearInterval(timer)
          if (!window.paused) c.getContext('2d').drawImage(image, 0, 0)
        }, 80)
        return stream
      }
    },
    await QRCode.toDataURL('L-RM01', { width: 360 }),
  )
  const button = (name) => p.getByRole('button', { name, exact: true })
  await p.goto(base)
  await button('异常处置').click()
  await p.locator('.incidents article').first().waitFor()
  assert(
    await p.evaluate(() => document.documentElement.scrollWidth <= innerWidth),
  )
  await p.screenshot({ path: '.local/v09-incidents.png' })
  await p.goto(base + '/#stock')
  await button('发料与预警设置').click()
  await p.locator('.strategy form select').selectOption('FIFO')
  await button('保存策略').click()
  await p.locator('.strategy b').getByText('先进先出').waitFor()
  await p.goto(base + '/#feed')
  await p.locator('select.wide').selectOption('B-1')
  await p.evaluate(() => navigator.serviceWorker.ready.then(() => true))
  await p.context().setOffline(true)
  await p.reload()
  await p.locator('select.wide').selectOption('B-1')
  await button('相机扫码').click()
  await p.waitForFunction(
    () => document.querySelector('.scanform input')?.value === 'L-RM01',
  )
  assert(await p.evaluate(() => window.track.readyState === 'ended'))
  await p.screenshot({ path: '.local/v09-camera.png' })
  await p.evaluate(() => {
    window.paused = true
  })
  await button('相机扫码').click()
  await p.waitForFunction(() => window.track.readyState === 'live')
  await button('关闭相机').click()
  assert(await p.evaluate(() => window.track.readyState === 'ended'))
  await p.evaluate(() => {
    window.deny = true
  })
  await button('相机扫码').click()
  await p.getByText('相机不可用', { exact: false }).waitFor()
  assert.deepEqual(errors, [])
  console.log(
    'Mobile incident list, policy editing, offline QR video recognition, track release, cancellation and denied permission passed',
  )
} finally {
  await browser.close()
}
