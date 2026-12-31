import assert from 'node:assert/strict';
import { parseResponse, sourceUrl } from './source.mjs';

const levels = {1: 'silver', 2: 'gold', 3: 'prismatic'};
function count(raw, minimum = 1) {
  assert.match(String(raw), /^(?:0|[1-9]\d*)$/);
  const value = Number(raw);
  assert(Number.isSafeInteger(value) && value >= minimum, '无效计数 ' + raw);
  return value;
}
// Input rates are percent strings. Preserve the published precision as integer basis points.
export function bp(raw, signed = false) {
  assert.match(raw, /^-?\d+(?:\.\d{1,2})?$/);
  const value = Math.round(Number(raw) * 100);
  assert(value >= (signed ? -10000 : 0) && value <= 10000, '比例越界 ' + raw);
  return value || 0;
}
function unique(rows, key) {
  const map = new Map(rows.map(row => [count(row[key]), row]));
  assert(map.size > 0 && map.size === rows.length, '存在重复或缺少 ' + key);
  return map;
}

export function normalize({patch, date, responses}) {
  const through = [date.slice(0,4),date.slice(4,6),date.slice(6)].join('-');
  assert.equal(new Date(through).toISOString().slice(0,10), through);
  const sources = [];
  function get(type, id) {
    const key = id ? type + '-' + id : type;
    const file = responses[key];
    assert(file, '缺少 ' + key);
    assert.equal(file.url, sourceUrl(patch, type, id), '来源或查询条件不匹配 ' + key);
    assert.equal(new Date(file.fetchedAt).toISOString(), file.fetchedAt);
    sources.push({key, url:file.url, fetchedAt:file.fetchedAt});
    return file.body;
  }
  function rows(type, id) {
    const result = parseResponse(type, get(type, id), date, id).rows;
    const ranks = result.map(r => count(r.rank));
    if (type !== 'overview') {
      assert(ranks.every((n,i) => n === i+1), '榜单行序不连续 ' + type + ' ' + id);
    }
    return result;
  }
  const champions = get('champions');
  assert.equal(champions.version, patch);
  const names = unique(champions.hero, 'heroId');
  const definitions = unique(get('kiwi'), 'augmentID');
  const heroRanks = rows('heroes');
  assert.equal(names.size, heroRanks.length, '英雄榜覆盖不足');
  const board = new Map();
  const totals = new Map();
  const augments = [];
  for (const r of rows('augments')) {
    const id = count(r.id, 0);
    const def = definitions.get(id);
    assert(id === 0 || def?.name_cn, '符文未定义 ' + id);
    const regular = id !== 0 && r.rarity !== '-1' && !/GoH_PentakillAug_/i.test(def.name_en);
    if (regular) assert(Object.hasOwn(levels, r.rarity), '未知品阶 ' + r.rarity);
    const row = {id, regular, rarityCode:r.rarity, games:count(r.sample), coverage:count(r.coverage),
      winBp:bp(r.winRate), gainBp:bp(r.gain,true), liftBp:bp(r.lift,true), pickBp:bp(r.pickRate)};
    board.set(id,row);
    totals.set(id,{games:0, coverage:0, winBp:0, liftBp:0, gainBp:0});
    if (regular) augments.push({...row, name:def.name_cn, rarity:levels[r.rarity]});
  }
  assert(augments.length > 0 && new Set(augments.map(a=>a.name)).size === augments.length);
  const heroes=[], pairs=[], extras=[];
  for (const rank of heroRanks) {
    const id = count(rank.id), info = names.get(id);
    assert(info?.title && info.name, '缺少英雄名称 ' + id);
    const [overview] = rows('overview', id);
    for (const field of ['tier','winRate','wins','pickRate','rank']) {
      assert.equal(overview[field], rank[field], '英雄榜和详情不符 ' + id + ' ' + field);
    }
    const games=count(overview.sample), wins=count(rank.wins,0), winBp=bp(rank.winRate);
    assert(wins <= games && Math.abs(wins * 10000 - winBp * games) <= games / 2 + 1,
      '英雄胜场与公布胜率不符 ' + id);
    heroes.push({id, name:info.title, title:info.name, alias:info.alias, games, wins, winBp,
      pickBp:bp(rank.pickRate), tier:rank.tier, rank:count(rank.rank)});
    const before = pairs.length;
    for (const r of rows('pairs',id)) {
      const aid=count(r.id,0), aug=board.get(aid);
      assert(aug && r.rarity === aug.rarityCode, '符文榜与组合品阶不符 ' + id + '/' + aid);
      const sample = count(r.sample);
      assert(sample <= games, '组合样本量超出英雄样本量 ' + id + '/' + aid);
      const total = totals.get(aid);
      total.games += sample;
      total.coverage++;
      const pair={heroId:id, augmentId:aid, games:sample, winBp:bp(r.winRate), gainBp:bp(r.gain,true),
        liftBp:bp(r.lift,true), upperBp:bp(r.upper,true), tier:r.tier, sourceRank:count(r.rank),
        gainType:count(r.gainType,0), pickBp:Math.round(sample * 10000 / games)};
      assert(pair.gainBp <= pair.liftBp && pair.liftBp <= pair.upperBp, '收益字段顺序异常');
      for (const key of ['winBp','liftBp','gainBp']) total[key] += pair[key] * sample;
      (aug.regular ? pairs : extras).push(pair);
    }
    assert(pairs.length > before, '英雄没有常规符文记录 ' + id);
  }
  for (const [id, summary] of board) {
    const total = totals.get(id);
    assert.equal(total.coverage, summary.coverage, '覆盖英雄数不符 ' + id);
    assert.equal(total.games, summary.games, '组合样本量合计不符 ' + id);
    for (const key of ['winBp','liftBp','gainBp']) {
      // The board publishes the weighted mean to two decimal places in percent.
      assert(Math.abs(total[key] - summary[key] * total.games) * 2 <= total.games,
        '符文加权统计无法与总榜对账 ' + id + ' ' + key);
    }
  }
  const catalog = [...definitions.values()].map(a=>({
    id:a.augmentID, name:a.name_cn, code:a.name_en, staticRarity:a.level.slice(1).toLowerCase(),
    scope:board.get(a.augmentID)?.regular ? 'regular' : board.has(a.augmentID) ? 'special' : 'unranked'
  }));
  const byId = (a,b) => a.id-b.id;
  const byPair = (a,b) => a.heroId-b.heroId || a.augmentId-b.augmentId;
  const capturedAt = sources.map(s=>s.fetchedAt).sort().at(-1);
  return {patch,through,capturedAt,sources,catalog:catalog.sort(byId),heroes:heroes.sort(byId),
    augments:augments.sort(byId), pairs:pairs.sort(byPair), extras:extras.sort(byPair)};
}

export function forViewer(db) {
  const {patch,through,capturedAt,heroes,augments,pairs}=db;
  return {patch,through,capturedAt,
    heroes:heroes.map(({id,name,title,alias,winBp})=>({id,name,title,alias,winRate:winBp/10000})),
    augments:augments.map(({id,name,rarity,winBp})=>({id,name,rarity,winRate:winBp/10000})),
    pairs:pairs.map(({heroId,augmentId,winBp,pickBp,games,gainBp,liftBp})=>({
      heroId,augmentId,winRate:winBp/10000,pickRate:pickBp/10000,games,gain:gainBp/10000,lift:liftBp/10000
    }))
  };
}
