import {test} from 'node:test';
import assert from 'node:assert/strict';
import {spawn} from 'node:child_process';
import {readFile} from 'node:fs/promises';
import {createInterface} from 'node:readline';

const owner = '00000000-0000-4000-8000-000000000001';
const headers = {'X-MS-CLIENT-PRINCIPAL-ID':owner, 'X-MS-CLIENT-PRINCIPAL-IDP':'aad'};
async function launch(t, site, allowed, local = false) {
  const child = spawn('dotnet', [process.env.ALFRED_TEST_DLL || 'artifacts/host/Alfred.Draft.dll',
    '--local-draft', String(local), '--urls', 'http://127.0.0.1:0'], {
    env:{...process.env, WEBSITE_SITE_NAME:site, ALFRED_OWNER_ID:allowed},
    stdio:['ignore','pipe','inherit']
  });
  t.after(() => child.kill());
  for await (const line of createInterface({input:child.stdout})) {
    const url = line.match(/Now listening on: (http:\/\/127\.0\.0\.1:\d+)/);
    if (url) return url[1];
  }
  throw Error('Draft failed to start');
}

test('loopback preview serves the reviewed design only', async t => {
  const url = await launch(t, '', '', true);
  const response = await fetch(url);
  assert.equal(response.status, 200);
  assert.deepEqual(Buffer.from(await response.arrayBuffer()), await readFile('design/index.html'));
  assert.equal((await fetch(url+'/health')).status, 200);
  assert.equal((await fetch(url+'/Alfred.Draft.dll')).status, 404);
});

test('outside App Service headers alone never enable the site', async t => {
  const url = await launch(t, '', owner);
  assert.equal((await fetch(url,{headers})).status,403);
});

test('live hub is private and independent from the synthetic demo', async t => {
  const url = await launch(t, '', '', true);
  const response = await fetch(url+'/live');
  assert.equal(response.status, 200);
  assert.equal(response.headers.get('cache-control'),'no-store');
  assert.equal(response.headers.get('referrer-policy'),'no-referrer');
  assert.match(response.headers.get('content-security-policy'), /frame-ancestors 'none'/);
  assert.match(await response.text(), /href="\/live\/receipts"/);
  // Forms must send their Origin from bank and receipt pages, while the callback code never becomes a referrer.
  for (const [path, policy] of [['/live/bank','strict-origin'],['/live/bank/accounts/1?page=2','strict-origin'],
    ['/live/receipts','strict-origin'],['/live/receipts/import','strict-origin'],['/live/receipts/1?from=list','strict-origin'],
    ['/live/bank/callback?code=synthetic','no-referrer']]) {
    assert.equal((await fetch(url+path)).headers.get('referrer-policy'),policy,path);
  }
  assert.equal((await fetch(url+'/live/bank',{method:'POST',headers:{Origin:'https://other.invalid'}})).status,403);
  for (const path of ['/live/receipts/import','/live/receipts/1/analyze']) {
    for (const origin of ['https://other.invalid','null']) {
      assert.equal((await fetch(url+path,{method:'POST',headers:{Origin:origin}})).status,403,path+' '+origin);
    }
  }
  const cloud = await launch(t,'demo',owner);
  for(const path of ['/live','/live/bank','/live/receipts']){
    assert.equal((await fetch(cloud+path)).status,403);
  }
});

test('missing Azure configuration fails closed even when local mode requested', async t => {
  const url = await launch(t,'demo','',true);
  assert.equal((await fetch(url,{headers})).status,403);
});

test('App Service trusts only the designated Entra identity', async t => {
  const url = await launch(t,'demo',owner,true);
  for (const supplied of [{}, {...headers,'X-MS-CLIENT-PRINCIPAL-IDP':'other'},
    {...headers,'X-MS-CLIENT-PRINCIPAL-ID':crypto.randomUUID()}]) {
    assert.equal((await fetch(url,{headers:supplied})).status,403);
  }
  assert.equal((await fetch(url+'/health')).status,403);
  assert.equal((await fetch(url,{headers})).status,200);
});
