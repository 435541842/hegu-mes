import { chromium } from './browser.mjs'
import assert from 'node:assert/strict'
const base = process.env.BASE || 'http://127.0.0.1:5280'
const browser = await chromium.launch({
  executablePath:
    process.env.CHROME ||
    '/Applications/Google Chrome.app/Contents/MacOS/Google Chrome',
  headless: true,
  args: [
    '--disable-background-timer-throttling',
    '--disable-renderer-backgrounding',
    '--disable-backgrounding-occluded-windows',
  ],
})
try {
  const context = await browser.newContext({
    viewport: { width: 1440, height: 960 },
  })
  const page = await context.newPage()
  page.setDefaultTimeout(12000)
  page.on('response', (r) => {
    if (!r.ok()) console.log(r.status(), r.url())
  })
  page.on('console', (m) => {
    if (m.type() === 'error') {
      console.log(m.text())
      if (/^(TypeError|ReferenceError|RangeError):/.test(m.text())) errors.push(m.text())
    }
    if (m.text().includes("Result given for 'changed'")) errors.push(m.text())
  })
  const errors = []
  page.on('pageerror', (e) => {
    errors.push(e.message)
    console.error(e.message)
  })
  await page.goto(base)
  await page.waitForSelector('nav').catch(async (e) => {
    console.log(await page.locator('body').innerText())
    throw e
  })
  await page.waitForSelector('tbody tr')
  await page.screenshot({ path: '.local/dashboard.png', fullPage: true })
  const buttons = page.locator('nav button')
  assert.equal(await buttons.count(), 49)
  assert.equal(await buttons.filter({hasText:'工艺路线'}).count(), 1)
  assert.equal(await buttons.filter({hasText:'低代码扩展'}).count(),1)
  assert.equal(await buttons.filter({hasText:'智能分析'}).count(), 1)
  assert.equal(await buttons.filter({ hasText: '能源管理' }).count(), 1)
  assert.equal(await buttons.filter({ hasText: '精细排程' }).count(), 1)
  await page.getByText('生产大屏', { exact: true }).click()
  const wall = page.locator('.wall')
  await wall
    .locator('article')
    .nth(14)
    .waitFor()
    .catch(async (e) => {
      console.error(
        'Wall readiness',
        page.url(),
        (await page.locator('body').innerText()).slice(0, 500),
      )
      throw e
    })
  assert.equal(await wall.locator('article').count(), 15)
  await page.screenshot({ path: '.local/v07-screen.png' })
  await page.setViewportSize({ width: 1366, height: 768 })
  assert(await wall.evaluate((el) => el.scrollHeight <= el.clientHeight + 1))
  await page.context().setOffline(true)
  await wall.getByText('数据未更新').waitFor()
  await page.context().setOffline(false)
  await wall.getByText('实时更新').waitFor()
  await wall.getByText('返回总览').click()
  await page.setViewportSize({ width: 1440, height: 960 })
  await page.getByText('生产日报', { exact: true }).click()
  const daily = page.locator('.production')
  await daily.locator('tbody tr').first().waitFor()
  await page.screenshot({ path: '.local/v07-daily.png', fullPage: true })
  if (base === 'http://127.0.0.1:5281' && process.env.SHIFT_FIXTURES) {
    await daily.locator('input[type=date]').fill('2024-02-29')
    await daily.locator('input[type=date]').blur()
    await daily.getByText('SHIFT-BOUNDARY', { exact: true }).first().waitFor()
    await daily.getByText('用料明细', { exact: true }).click()
    await daily.locator('.cost').waitFor()
    const file = page.waitForEvent('download')
    await daily.getByText('导出日报').click()
    await (await file).saveAs('.local/v07-day.xlsx')
  }
  await daily.getByText('交接班', { exact: true }).click()
  await daily.getByLabel('交接产线').waitFor()
  if (base === 'http://127.0.0.1:5281') {
    await daily.getByLabel('交接产线').selectOption('4')
    await daily.locator('textarea').fill('已核对 4 号线物料，请接班核查')
    await daily.getByText('登记交班', { exact: true }).click()
    await daily.getByText('请由另一账号核对接班。').waitFor()
    const receiver = await browser.newPage({
      viewport: { width: 390, height: 844 },
    })
    receiver.setDefaultTimeout(6000)
    await receiver.request.post(base + '/api/v1/login', {
      data: { login: 'operator' },
      headers: { 'X-Mes': '1' },
    })
    await receiver.goto(base + '/#shifts')
    const desk = receiver.locator('.production')
    await desk.getByRole('button', { name: /4 号线 (白班|夜班)/ }).click()
    await desk.locator('textarea').fill('交班信息已核实')
    await desk.getByText('确认接班', { exact: true }).click()
    await desk.getByText('交班信息已核实').waitFor()
    await daily.getByText('交班信息已核实').waitFor()
    assert(
      await receiver.evaluate(
        () => document.documentElement.scrollWidth <= 390,
      ),
    )
    await receiver.close()
  }
  await page.screenshot({ path: '.local/v07-shift.png' })
  await daily.getByText('总览', { exact: true }).click()
  console.log(
    'Browser passed: production wall, stale indicator, daily and shifts',
  )
  const menu = name => buttons.filter({ hasText: name })
  for (const name of ['生产工单','扫码投料','报工与退料','批次库存','智能仓储','成品出入库','食安质检','标签打印','批次追溯','物料与配方','操作流水','产线配置']) {
    await menu(name).click()
    await page.waitForSelector(name === '智能仓储' ? '.storage h1' : '.heading')
  }
  await page.getByRole('button', { name: '运行状态' }).click()
  await page.getByText('可读写', { exact: true }).waitFor()
  await page.locator('.migrations summary').click()
  await page.getByText(/0053.*监控/).waitFor()
  await page.screenshot({ path: '.local/v14-status.png' })
  const docs = await page.context().newPage()
  const external = []
  docs.on('request', (r) => {
    if (/^https?:/.test(r.url()) && !r.url().startsWith(base + '/'))
      external.push(r.url())
  })
  const url = await page.locator('a[href="/docs/"]').getAttribute('href')
  await docs.goto(base + url)
  await docs
    .getByText('扫码投料', { exact: true })
    .first()
    .waitFor({ timeout: 12000 })
  assert.deepEqual(external, [])
  await docs.close()
  await page.bringToFront()
  console.log('Browser passed: migration history and local API reference')
  if (base.endsWith(':5281')) {
    await menu('操作流水').click({ noWaitAfter: true })
    const log = page.locator('.audit')
    await log.locator('tbody tr').first().waitFor()
    await log.getByText('下一页').click()
    await log.getByText(/第 2 页/).waitFor()
    await log.getByText('上一页').click()
    await page.locator('.search input').fill('同步检验客户')
    await log.getByText(/同步检验客户/).waitFor()
    assert.equal(await log.locator('tbody tr').count(), 1)
    const csv = page.waitForEvent('download')
    await log.getByText('导出本页 CSV').click()
    await (await csv).saveAs('.local/audit.csv')
    await page.setViewportSize({ width: 390, height: 844 })
    await page.screenshot({ path: '.local/v06-audit.png' })
    await page.setViewportSize({ width: 1440, height: 960 })
  }
  await menu('批次追溯').click()
  await page.locator('.trace input').fill('B-1')
  await page.locator('.trace button').click()
  await page.getByText('来源物料 4 批').waitFor()
  await menu('扫码投料').click()
  await page.locator('select.wide').selectOption('B-1')
  await page.setViewportSize({ width: 390, height: 844 })
  await page.screenshot({ path: '.local/feed-mobile.png', fullPage: true })
  await page.getByText('手输模式 · 切换扫码枪').click()
  assert.equal(
    await page.locator('.scanform input').getAttribute('inputmode'),
    'none',
  )
  await page.getByText('扫码枪模式 · 切换手输').click()
  if (base === 'http://127.0.0.1:5281') {
    await page.setViewportSize({ width: 1440, height: 960 })
    await menu('食安质检').click()
    const card = page.locator('[data-batch="B-1"]')
    const dialog = page.locator('.dialog')
    const submit = async () => {
      await dialog.locator('.primary').click()
      await dialog
        .waitFor({ state: 'hidden', timeout: 4000 })
        .catch(async (e) => {
          console.log(await dialog.innerText())
          throw e
        })
    }
    await card.getByText('登记检查').click()
    await dialog.locator('select').last().selectOption('true')
    // Use a small real browser-encoded JPEG to exercise the camera upload path.
    const jpg = await page.evaluate(() => {
      const c = document.createElement('canvas')
      const ctx = c.getContext('2d')
      ctx.fillStyle = '#fff'
      ctx.fillRect(0, 0, c.width, c.height)
      ctx.fillStyle = '#111'
      ctx.fillText('Inspection test B-1', 10, 20)
      return c.toDataURL('image/jpeg').split(',')[1]
    })
    await dialog.locator('input[type=file]').setInputFiles({
      name: 'check.jpg',
      mimeType: 'image/jpeg',
      buffer: Buffer.from(jpg, 'base64'),
    })
    await submit()
    await card.getByText('✓ 清场').waitFor()
    await menu('扫码投料').click()
    await page.locator('select.wide').selectOption('B-1')
    await page.setViewportSize({ width: 390, height: 844 })
    await page.locator('.scanform input').fill('L-PK02')
    await page.locator('.scanform input').press('Enter')
    await page.locator('.scanform.rejected').waitFor()
    await page.locator('.recent-scans').getByText('已拦截').waitFor()
    await page.screenshot({ path: '.local/v07-reject.png' })
    await page.setViewportSize({ width: 1440, height: 960 })
    await menu('食安质检').click()
    await card.getByText('登记检查').click()
    await dialog.locator('select').first().selectOption('巡检')
    const measures = async (ok) => {
      await dialog
        .locator('select')
        .nth(ok ? 0 : 1)
        .selectOption('true')
      await dialog
        .locator('select')
        .nth(ok ? 1 : 2)
        .selectOption(ok ? 'true' : 'false')
      await dialog.locator('select').last().selectOption('true')
      await dialog.locator('input[type=number]').fill('80.16')
    }
    await measures(false)
    await dialog.locator('input[type=text]').fill('封口异常，隔离样品')
    await submit()
    await card.getByText('登记整改').waitFor()
    await page.screenshot({ path: '.local/quality-test.png', fullPage: true })
    await card.getByText('登记整改').click()
    await dialog.locator('input[type=text]').fill('封口已调整，抽样复查')
    await submit()
    await card.getByText('登记复验').click()
    await measures(true)
    await submit()
    await card.getByText('✓ 巡检').waitFor()
    await card.locator('.history > summary').click()
    await card.getByText(/照片已校验/).click()
    await card.getByText(/SHA-256 [a-f0-9]{64}/).waitFor()
    await card.screenshot({path:'.local/v522-photo.png'})
    await card.getByText('整改 · 封口已调整', { exact: false }).waitFor()
    assert.equal(await card.locator('article').count(), 3)
    console.log('Browser passed: JPEG, anomaly, remedy and recheck')
    await menu('扫码投料').click()
    await page.locator('select.wide').selectOption('B-1')
    await page
      .locator('tr')
      .filter({ hasText: 'L-RM01' })
      .getByText('离线预留')
      .click()
    await page.locator('button').filter({ hasText: '确认预留额度' }).click()
    await page.getByText('本机离线授权').waitFor()
    await page.locator('.dialog').waitFor({ state: 'hidden' })
    await page.context().setOffline(true)
    await page.locator('.signal.bad').waitFor()
    for (let i = 0; i < 2; i++) {
      await page.locator('.scanform input').fill('L-RM01')
      await page.locator('.scanform button').click()
      await page
        .locator('.scanresult')
        .filter({ hasText: i === 0 ? '待上传' : '额度已用尽' })
        .waitFor()
        .catch(async (e) => {
          console.log(await page.locator('body').innerText())
          throw e
        })
    }
    await menu('报工与退料').click()
    await page.getByText('新增报工').click()
    await dialog.locator('[name=qty]').fill('3')
    await dialog.locator('[name=scrap]').fill('0.15')
    await dialog.locator('[name=loose]').fill('0.25')
    await page.getByText('确认产量报工').click()
    await page.locator('.dialog').waitFor({ state: 'hidden' })
    await menu('扫码投料').click()
    await page.reload()
    await page.locator('.warning').filter({ hasText: '2 笔本地记录' }).waitFor()
    await page.context().setOffline(false)
    await page
      .locator('.warning')
      .filter({ hasText: '2 笔本地记录' })
      .waitFor({ state: 'hidden' })
    await page.locator('select.wide').selectOption('B-1')
    await page.getByText('交账并释放余量').click()
    await page.getByText('确认终端交账').click()
    await page.getByText('本机离线授权').waitFor({ state: 'hidden' })
    const state = await (await page.request.get(base + '/api/v1/state')).json()
    assert.equal(state.batches.find((b) => b.code === 'B-1').qty, 1523)
    assert.equal(
      state.allocations.find((a) => a.batch === 'B-1' && a.lot === 'L-RM01')
        .qty,
      17,
    )
    for (const committed of [true, false]) {
      await page.route(
        '**/api/v1/actions/feed',
        async (route) => {
          if (committed) assert.equal((await route.fetch()).status(), 200)
          await route.abort('connectionreset')
        },
        { times: 1 },
      )
      await page.locator('.scanform input').fill('L-RM01')
      await page.locator('.scanform button').click()
      await page
        .getByText('核对原操作')
        .waitFor()
        .catch(async (e) => {
          console.error(
            'Receipt check',
            committed,
            (await page.locator('body').innerText()).slice(0, 650),
          )
          throw e
        })
      await page.reload()
      await page.getByText('核对原操作').click()
      await page
        .locator('.scanresult')
        .filter({ hasText: committed ? '已扣库存' : '未扣库存' })
        .waitFor()
      const data = await (await page.request.get(base + '/api/v1/state')).json()
      assert.equal(
        data.allocations.find((a) => a.batch === 'B-1' && a.lot === 'L-RM01')
          .qty,
        16,
      )
    }
    console.log(
      'Lost responses before and after commit verified across refresh',
    )
    // The operator marks a material as stopped while disconnected. A second
    // browser must see that hold before any queued usage is charged.
    await page
      .locator('tr')
      .filter({ hasText: 'L-RM01' })
      .getByText('离线预留')
      .click()
    await dialog.locator('input[type=number]').fill('2')
    await submit()
    await page.getByText('现场停用', { exact: true }).waitFor()
    await page.context().setOffline(true)
    await page.locator('.signal.bad').waitFor()
    await page.locator('.scanform input').fill('L-RM01')
    await page.locator('.scanform button').click()
    await page.locator('.scanresult').filter({ hasText: '待上传' }).waitFor()
    page.once('dialog', (d) => d.accept())
    await page.getByText('现场停用', { exact: true }).click()
    await page.locator('.warning').filter({ hasText: '2 笔本地记录' }).waitFor()
    await page.context().setOffline(false)
    await page.locator('.warning').filter({ hasText: '1 笔本地记录' }).waitFor()
    const other = await browser.newPage()
    await other.goto(base + '/#reports')
    await other.locator('select.wide').selectOption('B-1')
    await other.getByText('授权暂停，需核实', { exact: false }).waitFor()
    const held = await (await other.request.get(base + '/api/v1/state')).json()
    const allocation = held.allocations.find(
      (a) => a.batch === 'B-1' && a.lot === 'L-RM01',
    )
    assert.equal(allocation.qty, 16)
    assert.equal(allocation.reserved, 2)
    assert.equal(
      held.grants.find((g) => g.allocation === allocation.id).blocked,
      true,
    )
    await other.locator('nav').getByText('产线配置').click()
    await other.getByRole('button', { name: '运行状态' }).click()
    await other.getByText('授权冻结', { exact: true }).waitFor()
    await other.screenshot({ path: '.local/v06-alert.png' })
    await other
      .locator('.alertlist')
      .getByText('查看 B-1', { exact: true })
      .click()
    await other.getByText('授权暂停，需核实', { exact: false }).waitFor()
    assert.equal(await other.locator('select.wide').inputValue(), 'B-1')
    await other.locator('nav').getByText('扫码投料').click()
    await other.locator('select.wide').selectOption('B-7')
    await other.locator('.scanform input').fill('L-RM04')
    await other.locator('.scanform input').press('Enter')
    await other.locator('.scanresult').filter({ hasText: '成功投料' }).waitFor()
    await other.locator('nav').getByText('报工与退料').click()
    await other.locator('select.wide').selectOption('B-7')
    const corrections = other.locator('.corrections')
    await corrections.getByText('投料撤销与报工纠正').click()
    await corrections.getByText('撤销投料', { exact: true }).first().click()
    await corrections.getByLabel('纠正原因').fill('误扫，已退回原机')
    await corrections.getByText('确认撤销投料').click()
    await corrections.getByText('已撤销', { exact: true }).first().waitFor()
    await corrections.getByText('产量报工').click()
    await corrections.getByText('修正报工', { exact: true }).first().click()
    await corrections.getByLabel('修正后箱数').fill('4')
    await corrections.getByLabel('纠正原因').fill('复核少一箱')
    await other.screenshot({ path: '.local/v08-correct.png', fullPage: true })
    await corrections
      .getByRole('button', { name: '确认修正报工', exact: true })
      .click()
    await corrections.getByText('报工已改为 4 箱').waitFor()
    await other.close()
    console.log('Browser passed: scan reversal and report correction')
    console.log(
      'Offline stop reported to second browser without consuming stock',
    )
    await menu('批次库存').click()
    await page.locator('.stock-board').waitFor()
    await page.screenshot({ path: '.local/stock.png' })
    await page.getByText('采购收货', { exact: true }).click()
    await dialog.locator('[name=lot]').fill('TEST-042')
    await dialog.locator('[name=supplier]').fill('回归供应商')
    await dialog.locator('select').first().selectOption('RM01')
    await dialog.locator('select').last().selectOption('冷库')
    await dialog.locator('[name=qty]').fill('15')
    await submit()
    const stock = page.locator('[data-lot="TEST-042"]')
    await stock.getByText('冷库').waitFor()
    await stock.getByText('移库').click()
    await dialog.locator('[name=note]').fill('移入原料区')
    await submit()
    await stock.getByText('原料库').waitFor()
    await stock.getByText('盘点').click()
    await dialog.locator('[name=qty]').fill('14.5')
    await dialog.locator('[name=note]').fill('少半袋，待检查')
    await submit()
    await stock.getByText('15 / 15 袋').waitFor()
    const ledger = page.locator('dialog.ledger')
    await stock.getByText('对账', { exact: true }).click()
    await ledger.getByText(/盘点差异待复核/).waitFor()
    await ledger.getByRole('button', { name: '关闭对账单' }).click()
    await ledger.waitFor({ state: 'hidden' })
    await page.getByRole('button', { name: /盘点待确认/ }).click()
    await page.getByText('复核', { exact: true }).click()
    await dialog.locator('select').selectOption('通过')
    await dialog.locator('[name=note]').fill('主管现场复点')
    await submit()
    await page.getByText('全部批次').click()
    await stock.getByText('14.5 / 15 袋').waitFor()
    await stock.getByText('对账', { exact: true }).click()
    await ledger.getByText('收支平衡').waitFor()
    await ledger
      .locator('.equation')
      .getByText('14.5', { exact: true })
      .first()
      .waitFor()
    await ledger
      .locator('tbody')
      .getByText('盘点复核', { exact: true })
      .waitFor()
    const sheet = page.waitForEvent('download')
    await ledger.getByText('导出本页').click()
    const { unzipSync, strFromU8 } = await import('fflate')
    const fs = await import('node:fs')
    const xml = strFromU8(
      unzipSync(fs.readFileSync(await (await sheet).path()))[
        'xl/worksheets/sheet1.xml'
      ],
    )
    assert.match(xml, /TEST-042/)
    assert.match(xml, /主管现场复点/)
    assert.match(xml, /<v>-0.5<\/v>/)
    await ledger.screenshot({ path: '.local/v15-ledger.png' })
    await page.setViewportSize({ width: 390, height: 844 })
    assert(await ledger.evaluate((el) => el.scrollWidth <= el.clientWidth))
    await page.screenshot({ path: '.local/v15-ledger-mobile.png' })
    await page.keyboard.press('Escape')
    await ledger.waitFor({ state: 'hidden' })
    console.log(
      'Ledger browser passed: pending, reviewed, current page XLSX, desktop and 390px',
    )
    await page.setViewportSize({ width: 390, height: 844 })
    assert.equal(
      await page.evaluate(() => document.documentElement.scrollWidth),
      390,
    )
    await page.locator('.toast').waitFor({ state: 'hidden' })
    await page.screenshot({ path: '.local/stock-mobile.png' })
    await page.setViewportSize({ width: 1440, height: 960 })
    await menu('成品出入库').click()
    await page.getByText('查看出货单').first().click()
    await page.emulateMedia({ media: 'print' })
    await page.locator('.waybill').getByText('连锁店').waitFor()
    await page.screenshot({ path: '.local/waybill.png' })
    await page.pdf({ path: '.local/dispatch.pdf', format: 'A4' })
    await page.emulateMedia({ media: 'screen' })
    await dialog.locator('.plain').click()
    await menu('批次追溯').click()
    const snapshot = await (
      await page.request.get(base + '/api/v1/state')
    ).json()
    const metrics = snapshot.totals.find(
      (t) => t.product === 'W-P' && t.state === '已结批',
    )
    const traceReport = await (
      await page.request.get(base + '/api/v1/trace/B-1')
    ).json()
    assert.equal(traceReport.reports.find((r) => r.qty === 3).scrap_kg, 0.15)
    await page.locator('.trace input').fill(metrics.batch)
    await page.locator('.trace button').click()
    await page.locator('.cost').getByText('90%').waitFor()
    await page.locator('.cost').getByText('20%', { exact: true }).waitFor()
    await page.screenshot({ path: '.local/yield.png' })
    const traceFile = page.waitForEvent('download')
    await page.getByText('导出 Excel').click()
    await (await traceFile).saveAs('.local/trace.xlsx')
    console.log(
      'Warehouse receipt, transfer, count and review, shipment print and batch metrics passed',
    )
    await menu('物料与配方').click()
    const download = page.waitForEvent('download')
    await page.getByText('下载模板').click()
    await (await download).saveAs('.local/test.xlsx')
    await page.locator('input[type=file]').setInputFiles('.local/test.xlsx')
    await page.getByText('确认批量导入').click()
    await page.getByText('即食燕麦').waitFor()
    await page
      .locator('tr')
      .filter({ hasText: 'M101' })
      .getByText('维护净重')
      .click()
    await dialog.locator('[name=weight]').fill('19.75')
    await dialog.locator('[name=note]').fill('核实净重')
    await submit()
    const updated = await (
      await page.request.get(base + '/api/v1/state')
    ).json()
    assert.equal(updated.materials.find((m) => m.code === 'M101').kg, 19.75)
    assert.equal(
      updated.products.find((p) => p.code === 'CP101').rules.caseKg,
      2.25,
    )
    const wip = updated.products.find(p=>p.code==='BAKE101').rules
    assert.deepEqual([wip.wipMaterial,wip.unitsPerCase,wip.caseKg],['S101',2,4])
    console.log('Excel import round trip passed')
    const desk = await browser.newPage({
      viewport: { width: 1366, height: 900 },
    })
    desk.setDefaultTimeout(7000)
    desk.on('pageerror', (e) => errors.push(e.message))
    await desk.goto(base + '/#config')
    const click = async (name) =>
      desk.getByRole('button', { name, exact: true }).click()
    const form = desk.locator('.dialog')
    const submitAdmin = async () => {
      await form.getByLabel('操作原因').fill('浏览器验证')
      await click('确认')
    }
    await desk.locator('nav').getByText('标签打印').click()
    const task = desk
      .locator('tr')
      .filter({ hasText: 'B-5' })
      .filter({ hasText: '待打印' })
      .first()
    await task.getByText('预览打印').click()
    await desk.evaluate(() => {
      window.print = () => {
        document.body.dataset.printed = 'yes'
      }
    })
    await click('打印标签')
    await desk.locator('body[data-printed=yes]').waitFor()
    await form.locator('.plain').click()
    await task.getByText('改派打印').click()
    await form.locator('[name=note]').fill('核实旧机未出标')
    await form.locator('.primary').click()
    await form.waitFor({ state: 'hidden' })
    await task.getByText('包装区 01').waitFor()
    await desk.locator('nav').getByText('产线配置').click()
    await click('班次设置')
    await desk.getByLabel('生效生产日').fill('2091-01-01')
    await desk.getByLabel('生效生产日').blur()
    await desk.getByLabel('白班开始').fill('07:30')
    await desk.getByLabel('夜班开始').fill('19:30')
    await desk.getByLabel('调整原因').fill('测试班次变更')
    await click('新增排班')
    await desk.getByText('2091-01-01', { exact: true }).waitFor()
    await desk.screenshot({ path: '.local/v08-schedule.png' })
    await click('人员账号')
    await click('新增账号')
    await form.getByLabel('登录账号').fill('scan.test')
    await form.getByLabel('姓名').fill('测试操作员')
    const pass = crypto.randomUUID()
    await form.getByLabel('初始密码').fill(pass)
    await submitAdmin()
    await desk.getByText('scan.test', { exact: true }).waitFor()
    await click('打印机')
    await click('登记打印机')
    await form.getByLabel('设备名称').fill('包装区 03')
    await form.getByLabel('使用范围').selectOption('6')
    await submitAdmin()
    await desk.getByText('包装区 03', { exact: true }).waitFor()
    const printerRow = desk.getByRole('row').filter({ hasText: '包装区 03' })
    await printerRow.getByText('试打核验').click()
    const response = desk.waitForResponse((r) =>
      r.url().endsWith('actions/trialStart'),
    )
    await click('生成试打标签')
    const { token } = (await (await response).json()).data
    await desk.locator('.trial img').waitFor()
    await desk.screenshot({ path: '.local/v08-trial.png' })
    await click('打印测试标签')
    await desk.pdf({ path: '.local/v08-trial.pdf' })
    await form.getByLabel('回扫纸面二维码').fill(token)
    await click('登记试打结果')
    await printerRow.getByText(/通过/).waitFor()
    await click('工位设备')
    await desk.getByLabel('设备所属产线').selectOption('6')
    const deviceRow = desk.getByRole('row').filter({ hasText: 'D01' })
    await deviceRow.getByRole('button', { name: '故障停用' }).click()
    await submitAdmin()
    await deviceRow.getByRole('button', { name: '恢复设备' }).click()
    await submitAdmin()
    await deviceRow.getByText('正常', { exact: true }).waitFor()
    console.log(
      'Browser passed: schedule, simulated printer trial and fault recovery',
    )
    await desk
      .getByRole('row')
      .filter({ hasText: 'D01' })
      .getByText('生成配对码')
      .click()
    await submitAdmin()
    const code = await form.locator('output').innerText()
    await click('完成')
    await click('绑定本机')
    await form.getByLabel('一次性配对码').fill(code)
    await click('确认')
    await desk.getByText('本机已绑定').waitFor()
    await desk.screenshot({ path: '.local/v04-binding.png' })
    await desk.locator('.user').click()
    await click('退出')
    await desk.getByPlaceholder('账号', { exact: true }).fill('scan.test')
    await desk.getByPlaceholder('密码', { exact: true }).fill(pass)
    await click('登录工作台')
    await desk.locator('.user').getByText('测试操作员').waitFor()
    assert.equal(await desk.getByText('人员账号').count(), 0)
    await click('工位设备')
    await desk.getByLabel('设备所属产线').selectOption('6')
    await desk.getByText('本机已绑定').waitFor()
    await desk.setViewportSize({ width: 390, height: 844 })
    await desk.screenshot({ path: '.local/v04-device-mobile.png' })
    await desk.close()
    await page.locator('.user').click()
    page.once('dialog', (d) => d.accept())
    await page.getByRole('button', { name: '退出', exact: true }).click()
    await page.getByPlaceholder('账号', { exact: true }).fill('scan.test')
    await page.getByPlaceholder('密码', { exact: true }).fill(pass)
    await page.getByRole('button', { name: '登录工作台' }).click()
    await page.locator('.warning').filter({ hasText: '1 笔本地记录' }).waitFor()
    await page.locator('.pending-list summary').click()
    await page
      .locator('.pending-list')
      .getByText(/admin.*L-RM01/)
      .waitFor()
    assert.equal(await page.getByText('清理已核账记录').count(), 0)
    console.log(
      'Pending scans retained under original operator after sign-out and user switch',
    )
    console.log(
      'Browser passed: account, printer, pairing, user login and persistent device',
    )
    console.log(
      'Offline scan, exhausted quota, reload, reconnect, settlement, XLSX round trip passed',
    )
  }
  assert.equal(errors.length, 0)
  console.log('Browser passed: 12 pages, trace, mobile scan view')
} finally {
  await browser.close()
}
