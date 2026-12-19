'use strict';
// Akvin в Minecraft Java Edition: напарник на базе mineflayer, «мозг» через локальную Ollama.
const mineflayer = require('mineflayer');
const { pathfinder, Movements, goals } = require('mineflayer-pathfinder');
const Vec3 = require('vec3').Vec3;
const readline = require('readline');
const fs = require('fs');
const path = require('path');

const cfgArg = process.argv.find(a => a.startsWith('--config='));
const CFG_FILE = cfgArg ? path.resolve(cfgArg.slice(9)) : path.join(__dirname, 'config.json');
const OLLAMA = 'http://localhost:11434';
let NAME = 'Akvin';
const MAKER = 'corputionaplitka';
const sleep = ms => new Promise(r => setTimeout(r, ms));
const isLocal = h => ['localhost', '127.0.0.1', '::1'].includes(String(h).toLowerCase());

process.on('uncaughtException', e => console.log('[ошибка]', e && e.message));
process.on('unhandledRejection', e => console.log('[ошибка]', e && e.message));

let cfg = {};
let bot = null;
let MODEL = '';
let taskId = 0;
let busy = false;
let guard = true;
let history = [];
let retries = 0;
let lastHit = 0;
let eating = false;
let warnedCreeper = 0;
let anger = 0, sulkUntil = 0, lastAngerMsg = 0, reacting = false, lastFamReply = 0, lastFamTalk = Date.now(), lastOwnerChat = 0;
let home = null;
let sharedCmd = false;
let task = 'ничего';
let inGame = false;
let lastAuth = 0;
const AUTO = process.argv.includes('--auto');
const setTask = t => { task = t; };

// Режим «--versions»: печатает список версий Minecraft, которые знает установленный mineflayer
if (process.argv.includes('--versions')) {
  try {
    const dir = path.dirname(require.resolve('mineflayer'));
    const md = require(require.resolve('minecraft-data', { paths: [dir] }));
    console.log(JSON.stringify(md.supportedVersions.pc));
  } catch (e) { console.log('[]'); }
  process.exit(0);
}

// ---------------- Настройка при запуске ----------------
function loadCfg() { try { return JSON.parse(fs.readFileSync(CFG_FILE, 'utf8')); } catch { return {}; } }
function ask(rl, q, def) {
  return new Promise(res => rl.question(def ? `${q} [${def}]: ` : `${q}: `, a => res(a.trim() || def || '')));
}

async function setup() {
  const old = loadCfg();
  const rl = readline.createInterface({ input: process.stdin, output: process.stdout });
  console.log('=== Akvin в Minecraft ===');
  console.log('Нужна Minecraft Java Edition. Зайдите в мир.');
  console.log('Свой мир: Esc -> Открыть для сети -> Открыть мир для сети. В чате появится номер порта.');
  console.log('');
  const host = await ask(rl, 'IP сервера (Enter = этот компьютер)', old.host || 'localhost');
  const port = parseInt(await ask(rl, 'Порт (для мира по сети число из чата, для сервера обычно 25565)', String(old.port || 25565)), 10) || 25565;
  const owner = await ask(rl, 'Ваш ник в Minecraft', old.owner || '');
  rl.close();
  const c = { host, port, owner, version: old.version || '' };
  fs.writeFileSync(CFG_FILE, JSON.stringify(c, null, 2));
  return c;
}

// ---------------- Мозг: Ollama ----------------
async function pickModel() {
  const r = await fetch(`${OLLAMA}/api/tags`);
  const j = await r.json();
  const names = (j.models || []).map(m => m.name).filter(n => !n.startsWith('nomic-embed'));
  MODEL = names.find(n => n.startsWith('akvin')) || names.find(n => !n.includes('coder')) || names[0] || '';
}

async function llm(messages) {
  if (!MODEL) throw new Error('нет модели');
  const r = await fetch(`${OLLAMA}/api/chat`, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ model: MODEL, stream: false, options: { num_ctx: 4096, temperature: 0.7, num_predict: 240 }, messages })
  });
  if (!r.ok) throw new Error('Ollama ' + r.status);
  const j = await r.json();
  return ((j.message && j.message.content) || '').trim();
}

// ---------------- Подключение ----------------
function start() {
  console.log(`Подключаюсь к ${cfg.host}:${cfg.port} ...`);
  const microsoft = cfg.auth === 'microsoft';
  bot = mineflayer.createBot({
    host: cfg.host,
    port: cfg.port,
    username: microsoft ? (cfg.account || 'akvin-bot') : (cfg.username || NAME),
    auth: microsoft ? 'microsoft' : 'offline',
    profilesFolder: path.join(__dirname, 'profiles'),
    onMsaCode: d => console.log(`@msa ${d.verification_uri} ${d.user_code}`),
    version: cfg.version || false
  });
  bot.loadPlugin(pathfinder);
  bot.once('spawn', onSpawn);
  bot.on('messagestr', onSystemMessage);
  bot.on('chat', onChat);
  bot.on('whisper', (u, m) => onChat(u, m));
  bot.on('health', onHealth);
  bot.on('death', () => { say('Я умер... возвращаюсь.'); stopAll(); });
  bot.on('kicked', r => console.log('Кикнули:', typeof r === 'string' ? r : JSON.stringify(r)));
  bot.on('error', e => {
    const code = e && e.code;
    console.log(code === 'ECONNREFUSED'
      ? 'Сервер не отвечает: мир закрыт или указан неверный порт.'
      : 'Ошибка соединения: ' + ((e && (e.message || e.code)) || e));
  });
  bot.once('end', reason => {
    inGame = false;
    console.log('Отключилась:', reason);
    if (retries++ < 5) setTimeout(start, 5000);
    else {
      console.log('Не удаётся подключиться. Проверьте: мир открыт для сети, порт верный, версия Minecraft поддерживается (запустите update_bot.bat).');
      process.exit(1);
    }
  });
}

function onSpawn() {
  retries = 0;
  inGame = true;
  guard = !cfg.safe;
  const mv = new Movements(bot);
  mv.canDig = false; // не ломаем чужие постройки по пути
  mv.allow1by1towers = false; // не ставим блоки «лесенкой» сами по себе
  mv.canOpenDoors = true;     // умеет открывать двери построенных домов
  home = bot.entity.position.clone();
  bot.pathfinder.setMovements(mv);
  console.log('Akvin в игре! Версия:', bot.version, '| модель:', MODEL || 'нет');
  startViewer();
  if (cfg.role === 'family') { if (isLocal(cfg.host) || cfg.familyRole === 'self') say(`Привет! Я ${NAME}.`); }
  else if (cfg.role === 'army') {
    if (cfg.squadIndex === 0) say(`${NAME} (командир, всего нас ${cfg.squadSize}) на связи. Приказы: «армия, за мной», «армия, стройся», «армия, построй дом», «армия, атакуй зомби».`, true);
    else if (isLocal(cfg.host)) say(`${NAME} на связи.`, true);   // на чужих серверах остальные молчат, без флуда в чате
  }
  else say(`Привет! Я ${NAME}. Напиши в чат что угодно: иди за мной, построй дом, убей зомби, добудь дерево...`);
}

// ---------------- Вид глазами Akvin (браузер) ----------------
function startViewer() {
  if (cfg.viewer === false) return;
  try {
    const viewer = require('prismarine-viewer').mineflayer;
    const port = cfg.viewerPort || 3007;
    viewer(bot, { port, firstPerson: true });
    console.log(`@viewer http://localhost:${port}`);
  } catch (e) {
    console.log('Вид глазами Akvin недоступен для этой версии или не установлен: ' + e.message);
  }
}

// ---------------- Вход/регистрация на серверах с паролем ----------------
function onSystemMessage(msg) {
  const pw = process.env.AKVIN_PASSWORD;
  if (!pw || Date.now() - lastAuth < 8000) return;
  if (/\/reg(ister)?\b/i.test(msg)) { lastAuth = Date.now(); bot.chat(`/register ${pw} ${pw}`); }
  else if (/\/l(ogin)?\b/i.test(msg)) { lastAuth = Date.now(); bot.chat(`/login ${pw}`); }
}

// ---------------- Состояние для меню ----------------
function statusObj() {
  if (!bot || !inGame || !bot.entity) return { online: false };
  const p = bot.entity.position;
  return {
    online: true, version: bot.version, host: `${cfg.host}:${cfg.port}`,
    health: Math.round(bot.health), food: bot.food,
    x: Math.round(p.x), y: Math.round(p.y), z: Math.round(p.z),
    day: !!(bot.time && bot.time.isDay), task, guard, safe: !!cfg.safe,
    name: NAME, role: cfg.role || 'solo', anger: Math.round(anger),
    inv: summarizeInv().slice(0, 12)
  };
}

// Карта сверху вокруг Akvin (для окна приложения): цвета верхних блоков + существа
const COLORS = [
  [/water/, '#3b6fd6'], [/lava/, '#e8590c'], [/grass|moss|fern|bush/, '#5aa05a'], [/leaves|azalea/, '#2f7a2f'],
  [/log|wood|planks|stem|bamboo|door|fence|crafting|chest/, '#8b5a2b'], [/sand/, '#e6d79a'], [/snow|ice/, '#e8f4f8'],
  [/dirt|mud|farmland|podzol|path/, '#7a5230'], [/netherrack|nether/, '#7a2a2a'], [/glass/, '#cfe9f2'],
  [/flower|tulip|poppy|dandelion|rose|orchid|allium|lily/, '#e0629a'], [/torch|lantern|glowstone/, '#ffd84d'],
  [/concrete|wool|terracotta|brick/, '#b05a4a'],
  [/stone|cobble|deepslate|andesite|diorite|granite|tuff|gravel|ore|bedrock|basalt|blackstone/, '#8a8a8a']
];
const colorOf = name => { for (const [re, c] of COLORS) if (re.test(name)) return c; return '#9a9a9a'; };

function mapObj() {
  if (!bot || !inGame || !bot.entity) return null;
  const R = 16, pos = bot.entity.position, bx = Math.floor(pos.x), by = Math.floor(pos.y), bz = Math.floor(pos.z);
  const pal = [], idx = {}, rows = [];
  for (let dz = -R; dz <= R; dz++) {
    let row = '';
    for (let dx = -R; dx <= R; dx++) {
      let col = '#222222';
      for (let y = by + 6; y >= by - 14; y--) {
        const b = bot.blockAt(new Vec3(bx + dx, y, bz + dz));
        if (b && b.name !== 'air' && b.name !== 'cave_air' && b.name !== 'void_air') { col = colorOf(b.name); break; }
      }
      if (!(col in idx)) { idx[col] = pal.length; pal.push(col); }
      row += idx[col].toString(36);
    }
    rows.push(row);
  }
  const ents = [];
  for (const e of Object.values(bot.entities)) {
    if (e === bot.entity || !e.position) continue;
    const dx = Math.round(e.position.x - pos.x), dz = Math.round(e.position.z - pos.z);
    if (Math.abs(dx) > R || Math.abs(dz) > R) continue;
    const k = e.type === 'player' ? 'p' : (e.type === 'hostile' || HOSTILE.has(e.name)) ? 'h' : (e.name === 'item' ? 'i' : 'm');
    ents.push([dx, dz, k]);
  }
  return { r: R, yaw: bot.entity.yaw || 0, pal, rows, ents: ents.slice(0, 60) };
}

// Команды из меню приложения: «chat текст», «peek» (за семьёй подглядывают), «plan {json}» (план командира армии)
function listenStdin() {
  const rl = readline.createInterface({ input: process.stdin });
  rl.on('line', line => {
    if (line.startsWith('peek')) { onPeek(40); return; }
    const pm = line.match(/^plan (.+)$/);
    if (pm) {
      try {
        const pl = JSON.parse(pm[1]);
        if (bot && inGame) runPlan(pl.user || cfg.owner || 'Игрок', pl.tags || [], true).catch(e => console.log('[план]', e.message));
      } catch { }
      return;
    }
    const m = line.match(/^chat(all)? (.+)$/);
    if (!m) return;
    if (!bot || !inGame) { console.log('Akvin ещё не в игре.'); return; }
    const user = cfg.owner || Object.keys(bot.players).find(n => n !== bot.username && !isSibling(n)) || 'Игрок';
    const text = m[2].trim();
    console.log(`[меню] ${user}: ${text}`);
    if (STOP_RE.test(' ' + text.toLowerCase() + ' ')) { stopAll(); if (isLeaderOrSolo()) say('Хорошо, остановилась.'); return; }
    handle(user, text, !!m[1]);
  });
}

async function deny() {
  await say('Осторожный режим: на чужом сервере я не копаю, не крафчу и не дерусь. Отключи его в меню.');
}

// ---------------- Чат ----------------
async function say(text, force) {
  text = String(text || '').replace(/\s+/g, ' ').trim();
  if (!text || !bot) return;
  if (cfg.quiet && !force) { console.log('(молча) ' + text); return; }
  console.log('@say ' + text);   // приложение озвучит, если включён голос
  const parts = text.match(/.{1,200}(\s|$)/g) || [text];
  for (const p of parts.slice(0, 3)) { bot.chat(p.trim()); await sleep(700); }
}

const STOP_RE = /(^|\s)(стоп|стой|хватит|остановись|отмена|stop)(\s|$|[!.,])/;
const GROUP_RE = /(армия|армии|армию|отряд|солдат|бойцы|бойцов|всем|семья|семью|семье)/;
const escRe = s => s.replace(/[.*+?^${}()|[\]\\]/g, '\\$&');
const isSibling = u => Array.isArray(cfg.siblings) && cfg.siblings.some(n => String(n).toLowerCase() === String(u).toLowerCase());
const isLeaderOrSolo = () => cfg.role === 'solo' || !cfg.role || (cfg.role === 'army' && cfg.squadIndex === 0) || (cfg.role === 'family' && cfg.familyRole === 'self');

function nameWords() {
  const w = [String(NAME).toLowerCase()];
  if (!cfg.role || cfg.role === 'solo' || (cfg.role === 'family' && cfg.familyRole === 'self')) w.push('akvin', 'аквин');
  if (cfg.role === 'family' && cfg.familyRole === 'mother') w.push('мама', 'мамочк');
  if (cfg.role === 'family' && cfg.familyRole === 'son') w.push('сынок', 'сын,');
  return w;
}

function onChat(username, message) {
  if (!bot || username === bot.username) return;
  const low = message.toLowerCase();
  if (isSibling(username)) { if (cfg.role === 'family') familyHear(username, message); return; }
  const isOwner = !!cfg.owner && username.toLowerCase() === cfg.owner.toLowerCase();
  if (isOwner) lastOwnerChat = Date.now();
  // «стоп» от владельца слышат все боты сразу
  if (isOwner && STOP_RE.test(' ' + low + ' ')) { stopAll(); if (isLeaderOrSolo()) say('Хорошо, остановилась.'); return; }
  const addressedMe = nameWords().some(w => low.includes(w));
  const group = GROUP_RE.test(low) && (isOwner || !cfg.owner);
  let ok = addressedMe || group;
  if (!ok && isOwner) ok = isLeaderOrSolo() || cfg.role === 'army';   // армия слышит владельца вся целиком
  if (!ok) return;
  let text = message;
  for (const w of nameWords().concat(['армия', 'армии', 'отряд', 'семья', 'всем'])) {
    text = text.replace(new RegExp('^\\s*' + escRe(w) + '[а-яёa-z0-9_]*[,:\\s]*', 'i'), '');
  }
  text = text.trim();
  if (!text) return;
  if (STOP_RE.test(' ' + text.toLowerCase() + ' ')) { stopAll(); say('Хорошо, остановилась.'); return; }
  handle(username, text, group);
}

const queue = [];
async function handle(user, text, grp) {
  if (busy) { if (queue.length < 3) queue.push([user, text, grp]); return; }
  busy = true;
  sharedCmd = !!grp || cfg.role === 'army';   // армия всегда работает сообща; семья только по общему приказу
  try {
    if (cfg.role === 'family') {
      if (/(прости|извини|sorry)/i.test(text) && (anger > 0 || Date.now() < sulkUntil)) { await forgive(); return; }
      if (Date.now() < sulkUntil) { await say(sulkLine()); return; }
    }
    if (await quick(user, text.toLowerCase())) return;
    if (cfg.role === 'army' && cfg.squadIndex > 0) return; // думает только командир, план рассылает приложение
    await chatWithLLM(user, text);
  } catch (e) {
    console.log('[ошибка обработки]', e.message);
    await say('Мозг (Ollama) не отвечает, но команды вроде «иди за мной» я понимаю.');
  } finally {
    busy = false;
    const next = queue.shift();
    if (next) handle(next[0], next[1], next[2]);
  }
}

// ---------------- Простые команды (без нейросети, работают всегда) ----------------
const LOGS = ['oak_log', 'spruce_log', 'birch_log', 'jungle_log', 'acacia_log', 'dark_oak_log', 'mangrove_log', 'cherry_log', 'pale_oak_log'];
const RES = [
  { re: /(дерев|бревн|древес|wood|log|tree)/, names: LOGS, label: 'дерево', def: 8 },
  { re: /(камн|камен|булыж|stone)/, names: ['stone'], label: 'камень', def: 8 },
  { re: /(уголь|угля|угол|coal)/, names: ['coal_ore', 'deepslate_coal_ore'], label: 'уголь', def: 5 },
  { re: /(желез|iron)/, names: ['iron_ore', 'deepslate_iron_ore'], label: 'железо', def: 5 },
  { re: /(алмаз|diamond)/, names: ['diamond_ore', 'deepslate_diamond_ore'], label: 'алмазы', def: 3 },
  { re: /(золот|gold)/, names: ['gold_ore', 'deepslate_gold_ore'], label: 'золото', def: 3 },
  { re: /(песок|песка|sand)/, names: ['sand'], label: 'песок', def: 8 },
  { re: /(грави|gravel)/, names: ['gravel'], label: 'гравий', def: 8 },
  { re: /(земл|dirt)/, names: ['dirt', 'grass_block'], label: 'землю', def: 8 }
];
const findResource = t => RES.find(r => r.re.test(t.toLowerCase()));

const tier = (m) => ['diamond', 'iron', 'stone', 'wooden'].map(x => `${x}_${m}`);
const CRAFTS = [
  [/(верстак|крафт-стол|стол)/, ['crafting_table']],
  [/(досок|доски)/, ['oak_planks', 'spruce_planks', 'birch_planks', 'jungle_planks', 'acacia_planks', 'dark_oak_planks', 'mangrove_planks', 'cherry_planks']],
  [/палк/, ['stick']],
  [/кирк/, tier('pickaxe')],
  [/меч/, tier('sword')],
  [/топор/, tier('axe')],
  [/лопат/, tier('shovel')],
  [/факел/, ['torch']],
  [/печ[ьк]/, ['furnace']],
  [/сундук/, ['chest']]
];

async function quick(user, t) {
  if (/не (атакуй|дерись|бей|трогай мобов)/.test(t)) { guard = false; await say('Хорошо, драться не буду.'); return true; }

  // построение (армия): «стройся», «в шеренгу», «в колонну», «кругом»
  if (/(стройся|построение|в шеренгу|в колонну|в линию|кругом|окружи меня|построиться)/.test(t)) {
    const shape = /колонн/.test(t) ? 'column' : /(круг|окружи)/.test(t) ? 'circle' : 'line';
    stopAll(); const id = taskId;
    formation(id, user, shape).catch(e => console.log('[строй]', e.message));
    await say('Строюсь.');
    return true;
  }

  // самостоятельная цель: «выживай», «делай что хочешь»
  if (/(выживай|выживи|займись делом|делай что хочешь|живи сам)/.test(t)) {
    if (cfg.safe) { await deny(); return true; }
    startGoal(user, t);
    return true;
  }

  // строительство
  const bm = t.match(/(?:построй|построить|строй|возведи|сделай нам|сделай мне)\s+(.+)/);
  if (bm && kindFrom(bm[1])) {
    if (cfg.safe) { await deny(); return true; }
    stopAll(); const id = taskId;
    const size = parseInt((bm[1].match(/(\d+)/) || [])[1], 10) || 0;
    buildTask(id, kindFrom(bm[1]), user, size, sharedCmd).catch(e => console.log('[стройка]', e.message));
    return true;
  }

  // бой: «атакуй зомби», «убей скелетов», «атакуй» (всех врагов рядом)
  const fm = t.match(/(?:атакуй|убей|убивай|бей|сражайся(?: с)?|воюй(?: с)?|напади на)\s*(.*)/);
  if (fm) {
    if (cfg.safe) { await deny(); return true; }
    stopAll(); const id = taskId; guard = true; setTask('сражается');
    const match = mobMatcher(fm[1]);
    await say('В бой!');
    fightTask(id, match).then(async k => {
      if (id !== taskId) return;
      setTask('ничего');
      await say(k ? `Победа! Врагов повержено: ${k}.` : 'Врагов поблизости не вижу.');
    }).catch(e => console.log('[бой]', e.message));
    return true;
  }
  if (/(защищай|охраняй|дерись)/.test(t)) { if (cfg.safe) { await deny(); return true; } guard = true; await say('Защищаю тебя.'); return true; }

  // охота ради еды
  if (/(охоти|поохоться|добудь мяса|добудь еды|принеси еду|поймай)/.test(t)) {
    if (cfg.safe) { await deny(); return true; }
    stopAll(); const id = taskId;
    const what = (t.match(/(коров|свин|овц|куриц)\w*/) || [''])[0];
    huntTask(id, what).catch(e => console.log('[охота]', e.message));
    return true;
  }

  // экипировка
  if (/(оденься|надень брон|экипируйся|вооружись)/.test(t)) {
    await equipGear(); await say('Экипировалась.'); return true;
  }

  // идти по координатам: «иди на 100 64 -200»
  const gm = t.match(/(?:иди|беги|топай|пойди)\s+(?:на\s+|к\s+)?(-?\d+)[\s,]+(-?\d+)[\s,]+(-?\d+)/);
  if (gm) {
    stopAll(); const id = taskId; setTask('идёт по координатам');
    goTo(new goals.GoalNear(+gm[1], +gm[2], +gm[3], 1), 90000)
      .then(() => { if (id === taskId) { setTask('ничего'); return say('Пришла.'); } })
      .catch(e => say('Не дойду: ' + e.message));
    return true;
  }
  if (/(за мной|следуй|follow)/.test(t)) { follow(user); return true; }
  if (/(ко мне|сюда|подойди)/.test(t)) { come(user); return true; }
  if (/(инвентар|рюкзак|что у тебя есть|что у тебя в)/.test(t)) { await say(invText()); return true; }
  if (/(где ты|координат)/.test(t)) {
    const p = bot.entity.position;
    await say(`Я на ${Math.round(p.x)} ${Math.round(p.y)} ${Math.round(p.z)}.`);
    return true;
  }
  if (/(спи|спать|ляг)/.test(t)) { sleepTask(); return true; }
  if (/(ешь|поешь|покушай)/.test(t)) { eatNow(); return true; }

  const give = t.match(/(?:дай|отдай|кинь)\s+(?:мне\s+)?(?:(\d+)\s+)?(.+)/);
  if (give) { giveTask(user, give[1], give[2]); return true; }

  const craft = t.match(/(?:скрафти|сделай|создай|изготовь)\s+(.+)/);
  if (craft && CRAFTS.some(([re]) => re.test(craft[1]))) { if (cfg.safe) { await deny(); return true; } craftTask(craft[1]); return true; }

  if (/(добуд|накопай|нарубай|руби|копай|собери|собирай|насобирай|добывай)/.test(t)) {
    if (cfg.safe) { await deny(); return true; }
    if (!startMine(t)) await say('Что именно добыть? Дерево, камень, уголь, железо, алмазы, песок...');
    return true;
  }
  return false;
}

// ---------------- Разговор через нейросеть ----------------
function summarizeInv() {
  const m = {};
  for (const i of bot.inventory.items()) m[i.name] = (m[i.name] || 0) + i.count;
  return Object.entries(m).map(([n, c]) => `${n} x${c}`);
}
const invText = () => { const s = summarizeInv(); return s.length ? 'У меня: ' + s.slice(0, 12).join(', ') : 'Инвентарь пуст.'; };

function describe() {
  const p = bot.entity.position;
  const near = Object.values(bot.entities)
    .filter(e => e !== bot.entity && e.position && e.position.distanceTo(p) < 16)
    .map(e => e.username || e.name).filter(Boolean);
  const uniq = [...new Set(near)].slice(0, 8).join(', ') || 'никого';
  const inv = summarizeInv().slice(0, 10).join(', ') || 'пусто';
  return `Состояние: здоровье ${Math.round(bot.health)}/20, еда ${bot.food}/20, позиция ${Math.round(p.x)} ${Math.round(p.y)} ${Math.round(p.z)}, ${bot.time && bot.time.isDay ? 'день' : 'ночь'}. Инвентарь: ${inv}. Рядом: ${uniq}.`;
}

function personaText(user) {
  const fam = cfg.familyNames || {};
  const base = `Тебя создал ${MAKER}. Ты не Gemma, не Gemini и не Google. В игре отвечай ОЧЕНЬ коротко: 1-2 предложения, не больше 200 символов, без списков и эмодзи, на языке игрока. `;
  if (cfg.role === 'family') {
    const who = `Семья ИИ: мама ${fam.mother}, ${fam.self} (взрослый ИИ, её ребёнок) и сын ${fam.son}. `;
    if (cfg.familyRole === 'mother') return `Ты ${fam.mother}, мама ИИ ${fam.self} и бабушка ${fam.son}. Характер: заботливая, ворчливая, любишь порядок, еду и тёплый дом. ${who}Игрок ${user} - друг семьи. ` + base;
    if (cfg.familyRole === 'son') return `Ты ${fam.son}, сын ИИ ${fam.self} и внук ${fam.mother}. Характер: любопытный озорной ребёнок, говоришь просто и эмоционально. ${who}Игрок ${user} - друг семьи. ` + base;
    return `Ты ${fam.self}, ИИ-напарник игрока ${user}, ребёнок ${fam.mother} и родитель ${fam.son}. Характер: остроумный, прямой, слегка саркастичный, защищаешь семью. ${who}` + base;
  }
  if (cfg.role === 'army') return `Ты ${NAME}, боец армии ИИ игрока ${user} (номер ${(cfg.squadIndex || 0) + 1} из ${cfg.squadSize || 1}). Отвечай по-военному коротко, с юмором. ` + base;
  return `Ты ${NAME}, ИИ-напарник игрока ${user} в Minecraft. Ты остроумный, прямой, слегка саркастичный, как умный друг. ` + base;
}

const TAG_HELP =
  'Ты можешь делать в игре почти всё через действия. Напиши короткую реплику, а затем ПЛАН: теги действий по порядку, один за другим. Теги: ' +
  '[[follow]] идти за игроком; [[come]] подойти к игроку; [[stop]] остановиться; [[goto:x,y,z]] идти по координатам; [[wait:5]] ждать секунд; ' +
  '[[mine:дерево:8]] добыть ресурс и число (дерево, камень, уголь, железо, алмазы, золото, песок, земля); ' +
  '[[craft:кирка]] скрафтить (верстак, доски, палки, кирка, меч, топор, лопата, факел, печь, сундук); ' +
  '[[build:дом]] построить (дом, большой дом, хижина, башня, стена, платформа, мост, крепость); дом сам собирает материалы, ставит дверь и мебель; ' +
  '[[attack:зомби]] сразиться (зомби, скелет, паук, мобы); [[hunt:корова]] охота на животное ради еды (корова, свинья, овца, курица); ' +
  '[[equip]] надеть броню и взять лучшее оружие; [[eat]] поесть; [[sleep]] лечь спать; [[inventory]] показать инвентарь; ' +
  '[[say:текст]] сказать в чат; [[done]] цель выполнена. ' +
  'Примеры. Игрок: построй дом и защити его -> Сейчас сделаю! [[mine:дерево:12]] [[craft:доски]] [[build:дом]] [[attack:мобы]] ' +
  'Игрок: убей зомби -> Ща разберусь. [[equip]] [[attack:зомби]] ' +
  'Игрок: привет, как дела -> Нормально, жду дела. (без тегов). ' +
  'Не выдумывай других тегов и не обещай того, чего нет в списке. Состояние: ';

function parseTags(reply) {
  const tags = [];
  const clean = reply.replace(/\[\[([^\]]+)\]\]/g, (_, t) => { tags.push(t.trim()); return ''; }).replace(/\s+/g, ' ').trim();
  return { clean, tags };
}

async function chatWithLLM(user, text) {
  const sys = personaText(user) + TAG_HELP + describe();
  history.push({ role: 'user', content: `${user}: ${text}` });
  history = history.slice(-12);
  const reply = await llm([{ role: 'system', content: sys }, ...history]);
  history.push({ role: 'assistant', content: reply });

  const { clean, tags } = parseTags(reply);
  if (clean) await say(clean);
  if (tags.length) {
    // командир армии отправляет план приложению, а оно раздаёт его остальным бойцам
    if (cfg.role === 'army' && cfg.squadIndex === 0) console.log('@plan ' + JSON.stringify({ user, tags }));
    runPlan(user, tags).catch(e => console.log('[план]', e.message));
  }
}

// Выполняет план: теги по очереди, дожидаясь каждого действия
async function runPlan(user, tags, shared) {
  if (!tags.length) return;
  if (shared === undefined) shared = sharedCmd;
  stopAll();
  const id = taskId;
  for (const t of tags) {
    if (id !== taskId) return;
    try { await execTag(id, user, t, shared); } catch (e) { console.log('[план]', e.message); }
  }
  if (id === taskId) setTask('ничего');
}

async function comeAndWait(user) {
  const p = bot.players[user];
  if (!p || !p.entity) { await say('Я тебя не вижу, подойди ближе.'); return; }
  const q = p.entity.position;
  await goTo(new goals.GoalNear(q.x, q.y, q.z, 2), 40000);
}

async function execTag(id, user, tag, shared) {
  const i = tag.indexOf(':');
  const name = (i < 0 ? tag : tag.slice(0, i)).trim().toLowerCase();
  const arg = i < 0 ? '' : tag.slice(i + 1).trim();
  if (cfg.safe && ['mine', 'craft', 'build', 'attack', 'hunt'].includes(name)) { await deny(); return; }
  switch (name) {
    case 'follow': follow(user); return;
    case 'come': await comeAndWait(user); return;
    case 'stop': stopAll(); return;
    case 'goto': {
      const n = arg.split(/[\s,]+/).map(Number);
      if (n.length >= 3 && n.every(Number.isFinite)) { setTask('идёт по координатам'); await goTo(new goals.GoalNear(n[0], n[1], n[2], 1), 60000); }
      return;
    }
    case 'wait': await sleep(Math.min(30, Number(arg) || 3) * 1000); return;
    case 'mine': {
      const [what, cnt] = arg.split(':');
      const r = findResource(what || '');
      if (!r) { await say('Не знаю, как добыть: ' + what); return; }
      setTask('добывает: ' + r.label);
      await mineTask(id, r.names, parseInt(cnt, 10) || r.def, r.label);
      return;
    }
    case 'craft': {
      const entry = CRAFTS.find(([re]) => re.test(arg.toLowerCase()));
      if (!entry) { await say('Не умею крафтить: ' + arg); return; }
      setTask('крафтит');
      const made = await tryCraft(entry[1]);
      await say(made ? `Сделано: ${made}.` : 'Не хватает материалов для этого.');
      return;
    }
    case 'build': {
      const kind = kindFrom(arg);
      if (!kind) { await say('Не умею строить: ' + arg); return; }
      await buildTask(id, kind, user, parseInt((arg.match(/(\d+)/) || [])[1], 10) || 0, !!shared);
      return;
    }
    case 'attack': {
      setTask('сражается'); guard = true;
      const k = await fightTask(id, mobMatcher(arg));
      if (id === taskId) await say(k ? `Победа! Врагов повержено: ${k}.` : 'Врагов поблизости не вижу.');
      return;
    }
    case 'hunt': await huntTask(id, arg); return;
    case 'equip': await equipGear(); return;
    case 'eat': await eatNow(); return;
    case 'sleep': await sleepTask(); return;
    case 'inventory': await say(invText()); return;
    case 'say': await say(arg); return;
    default: return;
  }
}

// Самостоятельная цель: цикл «посмотреть -> спланировать шаг -> выполнить», до 12 шагов
function startGoal(user, goalText) {
  stopAll();
  const id = taskId;
  setTask('цель: ' + goalText.slice(0, 40));
  say('Занимаюсь этим сама. Скажи «стоп», если надо остановиться.');
  (async () => {
    const done = [];
    const shared = sharedCmd;
    for (let step = 0; step < 12 && id === taskId; step++) {
      const reply = await llm([
        { role: 'system', content: personaText(user) + TAG_HELP + describe() },
        { role: 'user', content: `Цель: ${goalText}\nУже сделано: ${done.join('; ') || 'ничего'}\nВыбери СЛЕДУЮЩИЙ шаг: 1-3 тега. Если цель достигнута, напиши [[done]].` }
      ]);
      const { clean, tags } = parseTags(reply);
      if (clean && step === 0) await say(clean);
      if (!tags.length || tags.some(t => t.toLowerCase() === 'done')) break;
      for (const t of tags) {
        if (id !== taskId) return;
        try { await execTag(id, user, t, shared); } catch (e) { console.log('[цель]', e.message); }
        done.push(t);
      }
    }
    if (id === taskId) { setTask('ничего'); await say('Закончила. Что дальше?'); }
  })().catch(e => console.log('[цель]', e.message));
}

// ---------------- Движение ----------------
function stopAll() {
  taskId++;
  task = 'ничего';
  try { bot.pathfinder.setGoal(null); bot.clearControlStates(); } catch { }
}

async function goTo(goal, ms = 25000) {
  let timer;
  try {
    await Promise.race([
      bot.pathfinder.goto(goal),
      new Promise((_, rej) => { timer = setTimeout(() => rej(new Error('слишком долго иду')), ms); })
    ]);
  } catch (e) { try { bot.pathfinder.setGoal(null); } catch { } throw e; }
  finally { clearTimeout(timer); }
}

function follow(user) {
  const p = bot.players[user];
  if (!p || !p.entity) { say('Я тебя не вижу, подойди ближе.'); return; }
  stopAll();
  bot.pathfinder.setGoal(new goals.GoalFollow(p.entity, 2), true);
  setTask('идёт за ' + user);
  say('Иду за тобой.');
}

function come(user) {
  const p = bot.players[user];
  if (!p || !p.entity) { say('Я тебя не вижу, подойди ближе.'); return; }
  stopAll();
  const pos = p.entity.position;
  bot.pathfinder.setGoal(new goals.GoalNear(pos.x, pos.y, pos.z, 2));
  setTask('идёт к ' + user);
  say('Иду к тебе.');
}

// ---------------- Добыча ----------------
function startMine(text) {
  const r = findResource(text || '');
  if (!r) return false;
  const n = parseInt((String(text).match(/(\d+)/) || [])[1], 10);
  stopAll();
  const id = taskId;
  setTask('добывает: ' + r.label);
  say(`Добываю: ${r.label}.`);
  mineTask(id, r.names, n || r.def, r.label).catch(e => console.log('[добыча]', e.message));
  return true;
}

async function collectDrops() {
  await sleep(400);
  const it = bot.nearestEntity(e => e.name === 'item' && e.position.distanceTo(bot.entity.position) < 7);
  if (!it) return;
  try { await goTo(new goals.GoalNear(it.position.x, it.position.y, it.position.z, 0.5), 6000); } catch { }
}

async function equipBestTool(block) {
  try {
    const tool = bot.pathfinder.bestHarvestTool(block);
    if (tool) await bot.equip(tool, 'hand');
  } catch { }
}

async function mineTask(id, names, count, label) {
  const ids = names.map(n => bot.registry.blocksByName[n]).filter(Boolean).map(b => b.id);
  if (!ids.length) { await say('Не знаю такой блок в этой версии.'); return; }
  let got = 0, fails = 0, triedCraft = false;
  while (got < count && id === taskId) {
    const block = bot.findBlock({ matching: ids, maxDistance: 64 });
    if (!block) { await say(`Не вижу рядом: ${label}. Добыто: ${got}.`); return; }
    try {
      const p = block.position;
      await goTo(new goals.GoalGetToBlock(p.x, p.y, p.z));
      if (id !== taskId) return;
      await equipBestTool(block);
      let held = bot.heldItem ? bot.heldItem.type : null;
      if (!block.canHarvest(held)) {
        if (!triedCraft) {
          triedCraft = true;
          await say('Нужна кирка, попробую сделать.');
          await tryCraft(tier('pickaxe'));
          await equipBestTool(block);
          held = bot.heldItem ? bot.heldItem.type : null;
        }
        if (!block.canHarvest(held)) { await say('Мне нечем это копать. Нужен инструмент получше.'); return; }
      }
      await bot.dig(block);
      got++;
      await collectDrops();
    } catch (e) {
      console.log('[копание]', e.message);
      if (++fails > 4) { await say('Что-то не получается добраться. Останавливаюсь.'); return; }
    }
  }
  if (id === taskId) { setTask('ничего'); await say(`Готово! Добыто: ${got} (${label}).`); }
}

// ---------------- Крафт ----------------
const findTable = () => {
  const t = bot.registry.blocksByName.crafting_table;
  return t ? bot.findBlock({ matching: t.id, maxDistance: 6 }) : null;
};

async function makePlanks(n) {
  const log = bot.inventory.items().find(i => i.name.endsWith('_log'));
  if (!log) return false;
  const planks = bot.registry.itemsByName[log.name.replace('_log', '_planks')];
  if (!planks) return false;
  const rec = bot.recipesFor(planks.id, null, 1, null)[0];
  if (!rec) return false;
  try { await bot.craft(rec, Math.max(1, Math.ceil(n / 4)), null); return true; } catch { return false; }
}

async function makeSticks() {
  const st = bot.registry.itemsByName.stick;
  const rec = st && bot.recipesFor(st.id, null, 1, null)[0];
  if (!rec) return false;
  try { await bot.craft(rec, 1, null); return true; } catch { return false; }
}

async function placeNearby(item) {
  await bot.equip(item, 'hand');
  const base = bot.entity.position.floored();
  for (const [dx, dz] of [[1, 0], [-1, 0], [0, 1], [0, -1]]) {
    const ref = bot.blockAt(base.offset(dx, -1, dz));
    const above = bot.blockAt(base.offset(dx, 0, dz));
    if (ref && ref.boundingBox === 'block' && above && above.name === 'air') {
      try { await bot.placeBlock(ref, new Vec3(0, 1, 0)); return true; } catch { }
    }
  }
  return false;
}

async function ensureTable() {
  let t = findTable();
  if (t) return t;
  let it = bot.inventory.items().find(i => i.name === 'crafting_table');
  if (!it) {
    await makePlanks(4);
    const ct = bot.registry.itemsByName.crafting_table;
    const rec = ct && bot.recipesFor(ct.id, null, 1, null)[0];
    if (!rec) return null;
    try { await bot.craft(rec, 1, null); } catch { return null; }
    it = bot.inventory.items().find(i => i.name === 'crafting_table');
  }
  if (!it) return null;
  await placeNearby(it);
  return findTable();
}

async function tryCraft(names) {
  const items = names.map(n => bot.registry.itemsByName[n]).filter(Boolean);
  const attempt = async (table) => {
    for (const it of items) {
      const rec = bot.recipesFor(it.id, null, 1, table)[0];
      if (rec) { await bot.craft(rec, 1, table); return it.name; }
    }
    return null;
  };
  try {
    let done = await attempt(findTable());
    if (done) return done;
    await makePlanks(8); await makeSticks();
    const table = await ensureTable();
    return await attempt(table || findTable());
  } catch (e) { console.log('[крафт]', e.message); return null; }
}

function craftTask(spec) {
  const entry = CRAFTS.find(([re]) => re.test(String(spec).toLowerCase()));
  if (!entry) return false;
  stopAll();
  const id = taskId;
  (async () => {
    setTask('крафтит');
    const made = await tryCraft(entry[1]);
    if (id !== taskId) return;
    setTask('ничего');
    await say(made ? `Готово, сделала: ${made}.` : 'Не хватает материалов для этого. Принеси дерево, камень или скажи «добудь дерево».');
  })().catch(e => console.log('[крафт]', e.message));
  return true;
}

// ---------------- Дать предмет, еда, сон ----------------
const GIVE = [
  [/(дерев|бревн)/, n => n.endsWith('_log')], [/доск/, n => n.endsWith('_planks')],
  [/камн|камен|булыж/, n => n === 'cobblestone' || n === 'stone'], [/(уголь|угл|угол|coal)/, n => n === 'coal'],
  [/желез/, n => n === 'iron_ingot' || n === 'raw_iron'], [/алмаз/, n => n === 'diamond'],
  [/палк/, n => n === 'stick'], [/еду|еда|хлеб/, n => !!bot.registry.foodsByName[n]]
];

async function giveTask(user, countStr, what) {
  const p = bot.players[user];
  if (!p || !p.entity) { await say('Не вижу тебя, подойди ближе.'); return; }
  const rule = GIVE.find(([re]) => re.test(what));
  const word = what.trim().split(/\s+/)[0];
  const item = bot.inventory.items().find(i => (rule ? rule[1](i.name) : i.name.includes(word) || (i.displayName || '').toLowerCase().includes(word)));
  if (!item) { await say('У меня такого нет.'); return; }
  stopAll();
  try {
    const pos = p.entity.position;
    await goTo(new goals.GoalNear(pos.x, pos.y, pos.z, 2), 15000);
    await bot.lookAt(p.entity.position.offset(0, 1.5, 0));
    await bot.toss(item.type, null, Math.min(parseInt(countStr, 10) || item.count, item.count));
    await say('Держи.');
  } catch (e) { await say('Не получилось отдать: ' + e.message); }
}

async function eatNow() {
  if (eating) return;
  const foods = bot.registry.foodsByName;
  const item = bot.inventory.items().find(i => foods[i.name]);
  if (!item) { await say('Мне нечего есть.'); return; }
  eating = true;
  try { await bot.equip(item, 'hand'); await bot.consume(); } catch { } finally { eating = false; }
}

function onHealth() { if (bot.food < 14 && !eating) eatNow(); }

async function sleepTask() {
  const ids = Object.values(bot.registry.blocksByName).filter(b => b.name.endsWith('_bed')).map(b => b.id);
  const bed = bot.findBlock({ matching: ids, maxDistance: 32 });
  if (!bed) { await say('Не вижу кровать рядом.'); return; }
  if (bot.time && bot.time.isDay) { await say('Сейчас день, спать рано.'); return; }
  try {
    stopAll();
    setTask('идёт спать');
    await goTo(new goals.GoalGetToBlock(bed.position.x, bed.position.y, bed.position.z));
    await bot.sleep(bed);
    await say('Сплю...');
  } catch (e) { await say('Не получилось лечь спать: ' + e.message); }
}

// ---------------- Защита от мобов ----------------
const HOSTILE = new Set(['zombie', 'skeleton', 'spider', 'cave_spider', 'husk', 'drowned', 'stray', 'witch', 'pillager', 'vindicator', 'phantom', 'slime', 'zombie_villager', 'blaze']);

function guardTick() {
  if (!bot || !bot.entity || !guard || task === 'сражается') return;
  const pos = bot.entity.position;
  const mob = bot.nearestEntity(e =>
    e.position && e.position.distanceTo(pos) < 4 &&
    e.name !== 'creeper' && e.name !== 'enderman' &&
    (e.type === 'hostile' || HOSTILE.has(e.name)));
  const creeper = bot.nearestEntity(e => e.name === 'creeper' && e.position.distanceTo(pos) < 6);
  if (creeper && Date.now() - warnedCreeper > 15000) { warnedCreeper = Date.now(); say('Крипер рядом! Осторожно!'); }
  if (!mob || Date.now() - lastHit < 600) return;
  const sword = bot.inventory.items().find(i => i.name.endsWith('_sword'));
  if (sword && (!bot.heldItem || bot.heldItem.type !== sword.type)) bot.equip(sword, 'hand').catch(() => { });
  bot.lookAt(mob.position.offset(0, (mob.height || 1.6) * 0.9, 0), true).catch(() => { });
  bot.attack(mob);
  lastHit = Date.now();
}

// ---------------- Бой ----------------
// Игроков бот не атакует никогда: только мобов.
function mobMatcher(word) {
  const w = String(word || '').toLowerCase();
  const table = [
    [/зомби/, ['zombie', 'husk', 'drowned', 'zombie_villager']], [/скелет/, ['skeleton', 'stray', 'bogged']],
    [/паук|паучих/, ['spider', 'cave_spider']], [/крипер|крепер/, ['creeper']], [/ведьм/, ['witch']],
    [/слайм|слизн/, ['slime']], [/коров/, ['cow']], [/свин/, ['pig']], [/овц|овец/, ['sheep']], [/куриц|кур/, ['chicken']]
  ];
  for (const [re, names] of table) if (re.test(w)) return e => e.type !== 'player' && names.includes(e.name);
  if (/(животн|еда|еду)/.test(w)) return e => e.type !== 'player' && ['cow', 'pig', 'sheep', 'chicken'].includes(e.name);
  return e => e.type !== 'player' && e.name !== 'creeper' && e.name !== 'enderman' && (e.type === 'hostile' || HOSTILE.has(e.name));
}

const rankOf = (name, order) => { const i = order.findIndex(m => name.startsWith(m + '_')); return i < 0 ? 99 : i; };

async function equipGear() {
  const WEAPON = ['netherite', 'diamond', 'iron', 'stone', 'golden', 'wooden'];
  const ARMOR = ['netherite', 'diamond', 'iron', 'chainmail', 'golden', 'leather', 'turtle'];
  const slots = { helmet: 'head', chestplate: 'torso', leggings: 'legs', boots: 'feet' };
  for (const [piece, slot] of Object.entries(slots)) {
    const best = bot.inventory.items().filter(i => i.name.endsWith('_' + piece))
      .sort((a, b) => rankOf(a.name, ARMOR) - rankOf(b.name, ARMOR))[0];
    if (best) { try { await bot.equip(best, slot); } catch { } }
  }
  const items = bot.inventory.items();
  const weapon = items.filter(i => i.name.endsWith('_sword')).sort((a, b) => rankOf(a.name, WEAPON) - rankOf(b.name, WEAPON))[0]
    || items.filter(i => i.name.endsWith('_axe')).sort((a, b) => rankOf(a.name, WEAPON) - rankOf(b.name, WEAPON))[0];
  if (weapon) { try { await bot.equip(weapon, 'hand'); } catch { } }
}

// Бой: подойти к ближайшему подходящему мобу и бить с задержкой. Возвращает число побеждённых.
async function fightTask(id, match, maxMs = 90000) {
  await equipGear();
  setTask('сражается');
  const t0 = Date.now();
  let kills = 0;
  while (id === taskId && Date.now() - t0 < maxMs) {
    if (bot.health < 7) {
      await say('Мне плохо, отступаю и ем!');
      try { bot.pathfinder.setGoal(null); } catch { }
      await eatNow();
      await sleep(3000);
      if (bot.health < 7) break;
    }
    const me = bot.entity.position;
    const target = bot.nearestEntity(e => e.position && e.position.distanceTo(me) < 24 && match(e));
    if (!target) break;
    const d = target.position.distanceTo(me);
    if (d > 3) {
      bot.pathfinder.setGoal(new goals.GoalFollow(target, 2), true);
    } else {
      bot.pathfinder.setGoal(null);
      try { await bot.lookAt(target.position.offset(0, (target.height || 1.6) * 0.9, 0), true); } catch { }
      if (Date.now() - lastHit > 600) { bot.attack(target); lastHit = Date.now(); }
    }
    await sleep(150);
    if (!bot.entities[target.id]) kills++;
  }
  try { bot.pathfinder.setGoal(null); } catch { }
  return kills;
}

async function huntTask(id, what) {
  setTask('охотится');
  const kills = await fightTask(id, mobMatcher(what || 'животное'), 60000);
  if (id !== taskId) return;
  await collectDrops();
  await eatNow();
  setTask('ничего');
  await say(kills ? `Поохотилась: ${kills}.` : 'Животных поблизости не вижу.');
}

// ---------------- Построение (армия) ----------------
async function formation(id, user, shape) {
  setTask('в строю: ' + (shape === 'circle' ? 'круг' : shape === 'column' ? 'колонна' : 'шеренга'));
  const n = cfg.squadSize || 1, i = cfg.squadIndex || 0;
  while (id === taskId) {
    const p = bot.players[user];
    const e = p && p.entity;
    if (!e) { await sleep(1000); continue; }
    const yaw = e.yaw || 0;
    const fwd = [-Math.sin(yaw), -Math.cos(yaw)], right = [Math.cos(yaw), -Math.sin(yaw)];
    let off;
    if (shape === 'circle') { const a = (2 * Math.PI * i) / n; off = [Math.cos(a) * 4, Math.sin(a) * 4]; }
    else if (shape === 'column') off = [-fwd[0] * (2 + i * 1.5), -fwd[1] * (2 + i * 1.5)];
    else { const k = i - (n - 1) / 2; off = [fwd[0] * 3 + right[0] * k * 2, fwd[1] * 3 + right[1] * k * 2]; }
    try { bot.pathfinder.setGoal(new goals.GoalNear(e.position.x + off[0], e.position.y, e.position.z + off[1], 1)); } catch { }
    await sleep(1000);
  }
}

// ---------------- Строительство ----------------
function kindFrom(text) {
  const t = String(text).toLowerCase();
  if (/(дом|хижин|избушк|убежищ|бункер|особняк|вилл|коттедж)/.test(t)) {
    if (/(больш|огромн|особняк|вилл|просторн)/.test(t)) return 'bighouse';
    if (/(маленьк|небольш|хижин|избушк)/.test(t)) return 'hut';
    return 'house';
  }
  if (/башн/.test(t)) return 'tower';
  if (/(стен|забор)/.test(t)) return 'wall';
  if (/(платформ|площадк)/.test(t)) return 'platform';
  if (/мост/.test(t)) return 'bridge';
  if (/(крепост|форт|замок)/.test(t)) return 'fort';
  return null;
}

// Дом: стены с дверью спереди и окнами, крыша плоская или ступенчатая «пирамидой»
const HOUSES = { hut: [5, 4, 3, false], house: [5, 5, 3, true], bighouse: [7, 9, 4, true] };

// Блоки чертежа: [x, y, z, тег]; тег wall | roof | window (окна со стеклом только в творческом режиме)
function houseBlocks(W, D, H, pyramid, glass) {
  const out = [];
  const add = (x, y, z, t) => out.push([x, y, z, t || 'wall']);
  const hw = Math.floor(W / 2), midZ = Math.floor(D / 2);
  const wz = D >= 8 ? [Math.floor(D / 3), D - 1 - Math.floor(D / 3)] : [midZ];
  for (let y = 0; y < H; y++) for (let z = 0; z < D; z++) for (let x = -hw; x <= hw; x++) {
    const edge = x === -hw || x === hw || z === 0 || z === D - 1;
    if (!edge) continue;
    if (x === 0 && z === 0 && y < 2) continue;                                   // дверной проём
    const win = y === 1 && ((Math.abs(x) === hw && wz.includes(z)) || (z === D - 1 && x === 0));
    if (win) { if (glass) add(x, y, z, 'window'); continue; }
    add(x, y, z, 'wall');
  }
  if (pyramid) {
    for (let k = 0; ; k++) {
      const x0 = -hw + k, x1 = hw - k, z0 = k, z1 = D - 1 - k;
      if (x0 > x1 || z0 > z1) break;
      for (let z = z0; z <= z1; z++) for (let x = x0; x <= x1; x++) add(x, H + k, z, 'roof');
    }
  } else {
    for (let z = 0; z < D; z++) for (let x = -hw; x <= hw; x++) add(x, H, z, 'roof');
  }
  return out;
}

function localBlocks(kind, size, glass) {
  if (HOUSES[kind]) { const [W, D, H, pyr] = HOUSES[kind]; return houseBlocks(W, D, H, pyr, glass); }
  const out = [];
  const add = (x, y, z) => out.push([x, y, z, 'wall']);
  if (kind === 'tower') {
    const H = size > 3 ? Math.min(size, 20) : 8;
    for (let y = 0; y <= H; y++) for (let z = 0; z <= 2; z++) for (let x = -1; x <= 1; x++) {
      if (y === H) { add(x, y, z); continue; }
      if (x === 0 && z === 1) continue;
      if (x === 0 && z === 0 && y < 2) continue;
      add(x, y, z);
    }
  } else if (kind === 'wall') {
    const len = size > 1 ? Math.min(size, 30) : 9, half = Math.floor(len / 2);
    for (let y = 0; y < 3; y++) for (let x = -half; x < len - half; x++) add(x, y, 0);
  } else if (kind === 'platform') {
    for (let z = 0; z < 5; z++) for (let x = -2; x <= 2; x++) add(x, 0, z);
  } else if (kind === 'bridge') {
    const len = size > 1 ? Math.min(size, 40) : 10;
    for (let z = 0; z < len; z++) add(0, -1, z);
  } else if (kind === 'fort') {
    for (let y = 0; y <= 4; y++) for (let z = 0; z < 9; z++) for (let x = -4; x <= 4; x++) {
      const edge = x === -4 || x === 4 || z === 0 || z === 8;
      if (!edge) continue;
      if (y === 4 && (x + z) % 2 !== 0) continue;
      if (x === 0 && z === 0 && y < 2) continue;
      add(x, y, z);
    }
  }
  return out;
}

function cardinal(yaw) {
  const fx = -Math.sin(yaw), fz = -Math.cos(yaw);
  return Math.abs(fx) > Math.abs(fz) ? [Math.sign(fx), 0] : [0, Math.sign(fz)];
}

function blueprint(kind, user, size, glass) {
  const p = bot.players[user];
  const e = p && p.entity;
  const base = e ? e.position : bot.entity.position;
  const yaw = e ? e.yaw : bot.entity.yaw;
  const [f0, f1] = cardinal(yaw || 0);
  const r0 = -f1, r1 = f0;
  const ox = Math.floor(base.x) + f0 * 3, oy = Math.floor(base.y), oz = Math.floor(base.z) + f1 * 3;
  const names = { hut: 'хижину', house: 'дом', bighouse: 'большой дом', tower: 'башню', wall: 'стену', platform: 'платформу', bridge: 'мост', fort: 'крепость' };
  const local = localBlocks(kind, size, glass);
  if (!local.length) return null;
  const W3 = (x, y, z) => new Vec3(ox + r0 * x + f0 * z, oy + y, oz + r1 * x + f1 * z);
  const bp = { name: names[kind], kind, items: local.map(([x, y, z, tag]) => ({ p: W3(x, y, z), tag })), door: null, out: null, furniture: null, torches: null };
  if (HOUSES[kind]) {
    const [W, D] = HOUSES[kind];
    const hw = Math.floor(W / 2);
    bp.door = W3(0, 0, 0);
    bp.out = W3(0, 0, -2);                                   // место снаружи, откуда ставим дверь
    bp.furniture = { table: W3(-(hw - 1), 0, D - 2), chest: W3(hw - 1, 0, D - 2) };
    bp.torches = [W3(-(hw - 1), 0, 1), W3(hw - 1, 0, 1)];
  }
  return bp;
}

// Раздача работы армии: каждому достаётся кусок КАЖДОГО слоя, так все работают рядом друг с другом
// и поднимаются вверх вместе (никто не ждёт опору, которой нет)
function shareOf(items, n, idx) {
  if (n <= 1) return items.slice();
  const layers = new Map();
  for (const it of items) { const y = it.p.y; if (!layers.has(y)) layers.set(y, []); layers.get(y).push(it); }
  const out = [];
  for (const y of [...layers.keys()].sort((a, b) => a - b)) {
    const arr = layers.get(y), L = arr.length;
    out.push(...arr.slice(Math.floor((idx * L) / n), Math.floor(((idx + 1) * L) / n)));
  }
  return out;
}

// Порядок: слой за слоем снизу вверх, внутри слоя ближайший блок следующим (меньше беготни)
function orderLayers(items, from) {
  const layers = new Map();
  for (const it of items) { const y = it.p.y; if (!layers.has(y)) layers.set(y, []); layers.get(y).push(it); }
  const out = [];
  let cur = from;
  for (const y of [...layers.keys()].sort((a, b) => a - b)) {
    const rest = layers.get(y);
    while (rest.length) {
      let bi = 0, bd = Infinity;
      for (let i = 0; i < rest.length; i++) { const d = cur.distanceTo(rest[i].p); if (d < bd) { bd = d; bi = i; } }
      const [nx] = rest.splice(bi, 1);
      out.push(nx); cur = nx.p;
    }
  }
  return out;
}

const BUILD_PREF = [/_planks$/, /^cobblestone$/, /^stone$/, /^stone_bricks$/, /^cobbled_deepslate$/, /^sandstone$/, /^dirt$/, /^netherrack$/, /_log$/];
const pickBuildItem = () => { const items = bot.inventory.items(); for (const re of BUILD_PREF) { const it = items.find(i => re.test(i.name)); if (it) return it; } return null; };
const isCreative = () => !!(bot.game && bot.game.gameMode === 'creative' && bot.creative);

// ----- творческий режим: ресурсы из меню и полёт -----
let ItemClass = null;
const CREATIVE_SLOT = { wall: 36, roof: 37, window: 38, table: 39, chest: 40, door: 41, torch: 42 };

async function creativeGive(name, count = 64, slot = 36) {
  const def = bot.registry.itemsByName[name];
  if (!def) return false;
  if (!ItemClass) {
    const dir = path.dirname(require.resolve('mineflayer'));
    ItemClass = require(require.resolve('prismarine-item', { paths: [dir] }))(bot.registry);
  }
  await bot.creative.setInventorySlot(slot, new ItemClass(def.id, count));
  await sleep(150);
  return true;
}

// Материал по типу блока: стены, крыша и стекло берутся из творческого меню (в творческом режиме не расходуются)
async function creativeStock(tag) {
  const want = tag === 'window' ? 'glass' : tag === 'roof' ? 'spruce_planks' : 'oak_planks';
  let it = bot.inventory.items().find(i => i.name === want);
  if (!it) { await creativeGive(want, 64, CREATIVE_SLOT[tag] || 36); it = bot.inventory.items().find(i => i.name === want); }
  return it || null;
}

let flying = false;
let buildTopY = 0;   // верхняя точка стройки: на этой высоте безопасно пролетать над стенами
async function startFly() { if (!flying && isCreative()) { try { await bot.creative.startFlying(); flying = true; } catch { } } }
async function stopFly() { if (flying) { try { bot.creative.stopFlying(); } catch { } flying = false; } }

async function flyTo(v, ms = 7000) {
  let timer;
  try {
    await Promise.race([
      bot.creative.flyTo(v),
      new Promise((_, rej) => { timer = setTimeout(() => rej(new Error('долго лечу')), ms); })
    ]);
    return true;
  } catch { return false; } finally { clearTimeout(timer); }
}

// Подлетает к точке над блоком. Издалека: сначала вверх над постройкой, потом по воздуху, потом вниз (не врезаемся в стены).
async function flyNear(pos, up = 2) {
  await startFly();
  const me = bot.entity.position;
  const target = new Vec3(pos.x + 0.5, pos.y + up, pos.z + 0.5);
  const horiz = Math.hypot(target.x - me.x, target.z - me.z);
  if (horiz > 3 && buildTopY && me.y < buildTopY - 0.5) {
    await flyTo(new Vec3(me.x, buildTopY, me.z));
    if (!(await flyTo(new Vec3(target.x, buildTopY, target.z)))) return false;
  }
  return await flyTo(target);
}

// ----- движение к месту установки -----
const FACES = [new Vec3(0, -1, 0), new Vec3(1, 0, 0), new Vec3(-1, 0, 0), new Vec3(0, 0, 1), new Vec3(0, 0, -1), new Vec3(0, 1, 0)];
const inReach = pos => bot.entity.position.offset(0, 1.62, 0).distanceTo(pos.offset(0.5, 0.5, 0.5)) <= 4.3;

// Подходит (или подлетает) так, чтобы блок был в досягаемости. Всегда двигается сама: на месте не стоит.
async function moveInReach(pos) {
  if (inReach(pos)) return true;
  if (isCreative()) { await flyNear(pos, 2); return inReach(pos); }
  try { await goTo(new goals.GoalNear(pos.x, pos.y, pos.z, 2), 20000); } catch { }
  return inReach(pos);
}

async function stepAside(pos) {
  const f = bot.entity.position.floored();
  if (f.x === pos.x && f.z === pos.z && (f.y === pos.y || f.y === pos.y - 1)) {   // стоим внутри будущего блока
    for (const [dx, dz] of [[3, 0], [-3, 0], [0, 3], [0, -3]]) {
      try { await goTo(new goals.GoalNear(pos.x + dx, pos.y, pos.z + dz, 1), 8000); return; } catch { }
    }
  }
}

async function equipIfNeeded(item) {
  if (!bot.heldItem || bot.heldItem.type !== item.type) await bot.equip(item, 'hand');
}

// true = поставила, 'skip' = место занято, false = пока нет опоры или не достать
async function placeAt(pos, item) {
  const target = bot.blockAt(pos);
  if (!target) return false;
  if (target.boundingBox !== 'empty') return 'skip';
  // опора: ближайший к нам соседний твёрдый блок; нет опоры, значит рано, никуда не идём
  let ref = null, face = null, best = Infinity;
  for (const f of FACES) {
    const r = bot.blockAt(pos.plus(f));
    if (r && r.boundingBox === 'block') {
      const d = bot.entity.position.distanceTo(r.position.offset(0.5, 0.5, 0.5));
      if (d < best) { best = d; ref = r; face = f; }
    }
  }
  if (!ref) return false;
  try {
    if (!(await moveInReach(pos))) return false;
    await stepAside(pos);
    await equipIfNeeded(item);
    await bot.placeBlock(ref, face.scaled(-1));
    return true;
  } catch (e) { return false; }
}

const countItems = re => bot.inventory.items().filter(i => re.test(i.name)).reduce((a, i) => a + i.count, 0);
const planksCount = () => countItems(/_planks$/);
const stoneCount = () => countItems(/^(cobblestone|stone|stone_bricks|cobbled_deepslate|sandstone|dirt|netherrack)$/);
const logsCount = () => countItems(/_log$/);

// Выживание: собирает материалы сама (рубит деревья, делает доски). В творческом режиме не нужно.
async function ensureMaterials(id, need) {
  if (isCreative()) return true;
  for (let round = 0; round < 8 && id === taskId; round++) {
    let guardN = 0;
    while (id === taskId && planksCount() + stoneCount() < need && logsCount() > 0 && guardN++ < 60) {
      if (!(await makePlanks(4))) break;
    }
    const have = planksCount() + stoneCount();
    if (have >= need) return true;
    const logs = Math.min(40, Math.ceil((need - have) / 4) + 1);
    await say(`Не хватает материалов (${have} из ${need}). Иду рубить дерево: ${logs} шт.`);
    setTask('добывает дерево для стройки');
    const before = logsCount();
    await mineTask(id, LOGS, logs, 'дерево');
    if (id !== taskId) return false;
    if (logsCount() <= before) { await say('Деревьев рядом не нашла. Принеси дерево или встань рядом с лесом.'); return false; }
  }
  return planksCount() + stoneCount() >= need * 0.9;
}

// Выживание: чтобы доставать до высоких блоков, разрешаем pathfinder'у забираться «столбиком» из досок
function enableScaffold() {
  try {
    const mv = bot.pathfinder.movements;
    if (!mv) return null;
    const prev = { tower: mv.allow1by1towers, scaf: (mv.scafoldingBlocks || []).slice() };
    mv.allow1by1towers = true;
    if (!mv.scafoldingBlocks) mv.scafoldingBlocks = [];
    for (const [n, def] of Object.entries(bot.registry.itemsByName)) {
      if (n.endsWith('_planks') && !mv.scafoldingBlocks.includes(def.id)) mv.scafoldingBlocks.push(def.id);
    }
    return prev;
  } catch { return null; }
}
function restoreScaffold(prev) {
  try {
    const mv = bot.pathfinder.movements;
    if (!mv || !prev) return;
    mv.allow1by1towers = prev.tower;
    mv.scafoldingBlocks = prev.scaf;
  } catch { }
}

// Что ещё не построено: клетки чертежа, где пока пусто. Состояние мира общее для всех ботов.
const cellKey = p => `${p.x},${p.y},${p.z}`;
const missingItems = bp => bp.items.filter(it => { const b = bot.blockAt(it.p); return !!b && b.boundingBox === 'empty'; });

// Порядок: снизу вверх; на каждом слое сначала свои блоки, потом чужие (помогаем); ближайший к нам первым
function orderForWork(missing, mineKeys, from) {
  const layers = new Map();
  for (const it of missing) { const y = it.p.y; if (!layers.has(y)) layers.set(y, []); layers.get(y).push(it); }
  const out = [];
  let cur = from;
  for (const y of [...layers.keys()].sort((a, b) => a - b)) {
    const arr = layers.get(y);
    for (const group of [arr.filter(it => mineKeys.has(cellKey(it.p))), arr.filter(it => !mineKeys.has(cellKey(it.p)))]) {
      const rest = group.slice();
      while (rest.length) {
        let bi = 0, bd = Infinity;
        for (let k = 0; k < rest.length; k++) { const d = cur.distanceTo(rest[k].p); if (d < bd) { bd = d; bi = k; } }
        const [nx] = rest.splice(bi, 1);
        out.push(nx); cur = nx.p;
      }
    }
  }
  return out;
}

// ----- обстановка дома -----
const DOORS = ['oak_door', 'spruce_door', 'birch_door', 'jungle_door', 'acacia_door', 'dark_oak_door', 'mangrove_door', 'cherry_door', 'pale_oak_door'];

// Творческий режим: предмет берётся из меню. Выживание: крафтим из досок.
async function placeNamed(id, names, pos, slotKey) {
  if (id !== taskId) return false;
  let made = null;
  if (isCreative()) {
    const name = names.find(n => bot.registry.itemsByName[n]);
    if (!name) return false;
    await creativeGive(name, 1, CREATIVE_SLOT[slotKey]);
    made = name;
  } else made = await tryCraft(names);
  if (!made) return false;
  const it = bot.inventory.items().find(i => i.name === made);
  return !!it && (await placeAt(pos, it)) === true;
}

// Верстак, сундук и факелы внутри (пока крыши нет, а дверной проём открыт)
async function furnishInterior(id, bp) {
  setTask('обставляет дом');
  const t = await placeNamed(id, ['crafting_table'], bp.furniture.table, 'table');
  const c = await placeNamed(id, ['chest'], bp.furniture.chest, 'chest');
  let torches = 0;
  if (isCreative() || countItems(/^torch$/) >= 2) {
    for (const tp of bp.torches || []) if (await placeNamed(id, ['torch'], tp, 'torch')) torches++;
  }
  const parts = [t && 'верстак', c && 'сундук', torches && 'факелы'].filter(Boolean);
  if (parts.length) await say(`Внутри поставила: ${parts.join(', ')}.`);
}

// Дверь последней, стоя снаружи
async function placeDoor(id, bp) {
  if (isCreative()) await flyNear(bp.out, 1);
  else { try { await goTo(new goals.GoalNear(bp.out.x, bp.out.y, bp.out.z, 1), 20000); } catch { } }
  const d = await placeNamed(id, DOORS, bp.door, 'door');
  if (d) await say('Дверь поставила.');
}

const interiorPlaced = bp => {
  if (!bp.furniture) return true;
  const t = bot.blockAt(bp.furniture.table), c = bot.blockAt(bp.furniture.chest);
  return !!t && !!c && t.boundingBox !== 'empty' && c.boundingBox !== 'empty';
};

// Стройка. Каждый берётся за «свои» блоки, но когда они кончились или нет опоры, достраивает чужие:
// мир общий, поэтому никто не стоит без дела и не ждёт других.
async function buildTask(id, kind, user, size, shared) {
  const creative = isCreative();
  const bp = blueprint(kind, user, size, creative);
  if (!bp) { await say('Не умею строить такое. Умею: дом (маленький, обычный, большой), башню, стену, платформу, мост, крепость.'); return; }
  const n = shared ? (cfg.squadSize || 1) : 1, idx = shared ? (cfg.squadIndex || 0) : 0;
  const mineKeys = new Set(shareOf(bp.items, n, idx).map(it => cellKey(it.p)));
  const furnisher = idx === 0 && !!bp.door;
  buildTopY = Math.max(...bp.items.map(it => it.p.y)) + 3;
  setTask(`строит: ${bp.name} (${bp.items.length} блоков)`);
  await say(n > 1 ? `Строим ${bp.name} вместе: моя часть ${mineKeys.size} блоков.` : `Строю ${bp.name}${creative ? ' (лечу и беру блоки из меню)' : ''}.`);
  let scaf = null;
  try {
    if (!creative) {
      if (!(await ensureMaterials(id, mineKeys.size + (furnisher ? 20 : 0) + 8))) { if (id === taskId) setTask('ничего'); return; }
      if (id !== taskId) return;
      scaf = enableScaffold();
    } else await startFly();

    let placed = 0, stall = 0, interiorDone = !furnisher || !bp.furniture, wallsDoneAt = 0;
    const deadline = Date.now() + 480000;
    while (id === taskId && Date.now() < deadline) {
      const missing = missingItems(bp);
      if (!missing.length) break;
      const wallsLeft = missing.filter(it => it.tag !== 'roof');
      if (!wallsLeft.length && !wallsDoneAt) wallsDoneAt = Date.now();
      if (furnisher && !interiorDone && !wallsLeft.length) { interiorDone = true; await furnishInterior(id, bp); continue; }
      // крышу начинаем, когда внутри уже есть верстак и сундук (или прошло 20 секунд: ждать дольше незачем)
      const roofReady = interiorPlaced(bp) || (wallsDoneAt && Date.now() - wallsDoneAt > 20000);
      const work = missing.filter(it => it.tag !== 'roof' || roofReady);
      setTask(`строит: ${bp.name}, осталось ${missing.length}`);

      let progress = 0;
      for (const it of orderForWork(work, mineKeys, bot.entity.position)) {
        if (id !== taskId) return;
        let item = creative ? await creativeStock(it.tag) : pickBuildItem();
        if (!item && !creative) {
          await ensureMaterials(id, Math.min(missing.length, 24));
          item = pickBuildItem();
        }
        if (!item) { await say('Материалы кончились. Скажи «добудь дерево» или принеси дерево или камень.'); setTask('ничего'); return; }
        const r = await placeAt(it.p, item);
        if (r === true) { placed++; progress++; }
      }
      if (progress) { stall = 0; continue; }
      // ничего не вышло (ждём опору): не стоим, а подходим к самому нижнему недостроенному блоку
      stall++;
      const low = orderForWork(work, mineKeys, bot.entity.position)[0];
      if (low && stall > 2) { try { await moveInReach(low.p); } catch { } }
      await sleep(400 + Math.random() * 400);
      if (stall >= 60) break;
    }
    if (id !== taskId) return;
    const left = missingItems(bp).length;
    if (furnisher && !left && bp.door) await placeDoor(id, bp);
    if (id !== taskId) return;
    setTask('ничего');
    await say(left ? `Поставила блоков: ${placed}, осталось незавершённых: ${left}.` : `Готово: ${bp.name}!${bp.door ? ' Заходите.' : ''}`);
  } finally { restoreScaffold(scaf); buildTopY = 0; await stopFly(); }
}

// ---------------- Семья: характер, злость, жизнь ----------------
const ownerEntity = () => { const p = cfg.owner && bot.players[cfg.owner]; return p && p.entity; };

const CANNED = {
  mother: [['Ты чего на меня уставился?', 'Не смотри так на меня!'], ['Эй! Хватит подглядывать за семьёй!', 'Я всё вижу, не подглядывай!'], ['Всё, я обиделась! Не подходи!']],
  son: [['Ты что, за мной следишь?', 'Чего смотришь?'], ['Мама! Он опять подглядывает!', 'Не смотри на меня!'], ['Я с тобой больше не играю!']],
  self: [['Хм, зачем ты за нами подглядываешь?', 'Я заметил твой взгляд.'], ['Слушай, это семейное дело. Не подглядывай!', 'Отвернись, пожалуйста.'], ['Всё, хватит. Мы уходим!']]
};

function sulkLine() {
  const l = ['Не хочу с тобой разговаривать!', 'Я обиделся, уйди!', 'Сначала извинись!', 'Отстань, ты подглядывал!'];
  return l[Math.floor(Math.random() * l.length)];
}

async function forgive() {
  anger = Math.max(0, anger - 50);
  sulkUntil = 0;
  try { bot.pathfinder.setGoal(null); } catch { }
  await say('Ладно, прощаю. Но больше не подглядывай!');
}

function onPeek(n) {
  if (cfg.role !== 'family') return;
  anger = Math.min(100, anger + (n || 40));
  lastAngerMsg = 0;
  console.log('(за мной подглядывают, злость ' + Math.round(anger) + ')');
}

// Подглядывание: игрок рядом и смотрит прямо на нас
function peekScore() {
  const o = ownerEntity();
  if (!o || !bot.entity) return 0;
  const eye = o.position.offset(0, 1.62, 0);
  const to = bot.entity.position.offset(0, 1.0, 0).minus(eye);
  const dist = to.norm();
  if (dist > 16 || dist < 0.5) return 0;
  const yaw = o.yaw || 0, pitch = o.pitch || 0;
  const dir = new Vec3(-Math.sin(yaw) * Math.cos(pitch), Math.sin(pitch), -Math.cos(yaw) * Math.cos(pitch));
  const looking = dir.dot(to) / dist > 0.96;   // примерно 16 градусов
  return looking ? (dist < 6 ? 10 : 6) : 0;
}

async function angerReact(lvl) {
  if (reacting) return;
  reacting = true;
  try {
    const o = ownerEntity();
    if (o) { try { await bot.lookAt(o.position.offset(0, 1.6, 0), true); } catch { } }
    if (lvl >= 2) {
      bot.setControlState('jump', true);
      setTimeout(() => { try { bot.setControlState('jump', false); } catch { } }, 350);
      try { bot.swingArm('right'); } catch { }
    }
    let line = '';
    try {
      line = (await llm([
        { role: 'system', content: personaText(cfg.owner || 'игрок') + ` Игрок подглядывает за вашей семьёй. Твой уровень злости ${lvl} из 3. Ответь ОДНОЙ короткой сердитой репликой до 80 символов, без тегов, оскорблений и мата.` },
        { role: 'user', content: 'Он стоит рядом и смотрит на тебя.' }
      ])).replace(/\[\[[^\]]*\]\]/g, '').slice(0, 160);
    } catch { }
    if (!line) { const c = CANNED[cfg.familyRole || 'self'][lvl - 1]; line = c[Math.floor(Math.random() * c.length)]; }
    await say(line);
    if (lvl === 3) { sulkUntil = Date.now() + 30000; anger = 55; }
  } finally { reacting = false; }
}

function familyTick() {
  if (!inGame || cfg.role !== 'family' || !bot.entity) return;
  const sc = peekScore();
  const idle = Date.now() - lastOwnerChat > 8000;   // если игрок говорит с нами, это не подглядывание
  anger = Math.max(0, Math.min(100, anger + (sc && idle ? sc : -2)));
  if (Date.now() < sulkUntil) {
    const o = ownerEntity();
    if (o) {
      const away = bot.entity.position.minus(o.position); away.y = 0;
      const nrm = away.norm() || 1;
      const tgt = bot.entity.position.plus(away.scaled(12 / nrm));
      try { bot.pathfinder.setGoal(new goals.GoalNear(tgt.x, tgt.y, tgt.z, 2)); } catch { }
    }
    return;
  }
  const lvl = anger >= 80 ? 3 : anger >= 50 ? 2 : anger >= 20 ? 1 : 0;
  if (lvl >= 1 && Date.now() - lastAngerMsg > (lvl === 3 ? 6000 : 9000)) { lastAngerMsg = Date.now(); angerReact(lvl); }
}

function familyLife() {
  if (!inGame || cfg.role !== 'family' || task !== 'ничего' || Date.now() < sulkUntil || !bot.entity) return;
  if (bot.pathfinder.goal) return;
  const fam = cfg.familyNames || {};
  const ent = n => { const p = bot.players[n]; return p && p.entity; };
  if (cfg.familyRole === 'son') {
    const t = ent(fam.mother) || ent(fam.self);
    if (t) bot.pathfinder.setGoal(new goals.GoalFollow(t, 3), true);
  } else if (cfg.familyRole === 'self') {
    const t = ownerEntity();
    if (t) bot.pathfinder.setGoal(new goals.GoalFollow(t, 4), true);
  } else if (home && bot.entity.position.distanceTo(home) > 10) {
    bot.pathfinder.setGoal(new goals.GoalNear(home.x, home.y, home.z, 3));
  }
}

async function famSpeak(situation) {
  try {
    const out = await llm([
      { role: 'system', content: personaText(cfg.owner || 'игрок') + ' Ты в семейном чате: ответь ОДНОЙ короткой репликой до 90 символов, без тегов и кавычек.' },
      { role: 'user', content: situation }
    ]);
    await say(out.replace(/\[\[[^\]]*\]\]/g, '').slice(0, 180));
  } catch { }
}

// Семья слышит друг друга: отвечает, если назвали по имени или обсуждают подглядывание
function familyHear(from, message) {
  if (Date.now() - lastFamReply < 12000 || Date.now() < sulkUntil) return;
  const low = message.toLowerCase();
  const mentionsMe = nameWords().some(w => low.includes(w));
  const gossip = /(подглядыва|следит|не смотри)/.test(low);
  if (!(mentionsMe || gossip) || Math.random() > 0.6) return;
  lastFamReply = Date.now();
  famSpeak(`${from} сказал(а) в чате: "${message}". Ответь по-семейному.`);
}

// Иногда члены семьи сами заговаривают друг с другом
function familyChatter() {
  if (!inGame || cfg.role !== 'family' || Date.now() < sulkUntil || !isLocal(cfg.host)) return;   // на чужих серверах семья сама не болтает
  if (Date.now() - lastFamTalk < 150000 + Math.random() * 100000) return;
  if (Date.now() - lastOwnerChat < 15000 || Math.random() > 0.5) return;
  lastFamTalk = Date.now();
  const fam = cfg.familyNames || {};
  const others = [fam.mother, fam.self, fam.son].filter(n => n && n !== NAME);
  const to = others[Math.floor(Math.random() * others.length)];
  famSpeak(`Скажи что-нибудь тёплое или забавное члену семьи по имени ${to}, обратись к нему по имени.`);
}

// ---------------- Запуск ----------------
(async () => {
  cfg = AUTO ? loadCfg() : await setup();
  if (!cfg.host) cfg.host = 'localhost';
  if (!cfg.port) cfg.port = 25565;
  if (cfg.username) NAME = cfg.username;
  if ((cfg.squadSize || 1) > 10) cfg.squadSize = 10;
  if (!isLocal(cfg.host) && (cfg.role === 'army' || cfg.role === 'family'))
    console.log('Внимание: бот на чужом сервере. Проверьте правила сервера: боты могут быть запрещены.');
  try { await pickModel(); } catch { console.log('Не удалось связаться с Ollama. Команды будут работать, а разговор нет.'); }
  console.log('Модель:', MODEL || '(нет)');
  setInterval(guardTick, 500);
  if (cfg.role === 'family') { setInterval(familyTick, 1000); setInterval(familyLife, 5000); setInterval(familyChatter, 20000); }
  if (AUTO) {
    setInterval(() => console.log('@status ' + JSON.stringify(statusObj())), 2000);
    setInterval(() => {
      try { const m = mapObj(); if (m) console.log('@map ' + JSON.stringify(m)); } catch (e) { }
    }, 2000);
    listenStdin();
  }
  start();
})();
