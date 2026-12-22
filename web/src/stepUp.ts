// This dialog can be opened above an existing business form. Only a 428 before
// execution may resume the original request, never a transport or server failure.
let active = false
export function challenge():Promise<string> {
  if (active) return Promise.resolve('')
  active = true
  return new Promise(resolve=>{
    const panel = document.createElement('dialog')
    panel.className = 'card challenge68'
    panel.setAttribute('aria-label','敏感操作验证')
    const form = document.createElement('form')
    form.method='dialog'
    const heading = document.createElement('h3')
    heading.textContent='敏感操作验证'
    const hint = document.createElement('p')
    hint.textContent='请输入未使用的动态码。验证通过后，当前会话 5 分钟内可执行敏感操作。'
    const input = document.createElement('input')
    input.inputMode='numeric'
    input.setAttribute('aria-label','验证身份动态码')
    input.autocomplete='one-time-code'
    input.pattern='[0-9]{6}'
    input.maxLength=6
    input.required=true
    const submit = document.createElement('button')
    submit.className='primary'
    submit.value='confirm'
    submit.textContent='确认操作'
    const cancel = document.createElement('button')
    cancel.type='button'
    cancel.className='btn'
    cancel.textContent='取消'
    cancel.onclick=()=>panel.close()
    form.append(heading,hint,input,submit,cancel)
    panel.append(form)
    panel.onclose=()=>{
      active=false
      const value=panel.returnValue==='confirm' ? input.value : ''
      input.value=''
      panel.remove()
      resolve(value)
    }
    document.body.append(panel)
    panel.showModal()
    input.focus()
  })
}
