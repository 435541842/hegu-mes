import { chromium as engine } from 'playwright-core'

// The process can accept a connection while the first renderer is still stuck.
// Probe only a blank page. Never retry a navigation, assertion or business action.
async function start(settings) {
  const browser = await engine.launch(settings)
  let timer
  try {
    const timeout = new Promise((_, reject) => {
      timer = setTimeout(() => {
        const error = new Error('测试浏览器未能建立空白页')
        error.name = 'TimeoutError'
        reject(error)
      }, 15000)
    })
    const probe = async () => {
      const page = await browser.newPage()
      await page.close()
    }
    await Promise.race([probe(), timeout])
    return browser
  } catch (error) {
    await browser.close().catch(() => {})
    throw error
  } finally {
    clearTimeout(timer)
  }
}

export const chromium = {
  async launch(options) {
    const settings = { timeout: 20000, ...options }
    try {
      return await start(settings)
    } catch (error) {
      if (error.name !== 'TimeoutError') throw error
      console.warn('浏览器启动超时，重试一次', process.argv[1])
      return start(settings)
    }
  },
}
