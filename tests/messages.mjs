import assert from 'node:assert/strict';
import { randomUUID } from 'node:crypto';
const base = process.env.BASE;
assert.equal(base, 'http://127.0.0.1:5281');
let cookie = '',
  checks = 0;
async function api(path, body, expected = 200) {
  const res = await fetch(base + '/api/v1/' + path, {
    method: body ? 'POST' : 'GET',
    headers: {
      Cookie: cookie,
      'Content-Type': 'application/json',
      'X-Mes': '1',
    },
    body: JSON.stringify(body),
  });
  const text = await res.text();
  if (expected === 'race') return res.status;
  assert.equal(res.status, expected, path + ' ' + text.slice(0, 300));
  if (res.headers.has('set-cookie'))
    cookie = res.headers.get('set-cookie').split(';')[0];
  checks++;
  return text ? JSON.parse(text) : {};
}
const login = (login) => api('login', { login });
const path='messages', mark='messages/read';
await api(path,undefined,401);
await login('admin');
const stock='messages?category=stock';
const initial=await api(stock);
assert.ok(initial.matched>=2);
const [a,b]=initial.items;
const read={tokens:[a.token,b.token],seen:true};
await api(mark,{tokens:[],seen:true},422);
await api(mark,{tokens:[a.token,a.token],seen:true},422);
await api(mark,{tokens:[a.token,'f'.repeat(64)],seen:true},409);
assert.equal((await api(stock)).unread,initial.unread);
await api(mark,read);
await api(mark,read);
assert.equal((await api(stock)).unread,initial.unread-2);
assert.equal((await api(stock+'&filter=unread')).matched,initial.matched-2);
assert.ok((await api(stock+'&q='+encodeURIComponent(a.code))).items.find(x=>x.code===a.code).seen);
assert.equal((await api(path+'?filter=urgent')).matched,initial.urgent);
await api(path+'?filter=other',undefined,422);
await api(path+'?page=-1',undefined,422);
await api(path+'?category=other',undefined,422);
await api(mark,{tokens:['0'.repeat(64)],seen:true},409);
await login('viewer');
assert.equal((await api(stock)).items.find(x=>x.code===a.code).seen,false);
await login('admin');
assert.equal((await api(stock)).items.find(x=>x.code===a.code).seen,true);
await api(mark,{...read,seen:false});
assert.equal((await api(stock)).unread,initial.unread);
console.log('Inbox isolation, visibility, atomic receipts, filtering and validation passed',checks);
