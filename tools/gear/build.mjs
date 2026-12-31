import { createHash } from 'node:crypto';
import assert from 'node:assert/strict';
import { readFile, writeFile } from 'node:fs/promises';
import { join } from 'node:path';
import { composeGear } from './rules.mjs';

const commit = 'ef107b89301f58eeabf0082c5284adfb6ffdce31';
const root = 'https://raw.githubusercontent.com/czgreat/aramhex-data/' + commit + '/';
const sourceDir = process.argv[2];

async function read(path) {
  if (sourceDir) return readFile(join(sourceDir, path));
  const response = await fetch(root + path, { signal: AbortSignal.timeout(45000) });
  if (!response.ok) throw Error(path + ': HTTP ' + response.status);
  return Buffer.from(await response.arrayBuffer());
}

const manifest = JSON.parse(await read('latest.json'));
assert.equal(manifest.seq, 29);
assert.equal(manifest.path, 'patches/16.24/normal');
const names = ['heroes','core_builds','item_metadata','hero_item_holdings','hero_item_recommendations'];
const tables = Object.fromEntries(await Promise.all(names.map(async name => {
  const file = name + '.json';
  const bytes = await read(manifest.path + '/' + file);
  const { size, sha256 } = manifest.files[file];
  assert.equal(bytes.byteLength, size, file + ' size');
  assert.equal(createHash('sha256').update(bytes).digest('hex'), sha256, file + ' checksum');
  return [name, JSON.parse(bytes)];
})));

const output = composeGear(tables);
assert.equal(Object.keys(output.heroes).length, 173);
for (const [id, row] of Object.entries(output.heroes)) {
  const data = tables.item_metadata;
  assert.ok(row.starter.reduce((s,i) => s + data[i].total, 0) <= 1400);
  for (const item of [...row.full.slice(0,5), ...row.options]) {
    assert.equal(data[item].category, 'complete_equipment');
    assert.ok(tables.hero_item_recommendations[id][item].games >= 3000);
  }
  for (const item of row.boots) assert.ok(data[item].types.includes('Boots') && item !== 1001);
}
await writeFile(new URL('../../data/gear.json', import.meta.url), JSON.stringify(output) + '\n');
console.log('Wrote %d heroes, %d items', Object.keys(output.heroes).length, Object.keys(output.items).length);
