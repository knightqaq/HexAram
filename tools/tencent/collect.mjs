// Node 22.13+, no third-party dependencies. Run from the project root.
import assert from 'node:assert/strict';
import { mkdir, readFile, rename, writeFile } from 'node:fs/promises';
import { join } from 'node:path';
import { setTimeout as sleep } from 'node:timers/promises';
import { sourceUrl, parseResponse } from './source.mjs';

const patch = process.argv[2];
assert.match(patch ?? '', /^\d{1,3}\.\d{1,3}$/, '用法：node tools/tencent/collect.mjs 16.24');
const root = join('.qa', 't101', patch);
let directory;
let hits = 0, downloads = 0;

async function acquire(type, id, date) {
  const url = sourceUrl(patch, type, id);
  const file = type + (id ? '-' + id : '') + '.json';
  function validate(data) {
    if (type === 'champions') {
      assert.equal(data.version, patch, '英雄静态表已更新，不能拼接不同版本');
      assert(data.hero.length > 0);
      return data;
    }
    if (type === 'kiwi') {
      assert(Array.isArray(data) && data.length && data.every(a => a.augmentID && a.name_cn));
      return data;
    }
    return parseResponse(type, data, date, id);
  }
  if (date) {
    try {
      const cached = JSON.parse(await readFile(join(directory, file), 'utf8'));
      assert.equal(cached.url, url);
      const verified = validate(cached.body);
      hits++;
      return verified;
    } catch (err) {
      if (err.code !== 'ENOENT') console.warn(file + ' 缓存需重新获取：' + err.message);
    }
  }
  let lastError;
  for (let attempt = 0; attempt < 4; attempt++) {
    if (attempt) await sleep(1500 * 2 ** (attempt - 1));
    let body, result;
    try {
      const res = await fetch(url, {signal: AbortSignal.timeout(18000), redirect:'error'});
      if (!res.ok) {
        if (res.status === 429) await sleep(Math.max(15000, Number(res.headers.get('retry-after') || 0)*1000));
        throw new Error('HTTP ' + res.status);
      }
      body = await res.json();
      result = validate(body);
    } catch (err) {
      lastError = err;
      console.warn(file, '第' + (attempt+1) + '次', err.cause?.code || err.message);
      if (err.code === 'ERR_ASSERTION' || /HTTP 40[13]/.test(err.message)) break;
      continue;
    }
    if (!date) {
      directory = join(root, result.date);
      await mkdir(directory, {recursive:true});
    }
    const target = join(directory, file);
    const tmp = target + '.' + process.pid + '.part';
    await writeFile(tmp, JSON.stringify({url, fetchedAt:new Date().toISOString(), body}));
    await rename(tmp, target);
    downloads++;
    await sleep(350);
    return result;
  }
  throw lastError;
}

const {date, rows:heroes} = await acquire('heroes');
console.log(patch, date, heroes.length, '位英雄');
const {rows:augments} = await acquire('augments', null, date);
const champions = await acquire('champions', null, date);
const kiwi = await acquire('kiwi', null, date);
assert(heroes.every(h => champions.hero.some(c => c.heroId === h.id)));
assert(augments.every(a => a.id === '0' || kiwi.some(k => String(k.augmentID) === a.id)));
const jobs = ['pairs','overview'].flatMap(type => heroes.map(h => [type, Number(h.id)]));
const failed = [];
let next = 0, done = 0;
async function work() {
  while (next < jobs.length) {
    const [type, id] = jobs[next++];
    try {
      await acquire(type, id, date);
    } catch (err) {
      failed.push([type, id]);
      console.error(type, id, err.message);
      if (err.code === 'ERR_ASSERTION' || /HTTP 40[13]/.test(err.message) || failed.length >= 6) {
        next = jobs.length;
        return;
      }
    }
    if (++done % 25 === 0) console.log(done + '/' + jobs.length, '缓存', hits, '已下载', downloads);
  }
}
await Promise.all([work(),work()]);
if (failed.length) {
  console.error('未完成，保留已验证缓存。重跑同一命令续传。', failed);
  process.exitCode = 1;
} else console.log('已完成', directory, '缓存', hits, '已下载', downloads);
