import assert from 'node:assert/strict';

export const definitions = {
  champions: 'https://game.gtimg.cn/images/lol/act/img/js/heroList/hero_list.js',
  kiwi: 'https://game.gtimg.cn/images/lol/act/img/js/kiwi/kiwi_augments.json',
};
export const rankingPage = 'https://101.qq.com/#/rankings/hextech';
export const heroPage = (patch, id) =>
  'https://101.qq.com/#/hero-detail?heroId=' + id + '&mode=hextech&version=' + patch;

const base = 'https://mlol.qt.qq.com/go/battle_info/odp_proxy/';
export function sourceUrl(patch, type, id) {
  assert.match(patch, /^\d{1,3}\.\d{1,3}$/);
  if (Object.hasOwn(definitions, type)) return definitions[type];
  if (type === 'heroes') return base + 'hex_station_hero_rank?sort_metric=1&sort_order=2&version_id=' + patch;
  if (type === 'augments') return base + 'hex_station_augment_rank?rarity=0&sort_metric=1&sort_order=2&version_id=' + patch;
  assert(Number.isSafeInteger(id) && id > 0);
  const query = 'version_id=' + patch + '&championid=' + id;
  if (type === 'overview') return base + 'hex_station_hero_overview?' + query;
  assert.equal(type, 'pairs');
  return base + 'hex_hero_augment_performance?city_id=255&stage=255&rarity=255&gain_filter=255&sort_metric=1&sort_order=2&' + query;
}

export const columns = {
  heroes: 'rank id tier winRate wins pickRate recommend',
  augments: 'rank id rarity gain winRate lift pickRate sample coverage',
  overview: 'id tier winRate wins pickRate sample rank',
  pairs: 'rank id rarity gainType sample winRate lift gain upper tier',
};

// Keep 101's decimal strings intact until the database conversion.
export function parseResponse(type, response, expectedDate, id) {
  assert.equal(response.code, 0, type + ' 返回错误');
  assert.equal(response.result ?? 0, 0);
  const payload = response.data?.result ?? Object.values(response.data?._fieldValues ?? {})[0];
  const obj = typeof payload === 'string' ? JSON.parse(payload) : payload;
  const date = String(obj?.dtstatdate);
  assert.match(date, /^20\d{6}$/, type + ' 缺少统计日期');
  if (expectedDate) assert.equal(date, expectedDate, type + ' 统计日变化，请重新采集');
  const text = obj.data_details ?? obj.datadetails;
  assert.equal(typeof text, 'string');
  const fields = columns[type].split(' ');
  const seen = new Set();
  const rows = text.split('#').filter(Boolean).map(str => {
    const parts = str.split('_');
    assert.equal(parts.length, fields.length, type + ' 列数发生变化');
    const row = Object.fromEntries(fields.map((key, i) => [key, parts[i]]));
    assert.match(row.id, /^(0|[1-9]\d*)$/);
    assert(!seen.has(row.id), type + ' 重复 ID ' + row.id);
    seen.add(row.id);
    return row;
  });
  assert(rows.length, type + ' 空表');
  if (type === 'overview') {
    assert.equal(rows.length, 1);
    assert.equal(rows[0].id, String(id));
  }
  return {date, rows};
}
