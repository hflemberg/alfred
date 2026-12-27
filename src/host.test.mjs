import {test, before} from 'node:test';
import assert from 'node:assert/strict';
import {spawn, execFile} from 'node:child_process';
import {promisify} from 'node:util';
import {readdir, readFile} from 'node:fs/promises';
import {dirname, join} from 'node:path';
import {createInterface} from 'node:readline';

const owner = '00000000-0000-4000-8000-000000000001';
const headers = {'X-MS-CLIENT-PRINCIPAL-ID':owner, 'X-MS-CLIENT-PRINCIPAL-IDP':'aad'};
const dll = process.env.ALFRED_TEST_DLL || 'artifacts/host/Alfred.Draft.dll';
// Alfred only runs with a database: a LocalDB of this test's own, holding no data.
const database = String.raw`Server=(localdb)\MSSQLLocalDB;Database=AlfredHostTest;Integrated Security=true`;
before(() => promisify(execFile)('dotnet', [dll, '--migrate', 'true'],
  {env:{...process.env, Alfred__Database:database, ALFRED_SQL_TOKEN:''}}));

async function launch(t, site, allowed, local = false) {
  const child = spawn('dotnet', [dll, '--local-draft', String(local), '--urls', 'http://127.0.0.1:0'], {
    // No local provider keys, so a test run never reaches the bank or Drive.
    // Nothing is encrypted in these tests, so the Key Vault address App Service requires is never called.
    env:{...process.env, WEBSITE_SITE_NAME:site, ALFRED_OWNER_ID:allowed, LOCALAPPDATA:'artifacts/no-local-keys',
      // A test run must not reach clever.dk.
      Alfred__Database:database, ChargePoints__Refresh:'false',
      Alfred__DataProtectionKey:site ? 'https://synthetic.vault.azure.net/keys/unused' : ''},
    stdio:['ignore','pipe','inherit']
  });
  t.after(() => child.kill());
  for await (const line of createInterface({input:child.stdout})) {
    const url = line.match(/Now listening on: (http:\/\/127\.0\.0\.1:\d+)/);
    if (url) return url[1];
  }
  throw Error('Draft failed to start');
}

test('loopback serves one app with its own style sheet and script', async t => {
  const url = await launch(t, '', '', true);
  const response = await fetch(url);
  assert.equal(response.status, 200);
  assert.equal(response.headers.get('cache-control'),'no-store');
  assert.match(response.headers.get('content-security-policy'), /script-src 'self'; style-src 'self'/);
  const page = await response.text();
  for (const path of ['/kalender','/konti','/traening','/bil','/kvitteringer','/indstillinger']) assert.ok(page.includes(`href="${path}"`), path);
  assert.ok(page.includes('Godmorgen, Hildur') && !page.includes('Alex') && !page.includes('<style'));
  for (const [path, type] of [['/app.css','text/css'],['/app.js','text/javascript']]) {
    assert.match((await fetch(url+path)).headers.get('content-type'), new RegExp(type));
  }
  assert.equal((await fetch(url+'/health')).status, 200);
  assert.equal((await fetch(url+'/Alfred.Draft.dll')).status, 404);
});

test('outside App Service headers alone never enable the site', async t => {
  const url = await launch(t, '', owner);
  assert.equal((await fetch(url,{headers})).status,403);
});

test('the whole app is private and every write proves its origin', async t => {
  const url = await launch(t, '', '', true);
  // Forms must send their Origin, while the callback code never becomes a referrer.
  for (const [path, policy] of [['/','strict-origin'],['/konti/1?page=2','strict-origin'],['/kvitteringer','strict-origin'],
    ['/live/bank/callback?code=synthetic','no-referrer']]) {
    assert.equal((await fetch(url+path)).headers.get('referrer-policy'),policy,path);
  }
  for (const path of ['/konti/connect','/konti/grupper','/kvitteringer/import','/kvitteringer/1/analyze']) {
    for (const origin of ['https://other.invalid','null']) {
      assert.equal((await fetch(url+path,{method:'POST',headers:{Origin:origin}})).status,403,path+' '+origin);
    }
  }
  const moved = await fetch(url+'/live/receipts',{redirect:'manual'});
  assert.equal(moved.headers.get('location'),'/kvitteringer');
  const cloud = await launch(t,'demo',owner);
  for(const path of ['/','/konti','/kvitteringer','/app.js','/live/bank/callback']){
    assert.equal((await fetch(cloud+path)).status,403,path);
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

test('the app does not start without a database', async () => {
  const child = spawn('dotnet', [dll, '--local-draft', 'true', '--urls', 'http://127.0.0.1:0'],
    {env:{...process.env, WEBSITE_SITE_NAME:'', Alfred__Database:'', ChargePoints__Refresh:'false', LOCALAPPDATA:'artifacts/no-local-keys'},
      stdio:['ignore','pipe','pipe']});
  let output = '';
  for (const stream of [child.stdout, child.stderr]) stream.on('data', data => output += data);
  assert.notEqual(await new Promise(done => child.on('close', done)), 0);
  assert.match(output, /Alfred:Database is required/);
  assert.ok(!output.includes('Now listening'));
});

// The local app signs nobody in, so it must be impossible to run it where others can reach it.
test('the local app with synthetic data refuses to start in App Service', async () => {
  const child = spawn('dotnet', [process.env.ALFRED_LOCAL_DLL || 'artifacts/local/Alfred.Local.dll'],
    {env:{...process.env, WEBSITE_SITE_NAME:'demo'}, stdio:'ignore'});
  assert.equal(await new Promise(done => child.on('exit', done)), 1);
});

test('the deployed artifact carries neither the local app nor its stand-ins', async () => {
  const folder = dirname(process.env.ALFRED_TEST_DLL || 'artifacts/host/Alfred.Draft.dll');
  const files = await readdir(folder);
  assert.ok(files.includes('Alfred.Draft.dll'));
  assert.deepEqual(files.filter(name => name.startsWith('Alfred.Local')), []);
  const app = await readFile(join(folder,'Alfred.Draft.dll'));
  for (const name of ['FakeDrive','FakeAnalyzer','FakeBank']) assert.equal(app.includes(name), false, name);
});

test('App Service ignores the local sign-in', async t => {
  const url = await launch(t,'demo',owner,true);
  assert.equal((await fetch(url)).status,403);
});
