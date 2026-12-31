import { readFile, writeFile, mkdir, rename } from 'node:fs/promises';
import { join } from 'node:path';
import { gzipSync, gunzipSync } from 'node:zlib';
import assert from 'node:assert/strict';
import { parseResponse } from './source.mjs';
import { normalize, forViewer } from './normalize.mjs';
import { createDatabase } from './database.mjs';
import { renderViewer } from './viewer.mjs';

const [, , patch, date, replay] = process.argv;
assert.match(patch ?? '', /^\d{1,3}\.\d{1,3}$/);
assert.match(date ?? '', /^20\d{6}$/);
assert(replay === undefined || replay === '--replay');
const dir = join('data','tencent',patch,date);
const cache = join('.qa','t101',patch,date);
const sourceFile = 'snapshot.json.gz';

// Keep original decimal strings, date, public source URL and fetch time.
// Omit duplicate transport fields and unrelated text/assets in the static tables.
async function fromCache() {
  const responses = {};
  async function include(key) {
    const entry = JSON.parse(await readFile(join(cache,key+'.json'),'utf8'));
    const body = entry.body;
    if (key === 'champions') {
      entry.body = {version:body.version,fileTime:body.fileTime,
        hero:body.hero.map(({heroId,name,title,alias})=>({heroId,name,title,alias}))};
    } else if (key === 'kiwi') {
      entry.body = body.map(({augmentID,name_cn,name_en,level,isPBE,mode})=>({augmentID,name_cn,name_en,level,isPBE,mode}));
    } else {
      entry.body = {code:body.code,result:body.result,data:{
        result:body.data.result ?? Object.values(body.data._fieldValues)[0]
      }};
    }
    responses[key] = entry;
  }
  for (const key of ['heroes','augments','kiwi','champions']) await include(key);
  for (const {id} of parseResponse('heroes', responses.heroes.body, date).rows) {
    await include('pairs-'+id);
    await include('overview-'+id);
  }
  return {patch,date,responses};
}
const archive = replay ? await readFile(join(dir,sourceFile)) :
  gzipSync(Buffer.from(JSON.stringify(await fromCache())), {level:9});
const input = JSON.parse(gunzipSync(archive));
assert.equal(input.patch, patch);
assert.equal(input.date, date);
const db = normalize(input);
const html = renderViewer(forViewer(db));
await mkdir(dir,{recursive:true});
const tmp = name => join(dir,name+'.'+process.pid+'.tmp');
createDatabase(tmp('HexAram.sqlite'),db);
await writeFile(tmp('查询.html'),html);
if (!replay) await writeFile(tmp(sourceFile),archive);
for (const name of ['HexAram.sqlite','查询.html',...(!replay?[sourceFile]:[])]) {
  await rename(tmp(name),join(dir,name));
}
console.log(dir, db.heroes.length, '位英雄', db.augments.length, '枚常规符文',
  db.pairs.length, '组统计', db.extras.length, '组独立存放');
