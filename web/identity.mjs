// Only invoked by scripts/identity.sh against a fresh loopback database.
import { chromium } from './browser.mjs'
import assert from 'node:assert/strict'
import { readFileSync } from 'node:fs'
import { createServer } from 'node:https'
import { createHmac, createHash, generateKeyPairSync, sign, randomUUID } from 'node:crypto'
import { execFileSync } from 'node:child_process'

const dir = process.env.IDENTITY_LAB
const site = 'https://127.0.0.1:5941', remote = 'https://127.0.0.1:5942'
const issuer = 'https://127.0.0.1:5943'
assert.equal(process.env.MES_OIDC_AUTHORITY,issuer)
assert.equal(process.env.PGPORT,'55448')
const sql = s => execFileSync('psql',['-XAtqw','-v','ON_ERROR_STOP=1','-c',s],{encoding:'utf8'}).trim()
const file = name => readFileSync(dir+'/'+name,'utf8')
const { privateKey, publicKey } = generateKeyPairSync('rsa',{modulusLength:2048})
const b64 = obj => Buffer.from(JSON.stringify(obj)).toString('base64url')
let subject='not-linked', issued=0
const codes=new Map()
const idp=createServer({key:file('tls.key'),cert:file('tls.crt')},async(req,res)=>{
  const url=new URL(req.url,issuer)
  const json=data=>{res.setHeader('Content-Type','application/json');res.end(JSON.stringify(data))}
  if(url.pathname==='/.well-known/openid-configuration')return json({
    issuer,jwks_uri:issuer+'/keys',authorization_endpoint:issuer+'/authorize',token_endpoint:issuer+'/token',
    response_types_supported:['code'],subject_types_supported:['public'],id_token_signing_alg_values_supported:['RS256'],
    code_challenge_methods_supported:['S256']
  })
  if(url.pathname==='/keys')return json({keys:[{...publicKey.export({format:'jwk'}),use:'sig',alg:'RS256',kid:'fixture'}]})
  if(url.pathname==='/authorize'){
    const p=url.searchParams
    assert.equal(p.get('redirect_uri'),site+'/auth/company/callback')
    assert.equal(p.get('code_challenge_method'),'S256')
    const code=randomUUID()
    codes.set(code,p)
    res.writeHead(302,{location:p.get('redirect_uri')+'?'+new URLSearchParams({state:p.get('state'),code})})
    return res.end()
  }
  if(url.pathname==='/token'){
    let data=''
    for await(const part of req)data+=part
    const params=new URLSearchParams(data)
    const p=codes.get(params.get('code'))
    assert(p)
    codes.delete(params.get('code'))
    assert.equal(createHash('sha256').update(params.get('code_verifier')).digest('base64url'),p.get('code_challenge'))
    assert(params.get('client_secret')===file('secret').trim())
    const now=Math.floor(Date.now()/1000)
    const input=b64({alg:'RS256',kid:'fixture',typ:'JWT'})+'.'+b64({
      iss:issuer,aud:'lab',sub:subject,role:'admin',iat:now,exp:now+120,nonce:p.get('nonce')
    })
    issued++
    return json({token_type:'Bearer',access_token:randomUUID(),expires_in:120,
      id_token:input+'.'+sign('RSA-SHA256',Buffer.from(input),privateKey).toString('base64url')})
  }
  res.writeHead(404);res.end()
})
const client=(origin=site)=>{
  let cookie=''
  return async(path,body,status=200)=>{
    const res=await fetch(origin+'/api/v1/'+path,{method:body?'POST':'GET',
      headers:{'Content-Type':'application/json','X-Mes':'1',Cookie:cookie},
      body:body?JSON.stringify(body):undefined})
    const text=await res.text()
    assert.equal(res.status,status,path+' '+res.status+' '+(res.ok?'':text.slice(0,145)))
    for(const header of res.headers.getSetCookie())
      if(header.startsWith('__Host-hegu-site=')||header.startsWith('__Host-hegu-remote='))cookie=header.split(';')[0]
    return text?JSON.parse(text):{}
  }
}
// Independent authenticator for the randomly provisioned test factor.
function otp(secret,delta=0){
  const bits=[...secret].map(letter=>'ABCDEFGHIJKLMNOPQRSTUVWXYZ234567'.indexOf(letter).toString(2).padStart(5,'0')).join('')
  const key=Buffer.from(bits.match(/.{8}/g).map(n=>parseInt(n,2)))
  const step=Buffer.alloc(8)
  step.writeBigUInt64BE(BigInt(Math.floor(Date.now()/30000)+delta))
  const bytes=createHmac('sha1',key).update(step).digest()
  return String((bytes.readUInt32BE(bytes[19]&15)&0x7fffffff)%1000000).padStart(6,'0')
}
const admin={login:'admin',password:process.env.MES_PASS_ADMIN}
const viewer={login:'viewer',password:process.env.MES_PASS_VIEWER}
const a=client(), old=client(), outside=client(remote), v=client()
const qc=client()
await qc('login',{login:'qc',password:process.env.MES_PASS_QC})
assert.equal((await qc('session')).user,'qc')
await a('login',admin)
await old('login',admin)
await outside('login',viewer)
await v('login',viewer)
await client()('identity',undefined,401)
await v('identity',{mode:'policy'},403)
await outside('identity',{mode:'begin',password:viewer.password},403)
const policy={mode:'policy',admin:true,remote:true,idle:12,revision:1,note:'test policy'}
await a('identity',policy,403)
const setup=await a('identity',{mode:'begin',password:admin.password})
assert(!sql('select pending_key from identity_factors').includes(setup.secret))
await old('identity',{mode:'confirm',code:otp(setup.secret)},409)
await a('identity',{mode:'confirm',code:otp(setup.secret,-1)})
assert(!(await old('session')).user)
await a('identity',policy)
await a('identity',policy,409)
assert(!(await outside('session')).user)
await outside('login',viewer,403)
await client()('login',admin,401)
await a('identity',{mode:'disable'},409)
const code=otp(setup.secret)
const race=await Promise.all([1,2].map(()=>fetch(site+'/api/v1/login',{method:'POST',
  headers:{'X-Mes':'1','Content-Type':'application/json'},body:JSON.stringify({...admin,code})})))
assert.deepEqual(race.map(r=>r.status).sort(),[200,401])
assert.equal(sql("select count(*) from access_sessions where login='admin' and ended is null"),'2')
const own=await a('identity')
assert(Array.isArray(own.sessions))
assert(!JSON.stringify(own).includes(setup.secret))
const other=own.sessions.find(s=>!s.current_session)
await v('identity',{mode:'revoke',id:other.id},409)
await a('identity',{mode:'revoke',id:other.id})
sql("update access_sessions set step_until=null where login='admin'")
await a('security',{},428)
await a('identity',{...policy,revision:2},428)
await a('identity',{mode:'verify',code:otp(setup.secret,1)})
await a('identity',{...policy,revision:2})
sql("update access_sessions set seen=now()-interval '13 minutes' where login='viewer'")
assert(!(await v('session')).user)
assert.equal(sql("select count(*) from identity_active_sessions where login='viewer'"),'0')
await a('identity',{...policy,idle:0,revision:3})
assert(!(await v('session')).user)
await a('identity',{...policy,revision:4})
await a('accounts',{login:'newadmin',fullName:'New admin',enabled:true,roleKey:'admin',note:'no factor'},409)
console.log('Voluntary enrollment, policy enforcement, session expiry, step-up, revocation and concurrent OTP replay passed')

await new Promise(resolve=>idp.listen(5943,'127.0.0.1',resolve))
let b
try {
  b=await chromium.launch({executablePath:process.env.CHROME||'/Applications/Google Chrome.app/Contents/MacOS/Google Chrome'})
  const p=await b.newPage({ignoreHTTPSErrors:true,viewport:{width:390,height:844}})
  p.setDefaultTimeout(12000)
  await p.goto(site)
  await p.getByText('企业单点登录').click()
  await p.waitForURL(site+'/?auth=failed')
  assert.equal(issued,1)
  assert.equal(sql("select count(*) from access_log where outcome='企业身份验证失败'"),'1')
  subject='subject-68'
  await p.getByText('企业单点登录').click()
  await p.getByText('企业身份已确认，请完成本地登录。').waitFor()
  const ticket=(await p.context().cookies()).find(c=>c.name.startsWith('__Host-hegu-login-'))
  assert(ticket?.httpOnly && ticket.secure)
  await p.getByRole('button',{name:'登录工作台'}).click()
  await p.locator('button.user').waitFor()
  const session=await (await p.request.get(site+'/api/v1/session')).json()
  assert.equal(session.roleKey,'viewer')
  assert.equal(session.user,'viewer')
  const replay=await fetch(site+'/api/v1/login',{method:'POST',headers:{'X-Mes':'1','Content-Type':'application/json',
    Cookie:ticket.name+'='+ticket.value},body:JSON.stringify({login:'company',sso:true})})
  assert.equal(replay.status,401)
  await p.locator('button.user').click()
  await p.getByRole('button',{name:'账号安全'}).click()
  const box=p.getByRole('dialog',{name:'账号安全'})
  await box.getByLabel('当前账号密码').fill(viewer.password)
  await box.getByRole('button',{name:'开始绑定'}).click()
  await box.getByAltText('验证器绑定二维码').waitFor()
  const secret=await box.locator('code').textContent()
  await box.getByLabel('动态验证码').fill(otp(secret,-1))
  await box.getByRole('button',{name:'确认绑定'}).click()
  await box.getByText('验证器绑定成功').waitFor()
  await box.getByRole('button',{name:'登录设备'}).click()
  await box.getByText('当前设备').waitFor()
  assert(await box.evaluate(el=>el.scrollWidth<=el.clientWidth+1))
  await outside('login',{...viewer,code:otp(secret)})
  await outside('identity',{mode:'disable'},403)
  const fresh=await b.newPage({ignoreHTTPSErrors:true})
  fresh.setDefaultTimeout(12000)
  await fresh.goto(site)
  await fresh.getByText('企业单点登录').click()
  await fresh.getByText('企业身份已确认，请完成本地登录。').waitFor()
  const missing=await fresh.request.post(site+'/api/v1/login',{headers:{'X-Mes':'1'},data:{login:'company',sso:true}})
  assert.equal(missing.status(),401)
  assert(!(await (await fresh.request.get(site+'/api/v1/session')).json()).user)
  const attempts=Number(sql('select attempts from access_policy'))
  for(let i=1;i<attempts;i++)await outside('login',{...viewer,code:'00000x'},401)
  assert.equal(sql("select retry_after>now() from identity_factors where login='viewer'"),'t')
  await outside('login',{...viewer,code:otp(secret,1)},401)
  await a('identity',{mode:'reset',login:'viewer',note:'test device lost'})
  assert(!(await outside('session')).user)
  // A second administrator blocks activation until enrolled. Exercise the real 428 dialog.
  await a('identity',{...policy,revision:5,admin:false})
  const otherAdmin={login:'shiftadmin',password:'Ex1!'+randomUUID()}
  await a('accounts',{...otherAdmin,fullName:'Backup admin',enabled:true,roleKey:'admin',note:'recovery test'})
  await a('identity',{...policy,revision:6},409)
  const backup=await b.newPage({ignoreHTTPSErrors:true})
  backup.setDefaultTimeout(12000)
  await backup.goto(site)
  await backup.getByLabel('账号',{exact:true}).fill(otherAdmin.login)
  await backup.getByLabel('密码',{exact:true}).fill(otherAdmin.password)
  await backup.getByRole('button',{name:'登录工作台'}).click()
  await backup.locator('button.user').click()
  await backup.getByRole('button',{name:'账号安全'}).click()
  const dialog=backup.getByRole('dialog',{name:'账号安全'})
  await dialog.getByLabel('当前账号密码').fill(otherAdmin.password)
  await dialog.getByRole('button',{name:'开始绑定'}).click()
  const backupSecret=await dialog.locator('code').textContent()
  await dialog.getByLabel('动态验证码').fill(otp(backupSecret,-1))
  await dialog.getByRole('button',{name:'确认绑定'}).click()
  await dialog.getByText('验证器绑定成功').waitFor()
  sql("update access_sessions set step_until=null where login='shiftadmin'")
  await dialog.getByRole('button',{name:'认证策略'}).click()
  await dialog.getByLabel('管理员强制验证').check()
  await dialog.getByLabel('变更原因').fill('All admins enrolled')
  await dialog.getByRole('button',{name:'保存策略'}).click()
  const prompt=backup.getByRole('dialog',{name:'敏感操作验证'})
  await prompt.getByLabel('验证身份动态码').fill(otp(backupSecret))
  assert.equal(sql("select revision from identity_policy"),'6')
  await prompt.getByRole('button',{name:'确认操作'}).click()
  await dialog.getByText('认证策略已保存').waitFor()
  assert.equal(sql("select revision from identity_policy where admin_required and remote_required"),'7')
  await a('identity',{mode:'reset',login:otherAdmin.login,note:'blocked while mandatory'},409)
  console.log('Administrator rollout protection and browser step-up with exactly one policy change passed')
  assert(!file('app.log').includes(setup.secret) && !file('app.log').includes(secret))
  assert(!sql("select string_agg(outcome,' ') from access_log").includes(setup.secret))
  console.log('OIDC + PKCE, unlinked subject, one-time ticket, local role, 390px enrollment, remote login and reset passed')
  execFileSync('bash',['tests/continuity.sh'],{stdio:'inherit'})
  const dr=(await a('operations')).recovery
  assert.equal(dr.enabled,true)
  assert.equal(dr.snapshot.history[0].ok,true)
  assert.equal(dr.drill.history[0].ok,false)
  assert.equal(dr.drill.last.ok,true)
  assert(dr.issues.includes('最近一次恢复演练失败'))
  assert(!JSON.stringify(dr).includes(dir))
  await a('operations/alerts/scan',{})
  assert.equal(sql("select count(*) from ops_alerts where code='dr-health' and active"),'1')
  await qc('operations',undefined,403)
  await backup.keyboard.press('Escape')
  await backup.goto(site+'/#config')
  await backup.getByRole('button',{name:'运行状态',exact:true}).click()
  const panel=backup.getByRole('region',{name:'容灾与业务连续性'})
  await panel.getByText('最近一次恢复演练失败',{exact:true}).waitFor()
  await panel.locator('summary').last().click()
  await panel.getByText(/异地回读/).first().waitFor()
  await panel.screenshot({path:dir+'/recovery.png'})
  console.log('Recovery evidence, admin policy, failed drill escalation and dashboard passed')
} finally {
  if(b)await b.close()
  idp.close()
}
