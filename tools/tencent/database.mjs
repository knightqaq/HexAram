import { DatabaseSync } from 'node:sqlite';
import assert from 'node:assert/strict';
import { heroPage } from './source.mjs';

const schema = [
  'CREATE TABLE snapshot (patch TEXT NOT NULL, stat_date TEXT NOT NULL, captured_utc TEXT NOT NULL, source TEXT NOT NULL, author TEXT NOT NULL) STRICT',
  'CREATE TABLE sources (name TEXT PRIMARY KEY, url TEXT NOT NULL, fetched_utc TEXT NOT NULL) STRICT',
  'CREATE TABLE heroes (hero_id INTEGER PRIMARY KEY, name TEXT NOT NULL, title TEXT NOT NULL, alias TEXT NOT NULL, samples INTEGER NOT NULL, wins INTEGER NOT NULL, win_bp INTEGER NOT NULL, pick_bp INTEGER NOT NULL, tier TEXT NOT NULL, rank INTEGER NOT NULL, page TEXT NOT NULL) STRICT',
  'CREATE TABLE catalog (augment_id INTEGER PRIMARY KEY, name TEXT NOT NULL, code TEXT NOT NULL, static_rarity TEXT NOT NULL, scope TEXT NOT NULL) STRICT',
  'CREATE TABLE augments (augment_id INTEGER PRIMARY KEY REFERENCES catalog, name TEXT NOT NULL, rarity TEXT NOT NULL, samples INTEGER NOT NULL, coverage INTEGER NOT NULL, win_bp INTEGER NOT NULL, pick_bp INTEGER NOT NULL, gain_bp INTEGER NOT NULL, lift_bp INTEGER NOT NULL) STRICT',
  'CREATE TABLE pairs (hero_id INTEGER NOT NULL REFERENCES heroes, augment_id INTEGER NOT NULL REFERENCES augments, samples INTEGER NOT NULL CHECK(samples>0), win_bp INTEGER NOT NULL CHECK(win_bp BETWEEN 0 AND 10000), pick_bp INTEGER NOT NULL, gain_bp INTEGER NOT NULL, lift_bp INTEGER NOT NULL, upper_bp INTEGER NOT NULL, tier TEXT NOT NULL, source_rank INTEGER NOT NULL, gain_type INTEGER NOT NULL, PRIMARY KEY(hero_id,augment_id)) STRICT, WITHOUT ROWID',
  'CREATE TABLE excluded (hero_id INTEGER NOT NULL REFERENCES heroes, raw_id INTEGER NOT NULL, samples INTEGER NOT NULL, win_bp INTEGER NOT NULL, gain_bp INTEGER NOT NULL, lift_bp INTEGER NOT NULL, upper_bp INTEGER NOT NULL, tier TEXT NOT NULL, source_rank INTEGER NOT NULL, gain_type INTEGER NOT NULL, PRIMARY KEY(hero_id,raw_id)) STRICT, WITHOUT ROWID',
  'CREATE INDEX pairs_by_augment ON pairs(augment_id,win_bp DESC)',
  'CREATE INDEX pairs_by_hero ON pairs(hero_id,win_bp DESC)',
  'CREATE VIEW hero_augment AS SELECT p.hero_id, h.name AS hero, p.augment_id, a.name AS augment, a.rarity, ' +
    'p.win_bp/100.0 AS win_rate_pct, p.samples, p.pick_bp/100.0 AS pick_rate_pct, p.gain_bp/100.0 AS reliable_gain_pp, ' +
    'p.lift_bp/100.0 AS lift_pp, p.upper_bp/100.0 AS upper_pp, h.win_bp/100.0 AS hero_win_rate_pct, ' +
    'a.win_bp/100.0 AS augment_win_rate_pct, p.tier, p.source_rank ' +
    'FROM pairs p JOIN heroes h USING(hero_id) JOIN augments a USING(augment_id)'
];

export function createDatabase(path, data) {
  const db = new DatabaseSync(path);
  try {
    db.exec('PRAGMA foreign_keys=ON; PRAGMA user_version=1; BEGIN IMMEDIATE;');
    for (const sql of schema) db.exec(sql);
    function insert(table, rows, fields) {
      const stmt = db.prepare('INSERT INTO '+table+' VALUES ('+fields.map(()=>'?').join(',')+')');
      for (const row of rows) stmt.run(...fields.map(k=>row[k]));
    }
    db.prepare('INSERT INTO snapshot VALUES (?,?,?,?,?)').run(data.patch, data.through, data.capturedAt, '腾讯 101 数据站', 'Paget');
    insert('sources', data.sources, ['key','url','fetchedAt']);
    insert('heroes', data.heroes.map(h=>({...h,page:heroPage(data.patch, h.id)})),
      ['id','name','title','alias','games','wins','winBp','pickBp','tier','rank','page']);
    insert('catalog', data.catalog, ['id','name','code','staticRarity','scope']);
    insert('augments', data.augments, ['id','name','rarity','games','coverage','winBp','pickBp','gainBp','liftBp']);
    insert('pairs', data.pairs, ['heroId','augmentId','games','winBp','pickBp','gainBp','liftBp','upperBp','tier','sourceRank','gainType']);
    insert('excluded', data.extras, ['heroId','augmentId','games','winBp','gainBp','liftBp','upperBp','tier','sourceRank','gainType']);
    db.exec('COMMIT');
    assert.equal(db.prepare('PRAGMA integrity_check').get().integrity_check, 'ok');
    assert.equal(db.prepare('PRAGMA foreign_key_check').all().length, 0);
    assert.equal(db.prepare('SELECT count(*) n FROM hero_augment').get().n, data.pairs.length);
    assert.equal(db.prepare('SELECT count(*) n FROM augments a WHERE a.samples != (SELECT sum(p.samples) FROM pairs p WHERE p.augment_id=a.augment_id) OR a.coverage != (SELECT count(*) FROM pairs p WHERE p.augment_id=a.augment_id)').get().n,0);
  } finally {
    db.close();
  }
}
