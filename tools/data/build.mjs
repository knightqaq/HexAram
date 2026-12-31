// Rebuild the bundled, non-commercial snapshot. Requires Node.js 20+.
import assert from 'node:assert/strict';
import { createHash } from 'node:crypto';
import { mkdir, readFile, writeFile } from 'node:fs/promises';
import { join } from 'node:path';

const revision = 'ef107b89301f58eeabf0082c5284adfb6ffdce31';
const source = 'https://raw.githubusercontent.com/czgreat/aramhex-data/' + revision + '/';
const out = new URL('../../data/', import.meta.url);
const checkout = process.argv[2];

async function read(path) {
  if (checkout) return readFile(join(checkout, path));
  const response = await fetch(source + path, { signal: AbortSignal.timeout(45000) });
  if (!response.ok) throw new Error(path + ' HTTP ' + response.status);
  return Buffer.from(await response.arrayBuffer());
}

const manifest = JSON.parse(await read('latest.json'));
assert.equal(manifest.path, 'patches/16.24/normal');
assert.equal(manifest.seq, 29);
async function table(name) {
  const file = name + '.json';
  const raw = await read(manifest.path + '/' + file);
  const desc = manifest.files[file];
  assert.equal(raw.length, desc.size, file + ' size');
  assert.equal(createHash('sha256').update(raw).digest('hex'), desc.sha256, file + ' checksum');
  return JSON.parse(raw);
}

const [meta, champs, cards, pairs, routes, items, special] = await Promise.all([
  'meta', 'heroes', 'augments', 'hero_augments', 'core_builds', 'item_metadata', 'hero_augment_items'
].map(table));
const license = await read('LICENSE');
assert.equal(meta.license, 'CC BY-NC 4.0');
assert.ok(license.toString().startsWith('Attribution-NonCommercial 4.0 International'));
assert.equal(meta.matches.valid, manifest.matches);
assert.equal(meta.snapshot_at, manifest.snapshot_at);

function counts({ games, wins }, max = manifest.matches) {
  assert.ok(Number.isSafeInteger(games) && games > 0 && games <= max);
  assert.ok(Number.isSafeInteger(wins) && wins >= 0 && wins <= games);
  return [games, wins];
}

const augments = Object.entries(cards).map(([id, { name, rarity }]) => {
  assert.ok(name && ['silver', 'gold', 'prismatic'].includes(rarity));
  return { id: Number(id), name, rarity };
});
const heroes = Object.entries(champs).map(([id, row]) => {
  const [games, wins] = counts(row);
  const stats = {};
  for (const [aid, pair] of Object.entries(pairs[id])) {
    assert.ok(cards[aid], 'Unknown augment ' + aid);
    stats[aid] = counts(pair, games);
  }
  const builds = routes[id].map(route => {
    assert.equal(route.items.length, 3);
    return route.items.map(itemId => {
      assert.ok(items[itemId]?.name, 'Unknown item ' + itemId);
      return items[itemId].name;
    });
  });
  // Only Weapon of Destiny has per-augment first-item statistics in this snapshot.
  const destiny = special[id]['3081'].items.map(item => {
    counts(item, games);
    assert.equal(items[item.item].name, item.name);
    return { name: item.name, games: item.games, wins: item.wins };
  });
  return { id: Number(id), name: row.name, title: row.title, games, wins, builds, stats, destiny };
});

assert.equal(heroes.length, 173);
assert.equal(augments.length, 238);
assert.equal(heroes.reduce((n, h) => n + h.games, 0), 10 * manifest.matches);
assert.equal(heroes.reduce((n, h) => n + h.wins, 0), 5 * manifest.matches);
assert.equal(heroes.flatMap(h => Object.keys(h.stats)).length, 25674);
assert.equal(heroes.flatMap(h => h.builds).length, 514);
assert.equal(heroes.flatMap(h => h.destiny).length, 379);
const brand = heroes.find(h => h.id === 63);
assert.deepEqual(brand.stats['1045'], [1412307, 778511]);
assert.deepEqual(brand.builds[0], ['黯炎火炬', '兰德里的折磨', '放血者的诅咒']);

const payload = {
  patch: meta.patch, through: meta.snapshot_at.slice(0, 10), matches: meta.matches.valid,
  heroes, augments,
};
await mkdir(out, { recursive: true });
await writeFile(new URL('LICENSE', out), license);
await writeFile(new URL('stats.json', out), JSON.stringify(payload) + '\n');
console.log('%s · %s · %d matches · %d heroes · %d augments', payload.patch, payload.through,
  payload.matches, heroes.length, augments.length);
