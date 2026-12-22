import { chromium as engine } from 'playwright-core'

// Only retry process startup. Never replay a business action or a failed assertion.
export const chromium = {
  async launch(options) {
    const settings = { timeout: 20000, ...options }
    try {
      return await engine.launch(settings)
    } catch (error) {
      if (error.name !== 'TimeoutError') throw error
      console.warn('浏览器启动超时，重试一次', process.argv[1])
      return engine.launch(settings)
    }
  },
}
