import { randomUUID } from 'node:crypto'
import assert from 'node:assert/strict'

// Test fixtures only. Use the real command gates, including a second account.
export async function reviewStop(api, act, login, ticket) {
  assert.ok(ticket)
  await login('admin')
  const [order] = (await api('freezes?ticket=' + ticket)).rows
  assert.equal(order.unsettled, 0)
  let revision = order.revision
  const note = '逐台核实停投并隔离，余量核对一致'
  for (const task of order.tasks)
    await api('freezes', {id:randomUUID(),ticket,revision:revision++,action:'sign',task:task.id,note})
  await api('freezes', {id:randomUUID(),ticket,revision:revision++,action:'request',note})
  await login('qc')
  await act('freeze',{lot:order.lot,value:false,ticket,revision,note:'独立复核通过'})
  await login('admin')
}
