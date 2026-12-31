// node tools/tencent/ranks.test.mjs [client.csv [HexAram.sqlite]]
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { DatabaseSync } from 'node:sqlite';

const [csv, sqlite, ...rest] = process.argv.slice(2);
assert.equal(rest.length, 0, '用法：node tools/tencent/ranks.test.mjs [client.csv [HexAram.sqlite]]');
const source = sqlite ?? new URL('../../data/tencent/16.24/20261230/HexAram.sqlite', import.meta.url);
const fields = ['hero_id', 'augment_id', 'samples', 'win_bp', 'rank', 'total'];
const key = (hero, card) => hero + '/' + card;

function readRanks() {
  const db = new DatabaseSync(source, { readOnly: true });
  try {
    // The aggregate row comes from the augment leaderboard itself. Filter
    // before applying the windows, then rejoin every recorded small sample.
    const rows = db.prepare(`
      WITH regular AS (
        SELECT a.* FROM augments a
        JOIN catalog c USING (augment_id)
        WHERE c.scope = 'regular'
      ), records AS (
        SELECT p.hero_id, p.augment_id, p.samples, p.win_bp, a.rarity
        FROM pairs p JOIN regular a USING (augment_id)
        UNION ALL
        SELECT 0, augment_id, samples, win_bp, rarity FROM regular
      ), qualified AS (
        SELECT hero_id, augment_id,
          RANK() OVER (PARTITION BY hero_id, rarity ORDER BY win_bp DESC) AS rank,
          COUNT(*) OVER (PARTITION BY hero_id, rarity) AS total
        FROM records WHERE samples >= 3000
      )
      SELECT hero_id, augment_id, samples, win_bp,
             COALESCE(rank, 0) AS rank, COALESCE(total, 0) AS total
      FROM records LEFT JOIN qualified USING (hero_id, augment_id)
    `).all();
    const expected = new Map(rows.map(row => [key(row.hero_id, row.augment_id), row]));
    assert.equal(expected.size, rows.length, 'SQLite 有重复的英雄和强化组合');
    const global = rows.filter(r => r.hero_id === 0).length;
    const small = rows.filter(r => r.samples < 3000).length;
    assert.ok(global > 0 && rows.length > global, 'SQLite 缺少常规强化或英雄组合');
    if (!sqlite) assert.deepEqual([global, rows.length, small], [235, 23317, 510]);
    console.log('SQLite 共 %d 条，英雄组合 %d 条，全英雄 %d 条，样本不足 %d 条。',
      rows.length, rows.length - global, global, small);
    return expected;
  } finally { db.close(); }
}

function checkCsv(expected, path) {
  const lines = readFileSync(path, 'utf8').replace(/^\uFEFF/, '').split(/\r?\n/);
  if (lines.at(-1) === '') lines.pop();
  assert.equal(lines[0], fields.join(','), '客户端 CSV 表头不符');
  const seen = new Set();
  for (let i = 1; i < lines.length; ++i) {
    const raw = lines[i].split(',');
    const label = 'CSV 第 ' + (i + 1) + ' 行';
    assert.equal(raw.length, fields.length, label + ' 列数不符');
    const values = raw.map(Number);
    assert.ok(raw.every((v, j) => /^\d+$/.test(v) && Number.isSafeInteger(values[j])), label + ' 需要非负整数');
    const id = key(values[0], values[1]);
    assert.ok(!seen.has(id), label + ' 重复组合 ' + id);
    seen.add(id);
    const row = expected.get(id);
    assert.ok(row, label + ' 额外组合 ' + id);
    for (const [j, field] of fields.entries())
      assert.equal(values[j], row[field], label + ' 组合 ' + id + ' 字段 ' + field);
  }
  for (const id of expected.keys()) assert.ok(seen.has(id), '缺少组合 ' + id);
  console.log('客户端 CSV 全部 %d 条与 SQLite 逐字段一致。', seen.size);
}

const ranks = readRanks();
if (csv) checkCsv(ranks, csv);
else {
  for (const [name, hero, ids] of [
    ['布兰德三选一', 63, [1030, 1045, 1048]],
    ['布兰德四选一', 63, [1030, 1045, 1048, 1195]],
    ['全英雄四选一', 0, [1030, 1045, 1048, 1195]],
    ['布兰德并列', 63, [1026, 1034, 1305]],
    ['乐芙兰并列第一', 7, [1062, 1389, 1156]]
  ]) {
    console.log(name);
    console.table(ids.map(id => ranks.get(key(hero, id))));
  }
}
