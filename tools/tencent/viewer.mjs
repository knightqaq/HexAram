// All dynamic labels and cell values go through textContent, including the search results.
function startViewer() {
  const $ = id => document.getElementById(id);
  const data = JSON.parse($('snapshot').textContent);
  const tier = { silver: '白银', gold: '黄金', prismatic: '棱彩' };
  const number = n => n.toLocaleString('zh-CN');
  const pct = n => Number.isFinite(n) ? (n * 100).toFixed(2) + '%' : '';
  const points = n => (n > 0 ? '+' : '') + (n * 100).toFixed(2);
  const normalize = s => String(s ?? '').normalize('NFKC').toLowerCase().replace(/\s+/g, '');
  const match = (item, q) => !q || [item.id, item.name, item.alias, item.title].some(v => normalize(v).includes(q));
  const collator = new Intl.Collator('zh-CN', { numeric: true });
  const names = (a, b) => collator.compare(a.name, b.name) || a.id - b.id;
  const sorted = list => [...list].sort(names);
  const byId = list => new Map(list.map(item => [item.id, item]));
  const heroes = byId(sorted(data.heroes)), augments = byId(sorted(data.augments));
  const byHero = new Map(), byAugment = new Map();
  function add(index, key, row) {
    if (!index.has(key)) index.set(key, []);
    index.get(key).push(row);
  }
  for (const pair of data.pairs) {
    if (!heroes.has(pair.heroId) || !augments.has(pair.augmentId)) throw Error('组合引用未知 ID');
    add(byHero, pair.heroId, { pair, item: augments.get(pair.augmentId) });
    add(byAugment, pair.augmentId, { pair, item: heroes.get(pair.heroId) });
  }

  $('patch').textContent = '版本 ' + data.patch;
  $('through').textContent = data.through ? '统计日 ' + data.through : '';
  const stamp = new Date(data.capturedAt);
  $('capture').textContent = Number.isNaN(+stamp) ? '' : '抓取于 ' + stamp.toLocaleString('zh-CN', {
    timeZone: 'Asia/Shanghai', year: 'numeric', month: '2-digit', day: '2-digit',
    hour: '2-digit', minute: '2-digit', hourCycle: 'h23'
  }) + ' 北京时间';
  $('summary').textContent = number(byHero.size) + ' 位英雄  ·  ' + number(byAugment.size)
    + ' 枚符文  ·  ' + number(data.pairs.length) + ' 组统计';
  function element(tag, text = '', css = '') {
    const el = document.createElement(tag);
    el.className = css;
    el.textContent = text;
    return el;
  }
  function button(text, click, css = '') {
    const el = element('button', text, css);
    el.type = 'button';
    el.onclick = click;
    return el;
  }
  function badge(item) {
    const value = Object.hasOwn(tier, item.rarity) ? item.rarity : '';
    return element('span', tier[value] || '', 'tag ' + value);
  }
  let heroMode, catalog, index, current, rarity, sortKey, direction;
  const matchesTier = item => !rarity || item.rarity === rarity;
  const metrics = [
    ['winRate', '组合胜率', pct], ['games', '样本量', number], ['gain', '可靠收益 (pp)', points],
    ['lift', '101 胜率差 (pp)', points], ['pickRate', '样本占比', pct], ['wins', '胜场', number]
  ];
  function renderRows() {
    const entity = catalog.get(current);
    const all = index.get(current) || [];
    const q = normalize($('filter').value);
    const rows = all.filter(({ item, pair }) => match(item, q) && (!heroMode || matchesTier(item))
      && (!$('minimum').checked || pair.games >= 3000));
    $('mainName').textContent = entity ? entity.name : '暂无匹配';
    $('detail').textContent = entity ? [heroMode ? entity.title : tier[entity.rarity], 'ID ' + entity.id]
      .filter(Boolean).join('  ·  ') : '';
    const baseline = pct(entity?.winRate);
    $('base').textContent = baseline ? (heroMode ? '英雄总胜率  ' : '符文总胜率  ') + baseline : '';
    $('count').textContent = number(rows.length) + ' / ' + number(all.length) + ' 组';
    const columns = metrics.filter(([key]) => all.some(({ pair }) => Number.isFinite(pair[key])));
    if (sortKey !== 'name' && !columns.some(([key]) => key === sortKey)) {
      sortKey = 'winRate';
      direction = -1;
    }
    rows.sort((a, b) => {
      if (sortKey === 'name') return direction * names(a.item, b.item);
      const x = a.pair[sortKey], y = b.pair[sortKey];
      if (!Number.isFinite(x) || !Number.isFinite(y)) {
        return Number(Number.isFinite(y)) - Number(Number.isFinite(x)) || names(a.item, b.item);
      }
      return direction * (x - y) || names(a.item, b.item);
    });
    const head = $('head');
    head.replaceChildren();
    for (const [key, label] of [['name', heroMode ? '强化符文' : '英雄'], ...columns]) {
      const active = key === sortKey;
      const cell = element('th');
      cell.scope = 'col';
      if (key === 'pickRate') cell.title = '组合样本量 ÷ 该英雄总样本量';
      if (key === 'lift') cell.title = '101 使用自己的比较基准，可能与英雄总胜率不同';
      if (key === 'gain') cell.title = '101 公布的保守收益值';
      if (active) cell.setAttribute('aria-sort', direction === -1 ? 'descending' : 'ascending');
      const sort = button(label, () => {
        direction = active ? -direction : key === 'name' ? 1 : -1;
        sortKey = key;
        renderRows();
        $('head').querySelector('[aria-sort] button')?.focus({ preventScroll: true });
      });
      sort.title = '按' + label + '排序';
      if (active) sort.append(element('small', direction === -1 ? '降序' : '升序'));
      cell.append(sort);
      head.append(cell);
    }
    const body = document.createDocumentFragment();
    for (const { pair, item } of rows) {
      const row = element('tr');
      const first = element('td');
      const label = button(item.name, () => switchMode(!heroMode, item.id), 'link');
      label.title = '查看' + item.name + '的全部组合';
      if (heroMode) first.append(badge(item));
      first.append(label, element('small', String(item.id), 'id'));
      row.append(first);
      for (const [key, , format] of columns) {
        const val = pair[key], hasValue = Number.isFinite(val);
        const cell = element('td', hasValue ? format(val) : '', key);
        if (key === 'games' && hasValue && val < 3000) {
          cell.classList.add('small-sample');
          cell.title = '样本不足 3,000，请谨慎解读';
        }
        if (key === 'gain' && hasValue && val !== 0) cell.classList.add(val > 0 ? 'positive' : 'negative');
        row.append(cell);
      }
      body.append(row);
    }
    $('body').replaceChildren(body);
    $('empty').hidden = rows.length !== 0;
    $('empty').textContent = !entity ? '请检查搜索词或品阶。' : !all.length
      ? '本次快照没有收录该项的组合数据。' : '没有匹配的组合，请检查筛选条件。';
    $('grid').scrollTop = 0;
  }
  function renderList(reveal = false) {
    const q = normalize($('search').value);
    const visible = [...catalog.values()].filter(item => match(item, q) && (heroMode || matchesTier(item)));
    const exact = visible.find(item => q && [item.id, item.name, item.alias, item.title].some(v => normalize(v) === q));
    if (exact) current = exact.id;
    else if (!visible.some(item => item.id === current)) current = visible.find(item => index.has(item.id))?.id ?? visible[0]?.id;
    $('listCount').textContent = number(visible.length) + (heroMode ? ' 位英雄' : ' 枚符文');
    const list = $('list');
    list.replaceChildren();
    let selected;
    for (const item of visible) {
      const el = button('', () => {
        if (selected) selected.setAttribute('aria-pressed', 'false');
        current = item.id;
        selected = el;
        el.setAttribute('aria-pressed', 'true');
        renderRows();
      }, 'option');
      el.setAttribute('aria-pressed', String(item.id === current));
      if (item.id === current) selected = el;
      const identity = element('span', item.name);
      identity.append(element('small', [heroMode ? item.title : tier[item.rarity], 'ID ' + item.id].filter(Boolean).join(' · ')));
      el.append(identity, element('small', index.has(item.id) ? index.get(item.id).length + ' 组' : '暂无'));
      list.append(el);
    }
    if (!visible.length) list.append(element('p', '没有匹配结果', 'notice'));
    list.scrollTop = reveal && selected ? Math.max(0, selected.offsetTop - list.clientHeight / 3) : 0;
    renderRows();
  }
  function switchMode(isHero, id) {
    heroMode = isHero;
    catalog = heroMode ? heroes : augments;
    index = heroMode ? byHero : byAugment;
    current = id ?? (heroMode ? 63 : 1045);
    if (!index.has(current) && id == null) current = [...catalog.keys()].find(key => index.has(key));
    sortKey = 'winRate';
    direction = -1;
    rarity = '';
    $('heroes').setAttribute('aria-pressed', String(heroMode));
    $('augments').setAttribute('aria-pressed', String(!heroMode));
    const heroText = '英雄名、称号、英文名或 ID', augText = '符文名或 ID';
    for (const [field, text] of [[$('search'), heroMode ? heroText : augText], [$('filter'), heroMode ? augText : heroText]]) {
      field.value = '';
      field.placeholder = '搜索' + text;
      field.setAttribute('aria-label', field.placeholder);
    }
    $(heroMode ? 'rightTier' : 'leftTier').append($('tiers'));
    for (const el of $('tiers').children) el.setAttribute('aria-pressed', String(!el.value));
    renderList(true);
    $('grid').scrollLeft = 0;
  }
  for (const [key, label] of [['', '全部'], ...Object.entries(tier)]) {
    const el = button(label, () => {
      rarity = key;
      for (const child of $('tiers').children) child.setAttribute('aria-pressed', String(child === el));
      if (heroMode) renderRows();
      else renderList(true);
    });
    el.value = key;
    $('tiers').append(el);
  }
  $('search').oninput = () => renderList(true);
  $('filter').oninput = renderRows;
  $('minimum').onchange = renderRows;
  $('heroes').onclick = () => switchMode(true);
  $('augments').onclick = () => switchMode(false);
  switchMode(true);
}

export function renderViewer(data) {
  const json = JSON.stringify(data).replace(/[<>&\u2028\u2029]/g, c => '\\u' + c.charCodeAt(0).toString(16).padStart(4, '0'));
  return `<!doctype html>
<html lang="zh-CN">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width,initial-scale=1">
<meta name="author" content="Paget">
<meta http-equiv="Content-Security-Policy" content="default-src 'none'; script-src 'unsafe-inline'; style-src 'unsafe-inline'; base-uri 'none'; form-action 'none'">
<title>英雄与强化符文胜率 · HexAram</title>
<style>
*{box-sizing:border-box}
:root{--ink:#162c38;--muted:#586d77;--rule:#dfE7e8;--jade:#006b60;--mist:#e2f3ee;--panel:#fff}
body{margin:0;background:#f2f6f6;color:var(--ink);font:14px/1.5 "Segoe UI","Microsoft YaHei UI","PingFang SC",sans-serif;font-variant-numeric:tabular-nums}
button,input{font:inherit;color:inherit}button{cursor:pointer;border:0;background:none;padding:0}
button:focus-visible,input:focus-visible{outline:2px solid #0d9488;outline-offset:1px}
button:hover{color:var(--jade)}h1,h2,p{margin:0}small,.muted,footer{font-size:12px;color:var(--muted)}
.shell{max-width:1340px;margin:auto;height:100vh;height:100dvh;display:flex;flex-direction:column;padding:22px clamp(16px,3vw,46px) 14px;gap:16px}
header,.line,footer,.toolbar,.option{display:flex;align-items:center;justify-content:space-between;gap:12px}
header{align-items:flex-end}.brand{font-weight:700;letter-spacing:1.4px;color:var(--jade);font-size:13px}
h1{font-size:clamp(21px,2.2vw,28px);letter-spacing:-.6px}h2{font-size:23px}
.meta{text-align:right;line-height:1.9}.meta strong{font-size:13px}
main{display:grid;grid-template-columns:clamp(246px,23vw,298px) minmax(0,1fr);flex:1;gap:16px;min-height:350px}
aside,article{display:flex;flex-direction:column;min-height:0;min-width:0;background:var(--panel);border:1px solid #d8e3e5;border-radius:14px;overflow:hidden;box-shadow:0 4px 14px #173c4706}
.controls,.context{padding:17px 18px 12px;border-bottom:1px solid var(--rule)}
.controls{display:grid;gap:10px}.switch,#tiers{display:flex;align-items:center;gap:2px;white-space:nowrap;background:#eef3f4;border-radius:8px;padding:3px}
.switch button,#tiers button{padding:6px 11px;border-radius:6px;font-size:13px;flex:1}
.switch button[aria-pressed=true],#tiers button[aria-pressed=true]{color:white;background:var(--jade);font-weight:600}
input{border:1px solid #cad8d9;padding:8px 11px;width:100%;border-radius:8px;min-width:0;background:#fff;font-size:13px}
input::placeholder{color:#687c82}
#list,#grid{position:relative;overflow:auto;min-height:0;flex:1;scrollbar-color:#c8d6d7 transparent;scrollbar-width:thin}
#list{padding:5px 7px}.option{text-align:left;width:100%;padding:10px 12px;border-radius:8px;font-weight:600}
.option small{display:block;font-weight:400;margin-top:1px}.option>small{white-space:nowrap}
.option:hover,.option:focus-visible,tr:hover td{background:#f2f8f7}.option[aria-pressed=true]{background:var(--mist);color:var(--jade);box-shadow:inset 3px 0 var(--jade)}
#leftTier:empty,#rightTier:empty{display:none}
.context{padding:17px 22px 15px}.title{justify-content:flex-start;gap:12px;flex-wrap:wrap}
#detail{white-space:pre-wrap}#base{font-size:14px;font-weight:600;color:var(--jade);white-space:pre}
.toolbar{margin-top:13px;justify-content:flex-start;flex-wrap:wrap}.toolbar input{width:clamp(178px,23vw,300px);flex:1;max-width:345px}
#count{margin-left:auto;white-space:nowrap}table{border-collapse:separate;border-spacing:0;width:100%;white-space:nowrap}
.limit{display:flex;align-items:center;gap:5px;font-size:12px;color:var(--muted);white-space:nowrap;cursor:pointer}
.limit input{width:auto;margin:0;accent-color:var(--jade)}.small-sample{color:#94621c}
td,th{text-align:right;padding:12px 14px;border-bottom:1px solid #ebf0f1}td:first-child,th:first-child{text-align:left;padding-left:22px}
td:last-child,th:last-child{padding-right:22px}th{position:sticky;top:0;background:#f5f8f9;font-size:13px;color:#536874;padding-block:0;border-bottom:1px solid var(--rule)}
th button{padding-block:11px}th small{margin-left:5px;color:var(--jade);font-weight:400;font-size:11px}
th[aria-sort],.positive{color:var(--jade)}.negative{color:#ae4d3f}.winRate{font-weight:700;font-size:15px}
.tag{display:inline-block;width:40px;text-align:center;margin-right:12px;font-size:12px;border-radius:5px;line-height:22px;font-weight:500}
.silver{background:#e8eef3;color:#496173}.gold{background:#fcf1d5;color:#875b08}.prismatic{background:#f0eaff;color:#6949a5}
.link{font-weight:600;text-align:left}.link:hover{text-decoration:underline;text-underline-offset:3px}
.id{margin-left:9px;color:#718189}.notice{text-align:center;padding:28px 10px;color:var(--muted)}
footer{flex-wrap:wrap;gap:6px}footer p{line-height:1.6}
@media(max-width:850px){
 .shell{padding:13px;gap:11px}header{align-items:flex-start}.meta{font-size:11px}main{gap:10px;grid-template-columns:226px minmax(0,1fr)}
 .controls,.context{padding:11px}.toolbar{gap:8px}.toolbar input{flex-basis:140px}#tiers button{padding:6px 8px}td,th{padding-inline:9px}td:first-child,th:first-child{padding-left:12px}
}
@media(max-width:690px){
 .shell{height:auto;padding:12px 10px}header{display:block}.meta{text-align:left;margin-top:5px;line-height:1.65}
 main{display:flex;flex-direction:column;min-height:0}aside,article{flex:none}.controls{gap:8px;grid-template-columns:auto 1fr;align-items:center}
 .switch button{padding:6px 8px}#leftTier{grid-column:1/-1}#listCount{display:none}#list{height:118px;flex:none}
 .option{padding:7px 10px}.option span small{display:inline;margin-left:8px}.toolbar input{max-width:none}
 #grid{max-height:60vh;min-height:166px;flex:none}.context{padding:10px 12px}h2{font-size:19px}.title{gap:4px}.line{gap:6px}
 td,th{font-size:13px}.tag{margin-right:7px}.id{margin-left:6px}.winRate{font-size:14px}
}
</style></head>
<body><div class="shell">
<header><div><div class="brand">HexAram</div><h1>海克斯大乱斗 · 组合胜率</h1></div>
<div class="meta"><strong id="summary"></strong><div class="muted">腾讯 101 数据站　<span id="patch"></span>　<span id="through"></span>　<span id="capture"></span></div></div></header>
<main>
<aside aria-label="选择查询对象">
<div class="controls">
<div class="switch" role="group" aria-label="查询方向"><button id="heroes">按英雄</button><button id="augments">按符文</button></div>
<input id="search" type="search" autocomplete="off">
<div id="leftTier"></div><small id="listCount"></small>
</div><div id="list"></div>
</aside>
<article aria-label="组合统计">
<div class="context">
<div class="line"><div class="line title"><h2 id="mainName"></h2><span class="muted" id="detail"></span></div><span id="base"></span></div>
<div class="toolbar"><div id="rightTier"><div id="tiers" role="group" aria-label="符文品阶"></div></div>
<input id="filter" type="search" autocomplete="off"><label class="limit"><input type="checkbox" id="minimum">样本 ≥ 3,000</label><small id="count" aria-live="polite"></small></div>
</div>
<div id="grid"><table aria-label="英雄与强化符文的组合数据"><thead><tr id="head"></tr></thead><tbody id="body"></tbody></table>
<p class="notice" id="empty" hidden></p></div></article>
</main>
<footer><p>点击表头排序，点击名称反查。棕色样本量低于 3,000。未收录的组合没有可用数据。</p><p>pp 为百分点。101 胜率差采用官方基准，可能与英雄总胜率的差值不同。历史胜率只反映相关性。</p></footer>
</div>
<script id="snapshot" type="application/json">${json}</script>
<script>(${startViewer.toString()})();</script>
</body></html>`;
}
