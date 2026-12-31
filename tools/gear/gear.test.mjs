import { readFile } from 'node:fs/promises';
import assert from 'node:assert/strict';
import test from 'node:test';

const read = async file => JSON.parse(await readFile(new URL('../../data/' + file, import.meta.url), 'utf8'));
const { heroes, items, patch } = await read('gear.json');
const stats = await read('stats.json');
// Prices, purchase forms and CriticalStrike tags from the 16.24 item_metadata table.
// Keep this test independent of the build script and its ranking rules.
const starterPrices = {"1001":300,"1011":900,"1026":850,"1028":400,"1036":350,"1037":875,"1038":1300,"1042":250,"1043":700,"1052":400,"1058":1200,"3044":1100,"3051":1200,"3057":900,"3070":400,"3077":1200,"3086":1200,"3108":850,"3133":1050,"3134":1000,"3145":1100,"3147":1300,"3802":1200,"3803":1300,"4642":900};
const completed = new Set([2065,2501,2502,2503,2504,2510,2512,2517,2522,2523,2524,2525,2526,3003,3004,3031,3032,3033,3036,3039,3046,3050,3053,3065,3068,3071,3072,3073,3074,3075,3078,3083,3084,3085,3087,3089,3091,3094,3095,3100,3102,3107,3109,3110,3115,3116,3118,3119,3124,3135,3137,3139,3142,3143,3146,3152,3153,3156,3157,3161,3165,3179,3181,3190,3222,3302,3504,3508,3742,3748,3814,4004,4005,4401,4628,4629,4633,4645,4646,6333,6609,6610,6616,6617,6620,6621,6631,6653,6655,6657,6662,6664,6665,6672,6673,6675,6676,6692,6694,6695,6696,6698,6699,8010,8020,123430,124011,126697]);
const crit = new Set([2512,2523,3031,3032,3033,3036,3039,3046,3085,3094,3095,3508,6673,6675,6676,123430]);
const shoes = new Set([3006,3008,3009,3020,3047,3111,3158]);
const limit = [
  [3033,3036,3071,3302,6694], [3135,3302,8010,8020], [3053,3156,6673],
  [3074,3748,6631,6698], [3003,3004,3119,2526], [2510,3078,3100,3508,6662],
  [3068,6664], [3102,3814], [3152,3146], [3033,3075,3165,6609], [3110,3143],
];
const seen = new Set();

test('Bundled recommendations cover each champion in the same snapshot', () => {
  assert.equal(patch, '16.24');
  assert.equal(patch, stats.patch);
  assert.equal(stats.heroes.length, 173);
  assert.deepEqual(Object.keys(heroes), stats.heroes.map(h => String(h.id)));
  for (const { id, name, builds } of stats.heroes) {
    const { starter, boots, full, options, coreCount } = heroes[id];
    assert.equal(coreCount, 3);
    assert.equal(full.length, 6, name);
    assert.deepEqual(full.slice(0,3).map(i => items[i]), builds[id === 38 ? 1 : 0], name);
    assert.equal(boots[0], full[5], name);
    assert.equal(boots.length, 3, name);
    assert.ok(boots.every(i => shoes.has(i)), name);
    assert.equal(options.length, 3, name);
    const finalForms = [...full.slice(0,5), ...options];
    assert.ok(finalForms.every(i => completed.has(i)), name);
    const all = [...finalForms,...boots,...starter];
    assert.equal(new Set(all).size, all.length, name);
    for (const i of all) {
      assert.ok(Number.isSafeInteger(i) && i > 0 && items[i]?.trim(), name);
      seen.add(i);
    }
    assert.ok(starter.length > 0 && starter.reduce((s,i) => s+starterPrices[i],0) <= 1400, name);
    for (const group of limit) {
      assert.ok(finalForms.filter(i => group.includes(i)).length <= 1, name + ' item group ' + group);
    }
    assert.ok(finalForms.filter(i => crit.has(i)).length <= 4, name);
    if (finalForms.includes(3085)) {
      assert.ok([29,145,203,221,222,235,429,523,804].includes(id), name + ' ranged only');
    }
  }
  assert.deepEqual([...seen].sort((a,b) => a-b), Object.keys(items).map(Number));
});

test('Representative dual-build and purchase cases', () => {
  assert.deepEqual(heroes[63].full, [2503,6653,8010,3116,4645,3020]);
  assert.ok(heroes[69].boots.includes(3020));
  assert.ok(heroes[145].full.includes(3302));
  assert.ok(!heroes[145].options.some(i => [3033,3036,6694,3135,8010].includes(i)));
  assert.equal(heroes[350].full[5], 3158);
  assert.equal(items[126697], '狂妄');
  assert.equal(items[124011], '花晓之剑');
  assert.equal(items[123430], '毁坏仪式');
});
