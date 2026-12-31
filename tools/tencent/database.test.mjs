import test from 'node:test';
import assert from 'node:assert/strict';
import { gunzipSync } from 'node:zlib';
import { readFileSync } from 'node:fs';
import { DatabaseSync } from 'node:sqlite';
import { normalize, bp, forViewer } from './normalize.mjs';
import { parseResponse } from './source.mjs';

const path = 'data/tencent/16.24/20261230/';
const raw = JSON.parse(gunzipSync(readFileSync(path+'snapshot.json.gz')));
const data = normalize(raw);

test('16.24 · 使用 101 原始品阶，隔离特殊项及占位记录', () => {
  assert.deepEqual([data.heroes.length,data.catalog.length,data.augments.length,data.pairs.length,data.extras.length],
    [173,246,235,23082,882]);
  assert.deepEqual(['silver','gold','prismatic'].map(v=>data.augments.filter(a=>a.rarity===v).length),[71,92,72]);
  assert.deepEqual([...new Set(data.extras.map(p=>p.augmentId))].sort((a,b)=>a-b),[0,3170,3171,3172,3173,3176]);
  assert.equal(data.pairs.filter(p=>p.games<3000).length,510);
  assert.deepEqual(data.augments.filter(a=>a.name.startsWith('罪恶快感')).map(a=>a.id),[1322,3004]);
  assert.equal(data.augments.find(a=>a.id===2010).rarity,'gold');
  assert.equal(data.augments.find(a=>a.id===2078).rarity,'prismatic');
});

test('实际快照的数据库、HTML 和源数据逐组一致', () => {
  const html=readFileSync(path+'查询.html','utf8');
  const view = JSON.parse(html.match(/<script id="snapshot" type="application\/json">(.+?)<\/script>/s)[1]);
  assert.deepEqual(view,forViewer(data));
  const db=new DatabaseSync(path+'HexAram.sqlite',{readOnly:true});
  try {
    assert.equal(db.prepare('PRAGMA integrity_check').get().integrity_check,'ok');
    assert.equal(db.prepare('PRAGMA foreign_key_check').all().length,0);
    const rows=db.prepare('SELECT * FROM hero_augment ORDER BY hero_id,augment_id').all();
    assert.equal(rows.length,view.pairs.length);
    rows.forEach((row,i)=>{
      const p=view.pairs[i];
      assert.deepEqual([row.hero_id,row.augment_id,row.samples,row.win_rate_pct,row.lift_pp,row.reliable_gain_pp,row.pick_rate_pct],
        [p.heroId,p.augmentId,p.games,...[p.winRate,p.lift,p.gain,p.pickRate].map(v=>Math.round(v*10000)/100)]);
    });
    const example=rows.find(r=>r.hero_id===63 && r.augment_id===1045);
    assert.deepEqual([example.hero,example.augment,example.samples,example.win_rate_pct,example.hero_win_rate_pct,
      example.lift_pp,example.reliable_gain_pp,example.pick_rate_pct],['布兰德','炼狱导管',2140811,55.26,50.26,5.33,5.26,19.27]);
    assert.equal(Object.hasOwn(example,'wins'),false);
  } finally { db.close(); }
});

test('拒绝缺页、日期不一致、重复 ID 和数字损坏', () => {
  const input = structuredClone(raw);
  delete input.responses['pairs-63'];
  assert.throws(()=>normalize(input),/缺少 pairs-63/);
  const batch=raw.responses['pairs-63'];
  assert.throws(()=>parseResponse('pairs',batch.body,'20261229'),/统计日变化/);
  const record = JSON.parse(batch.body.data.result);
  const change = txt => ({...batch,body:{code:0,data:{result:{...record,data_details:txt}}}});
  assert.throws(()=>parseResponse('pairs',change(record.data_details+'#'+record.data_details).body),/重复 ID/);
  input.responses['pairs-63']=change(record.data_details.replace('_2140811_', '_2140812_'));
  assert.throws(()=>normalize(input),/样本量合计不符/);
  input.responses['pairs-63']=change(record.data_details.replace('_55.26_', '_45.26_'));
  assert.throws(()=>normalize(input),/无法与总榜对账/);
  for (const invalid of ['','-1','100.01','3.179','NaN']) assert.throws(()=>bp(invalid));
  assert.equal(bp('0.00'),0);
});
