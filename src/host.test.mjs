import {test} from 'node:test';
import assert from 'node:assert/strict';
import {spawn} from 'node:child_process';
import {readFile} from 'node:fs/promises';
import {createInterface} from 'node:readline';

const owner = '00000000-0000-4000-8000-000000000001';
const headers = {'X-MS-CLIENT-PRINCIPAL-ID':owner, 'X-MS-CLIENT-PRINCIPAL-IDP':'aad'};
async function launch(t, site, allowed, local = false) {
  const child = spawn('dotnet', ['artifacts/host/Alfred.Draft.dll',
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
