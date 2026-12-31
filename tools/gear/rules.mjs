export function composeGear({ heroes, core_builds, item_metadata, hero_item_holdings, hero_item_recommendations }) {
  // The first-item map contains affordable components, not a purchase log.
  const starts = {
    3118:[3802], 3073:[3044,1042], 3084:[1011,1028], 6655:[3802], 3087:[1037,1042],
    4645:[1058], 3115:[1043,1052], 6676:[3134,1001], 6657:[3803], 3032:[1038],
    6617:[4642,3070], 3100:[3057,1052], 4646:[3145,1001], 2503:[3802], 2512:[3086],
    2510:[3057,1042], 6653:[3147], 3074:[3077], 3508:[3057,1036], 3078:[3057,1028],
    6672:[3051], 6698:[3077], 126697:[3134,1036], 4633:[3147], 6631:[3077],
    2517:[3133,1036], 3116:[1011,1052], 123430:[3108,1001],
  };
  // Conservative exclusions include overlapping passives and purchases that require
  // an earlier item to transform before another one can be bought.
  const groups = [
    [3033,3036,3071,3302,6694], [3135,8010,3302,8020],
    [3053,3156,6673], [3074,3748,6631,6698], [3003,3004,3119,2526],
    [2510,3078,3100,3508,6662], [3068,6664], [3102,3814],
    [3152,3146], [3033,3075,3165,6609], [3110,3143], [3087,3095],
  ];
  const fits = (ids, item) => !ids.includes(item) &&
    groups.every(group => !group.includes(item) || !ids.some(i => group.includes(i)));
  const tank = [2502,2504,3065,3075,3083,3143,4401,6665,6664,3068,3742,8020];
  const mage = [3089,3135,3157,4645,4646,3102,4628,3165,3137,8010,3116,6653,4629,4633];
  const fighter = [6333,2517,3053,3156,6610,3071,3161,3073,6692,3153,3065,6609,3748,6631,3074];
  const marksman = [6333,3091,3153,3031,3036,3033,3072,6673,3046,3094,6675,2512,2523,3095,3139,3156,6676];
  const assassin = [6696,6699,6694,6698,6695,3814,3142,6333,2517,3156,3036,3071,126697];
  const support = [6616,3504,6621,3107,3190,3222,6620,2065,4005,3083,2524,3109];
  const onhit = [3153,3124,3302,3087,6672,3091,3085,3072,3115,3146,2510,6333];
  const speed = [3006,3008,3111,3047,3009];
  const caster = [3020,3158,3008,3111,3009];
  const durable = [3111,3047,3008,3009,3158];
  const haste = [3158,3009,3111,3047,3008];
  function pool(id, core) {
    const has = item => core.includes(item);
    if (id === 235) return [[3504,6616,6617,3107,2524,3190,3222,3094,3085], speed];
    if (has(6617)) return [id === 16 ? support : support.filter(i => i !== 3083), haste];
    if (has(3084)) return [[...tank,...([6,14,36,83,122,150,240,420,875].includes(id) ? [2501,3748,3053] : [])], durable];
    if (id === 75) return [[...tank,3053,6333,6610], durable];
    if ([50,72,82].includes(id)) return [[6653,3116,4633,3065,2502,3157,8010,3083,6665,3075,2504,4629], durable];
    if ([5,24].includes(id)) return [[2510,3115,3146,3065,6333,3157,4633,3153,2502,3087,3091], durable];
    if ([55,145,429].includes(id)) return [onhit.filter(i => i !== 3085 || id !== 55), speed];
    if (id === 81) return [[2517,6694,6333,3071,3156,3161,3072,6610,3153], haste];
    if (id === 110) return [assassin, haste];
    if (id === 86) return [[3031,3036,3071,3053,6333,3046,3142,6676,3073,3065], speed];
    if ([157,200,233,517,777].includes(id)) return [[...marksman,6333,2517,3153,3071,3073,3053,3146], durable];
    if (has(3031)) {
      const ranged = [15,18,29,51,67,133,166,203,221,222,236,498,523,804].includes(id);
      return [ranged ? [...marksman,3085,6672] : marksman, [41,202,901].includes(id) ? haste : speed];
    }
    if (has(126697) || has(6698)) return [id === 555 ? assassin : [...assassin,...fighter], durable];
    if (has(6333)) return [fighter, durable];
    return [[...mage,...([10,19,79,84,96,105,106,245,268,432,887].includes(id) ? [3115,3100,2510,3146] : [])], caster];
  }
  const result = { patch: '16.24', items: {}, heroes: {} };
  for (const key of Object.keys(heroes)) {
    const id = Number(key);
    const holdings = hero_item_holdings[key], counts = hero_item_recommendations[key];
    const core = core_builds[key].map(row => row.items.map(Number))
      .find(ids => ids.every((item,i) => fits(ids.slice(0,i), item)));
    const starter = starts[core[0]].slice();
    if (core[0] === 6657 && core.includes(3003)) starter.splice(0,starter.length,3070,1026);
    const [allowed, shoeIds] = pool(id, core);
    const rank = (ids, stats) => [...new Set(ids)].filter(i => stats[i]?.games)
      .sort((a,b) => stats[b].games - stats[a].games || a - b);
    const boots = rank(shoeIds, holdings).slice(0,3);
    const extra = [];
    const crit = id => item_metadata[id].types.includes("CriticalStrike");
    for (const item of rank(allowed, counts)) {
      if (crit(item) && [...core,...extra].filter(crit).length >= 4) continue;
      if (fits([...core,...extra], item)) extra.push(item);
      if (extra.length === 5) break;
    }
    if (extra.length < 4) throw Error('Not enough recommended items for ' + id);
    const full = [...core,...extra.slice(0,2),boots[0]];
    const options = extra.slice(2);
    for (const item of [...starter,...full,...boots,...options]) {
      const meta = item_metadata[item];
      if (!meta?.name || !holdings[item]?.games) throw Error('Unknown or unobserved item ' + item + ' for ' + id);
      result.items[item] = meta.name;
    }
    result.heroes[key] = { starter, boots, full, options, coreCount:core.length };
  }
  return result;
}
