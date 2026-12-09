import { art, esc, getJson, installSteppers, pasteDeck, postJson, seatName, setHtml, t, th, thn, uploadMany, watchLobby } from '/common.js';
import { loadDraft, openDeckBuilder } from '/deckbuilder.js';
import { openTokenPicker } from '/tokenpicker.js';
import { act, actionButtons, boostText, cardActions, cardHtml, changeCounter, commanderDamage, commanderDamageBadges, commanderDamageHtml, commanderTax, commanderTaxBadges, commanderTaxHtml, libraryActions, manaGroups, manaPipsHtml, playerActions, ptOf, quickCountersHtml, redo, tappedMana, undo, watchGame } from '/game.js';

const $ = id => document.getElementById(id);
const seatIndex = +location.pathname.split('/').pop();
const seatApi = `/api/V1/seat/${seatIndex}`;

let snap = null;
let game = null, mine = null; // GameSnapshot (with my hand) and my PlayerView
let me = null;
let decks = [], playFields = [], sleeves = [];

$('title').textContent = t('seat.default', { seat: seatIndex });

// ---- Saved decks / playfields / sleeves ----

async function loadLibrary() {
    [decks, playFields, sleeves] = await Promise.all([
        getJson('/api/V1/decks'), getJson('/api/V1/playfields'), getJson('/api/V1/sleeves')]);
    render();
}

let deckOptions = '';

function renderLibrary() {
    // Only rebuild the options when the list changed. (Not "when the select isn't focused": a phone's select keeps
    // focus after picking, which left new decks missing until a refresh.)
    const options = `<option value="">${th('deck.pick')}</option>` + decks.map(d =>
        `<option value="${d.deckUuid}">${th('deck.option', { name: esc(d.name), count: d.cardCount })}</option>`).join('');
    if (options !== deckOptions) $('deck').innerHTML = deckOptions = options;
    $('deck').value = me.deckUuid ?? '';

    const thumbs = (ids, url, selected) => ids.map(id =>
        `<img src="${url(id)}" data-id="${id}" class="${id === selected ? 'selected' : ''}" alt="">`).join('');
    $('playfields').innerHTML = thumbs(playFields, art.playField, me.playFieldArtUuid);
    $('sleeves').innerHTML = thumbs(sleeves, art.sleeve, me.sleeveUuid);
}

$('deck').onchange = e => e.target.value && postJson(`${seatApi}/deck`, { deckUuid: e.target.value });

$('playfields').onclick = e => {
    const id = e.target.dataset?.id;
    if (id) postJson(`${seatApi}/playfield`, { playFieldArtUuid: id === me.playFieldArtUuid ? null : id });
};
$('sleeves').onclick = e => {
    const id = e.target.dataset?.id;
    if (id) postJson(`${seatApi}/sleeve`, { sleeveUuid: id === me.sleeveUuid ? null : id });
};

// Upload one or more files. Picking a single file also selects it for this seat; with several, pick from the list.
function onUpload(inputId, url, select) {
    $(inputId).onchange = async e => {
        const files = [...e.target.files];
        e.target.value = '';
        if (!files.length) return;
        try {
            const uploaded = await uploadMany(url, files, (f, i, n) =>
                $('status').textContent = n > 1 ? t('upload.progressMany', { i: i + 1, n, file: f.name }) : t('upload.progressOne', { file: f.name }));
            if (files.length === 1 && uploaded.length === 1) await select(uploaded[0]);
            await loadLibrary();
        } finally {
            render();
        }
    };
}
onUpload('deck-file', '/api/V1/decks', d => postJson(`${seatApi}/deck`, { deckUuid: d.deckUuid }));
onUpload('playfield-file', '/api/V1/playfields', r => postJson(`${seatApi}/playfield`, r));
onUpload('sleeve-file', '/api/V1/sleeves', r => postJson(`${seatApi}/sleeve`, r));

// ---- Deck builder (full screen over the page) ----

let builder = null; // the open deck builder ({ close }), for the back button

function openBuilder(deckUuid) {
    document.body.classList.add('building');
    builder = openDeckBuilder($('builder'), {
        deckUuid,
        format: snap.config.format,
        draftKey: 'phone',
        onClose: () => document.body.classList.remove('building'),
        onSaved: async info => {
            // Sit down with the deck you just built (deck choice is locked once the game starts).
            if (snap.phase === 'Lobby' && me?.joined && me.deckUuid !== info.deckUuid)
                await postJson(`${seatApi}/deck`, { deckUuid: info.deckUuid });
            await loadLibrary();
        },
    });
}

$('deck-new').onclick = () => openBuilder(null);

// Paste a list copied from another deck app; sit down with it like a single uploaded file.
$('deck-paste').onclick = async () => {
    const info = await pasteDeck(document.body);
    if (!info) return;
    if (snap.phase === 'Lobby' && me?.joined) await postJson(`${seatApi}/deck`, { deckUuid: info.deckUuid });
    await loadLibrary();
};
$('deck-edit').onclick = () => me?.deckUuid && openBuilder(me.deckUuid);

// ---- Join / leave / who starts ----

$('join-form').onsubmit = e => {
    e.preventDefault();
    localStorage.setItem('name', $('name').value);
    postJson(`${seatApi}/join`, { name: $('name').value });
};
$('name').value = localStorage.getItem('name') ?? '';

$('leave').onclick = () => confirm(t('seat.leaveConfirm')) && postJson(`${seatApi}/leave`);

$('prompt-options').onclick = e => {
    const seat = e.target.dataset?.seat;
    if (seat) postJson('/api/V1/lobby/who-starts', { seatIndex: +seat });
};

// ---- Render ----

function render() {
    if (!snap) return;
    me = snap.seats.find(s => s.seatIndex === seatIndex);
    const lobby = snap.phase === 'Lobby';

    if (!me) {
        $('status').textContent = t('seat.noSuchSeat', { count: snap.seats.length });
        $('join').hidden = $('setup').hidden = $('prompt').hidden = true;
        return;
    }

    $('title').textContent = me.name ? t('seat.titleNamed', { name: me.name, seat: seatIndex }) : t('seat.default', { seat: seatIndex });
    $('join').hidden = !lobby || me.joined;
    const playing = snap.phase === 'Playing' && !!game && !!mine;
    $('setup').hidden = !me.joined || playing;
    $('game').hidden = !playing;
    if (playing) {
        try {
            renderGame();
        } catch (err) {
            // Don't leave a half-drawn page with a stale status: say what happened.
            console.error(err);
            $('status').textContent = t('seat.renderError', { error: err.message });
            return;
        }
    } else $('sheet').hidden = true;
    $('deck').disabled = $('deck-file').disabled = $('deck-paste').disabled = $('leave').disabled = !lobby;
    $('deck-edit').disabled = !me.deckUuid;
    if (me.joined) renderLibrary();

    const iChoose = snap.phase === 'WhoStarts' && snap.chosenSeat === seatIndex;
    $('prompt').hidden = !iChoose;
    if (iChoose) {
        $('prompt-options').innerHTML = snap.seats.filter(s => s.joined).map(s =>
            `<button data-seat="${s.seatIndex}">${esc(s.name)}</button>`).join('');
    }

    $('status').textContent = {
        Lobby: !me.joined ? (me.name ? '' : t('seat.status.enterName'))
            : me.ready ? t('seat.status.ready')
            : t('seat.status.pickDeck'),
        Choosing: t('status.choosing'),
        WhoStarts: iChoose ? t('seat.status.picked') : t('seat.status.waitingOnPick', { name: seatName(snap, snap.chosenSeat) }),
        Playing: !me.joined ? t('seat.status.gameInProgress') : game ? '' : t('status.settingUp'),
    }[snap.phase];
}

// ---- Playing ----

const sleeve = () => me?.sleeveUuid;

// Cards per row for the hand and library (1-4), remembered on this phone. Fewer columns = bigger, readable cards;
// at 1-2 columns the full-size image is used so the rules text stays sharp.
let columns = +localStorage.getItem('cardColumns') || 3;
document.body.style.setProperty('--cols', columns);

const columnPicker = () => `<div class="cols-picker" aria-label="${th('cols.label')}">${[1, 2, 3, 4].map(n =>
    `<button data-cols="${n}" class="${n === columns ? 'on' : ''}">${n}</button>`).join('')}</div>`;

const cardGrid = cards => cards.map(c =>
    `<div class="card" data-card="${c.cardId}">${cardHtml(c, { large: columns <= 2 })}</div>`).join('');

function setColumns(n) {
    columns = n;
    localStorage.setItem('cardColumns', n);
    document.body.style.setProperty('--cols', n);
    render();
}

let bfSeat = seatIndex; // whose battlefield the Battlefield section shows
let bfZone = 'Battlefield'; // and which zone: Battlefield, Graveyard, Exile, Command, or All of them
const OPEN_ZONES = ['Battlefield', 'Graveyard', 'Exile', 'Command'];
let logOpen = false, fullLog = null;

function renderGame() {
    $('my-life').textContent = mine.life;
    const counters = Object.entries(mine.counters).map(([k, v]) => `${k} ${v}`).join(' · ');
    setHtml($('my-turn'), th('game.turnLine', { turn: game.turn, name: game.activeSeat === seatIndex ? `<b class="gold">${th('seat.yourTurn')}</b>` : esc(seatName(snap, game.activeSeat)) })
        + (counters ? `<div class="muted small">${esc(counters)}</div>` : '')
        + `<div>${commanderTaxBadges(game, seatIndex)}${commanderDamageBadges(game, mine)}</div>`);
    $('cmd-section').hidden = snap.config.format !== 'Commander' && !game.commanders?.length;
    setHtml($('cmd-damage'), commanderDamageHtml(game, mine));
    setHtml($('cmd-tax'), commanderTaxHtml(game, seatIndex));
    $('g-undo').disabled = !game.canUndo;
    $('g-redo').disabled = !game.canRedo;

    $('hand-count').textContent = `(${mine.hand.length})`;
    setHtml($('hand-cols'), columnPicker());
    setHtml($('hand'), cardGrid(mine.hand));

    // Before the first draw: opening hand, and (Commander) a reminder to put the commander out.
    const start = [];
    if (game.turn === 1 && mine.hand.length === 0) start.push(`<button class="primary" data-start="hand">${th('hand.openingHand')}</button>`);
    if (snap.config.format === 'Commander' && mine.command.length === 0 && game.turn === 1)
        start.push(`<button data-start="commander">${th('commander.find')}</button>`);
    setHtml($('hand-start'), start.join(''));

    renderBattlefield();

    $('lib-count').textContent = `(${mine.libraryCount})`;
    setHtml($('library-actions'), actionButtons(libraryActions)
        + `<button data-browse="scry">${th('library.scry')}</button><button data-browse="all">${th('library.search')}</button>`
        + `<button data-browse="top">${th('library.lookTop')}</button>`);
    $('sideboard-section').hidden = !mine.sideboard?.length;
    $('side-count').textContent = `(${mine.sideboard?.length ?? 0})`;
    setHtml($('player-actions'), actionButtons(playerActions.filter(a => a.id !== 'nextTurn' || game.activeSeat === seatIndex)));

    // Just the latest line; "Show more" fetches the whole log.
    const lines = logOpen && fullLog ? fullLog : game.log.slice(-1);
    setHtml($('game-log'), lines.slice().reverse().map(l => `<li>${esc(l.text)}</li>`).join(''));
    $('log-more').textContent = t(logOpen ? 'log.showLess' : 'log.showMore');
    if (logOpen && fullLog && fullLog.at(-1)?.index !== game.log.at(-1)?.index) loadFullLog();
    if (sheet) refreshSheet();
}

async function loadFullLog() {
    fullLog = await getJson('/api/V1/game/log');
    render();
}

$('log-more').onclick = () => {
    logOpen = !logOpen;
    fullLog = null;
    if (logOpen) loadFullLog();
    else render();
};

// ---- Battlefield on the phone: tabs for each player, and for each open zone (battlefield, graveyard, exile,
// command zone, or all of them). Mine: the mana bar (tap a stack to tap one of it, so lands can be tapped right
// before casting from the hand) and my other cards (tap for what to do). Anyone else's: to look at them closely.

function renderBattlefield() {
    if (!game.players.some(p => p.seat === bfSeat)) bfSeat = seatIndex;
    const p = game.players.find(p => p.seat === bfSeat);
    const mineShown = bfSeat === seatIndex;
    setHtml($('bf-tabs'), game.players.map(pl => `<button data-bf-seat="${pl.seat}" class="${pl.seat === bfSeat ? 'on' : ''}">${
        pl.seat === seatIndex ? th('bf.you') : esc(pl.name)}</button>`).join(''));
    const withCount = (z, name) => z === 'Battlefield' || z === 'All' ? name : th('zone.withCount', { zone: name, count: p[z.toLowerCase()].length });
    setHtml($('bf-zones'), [...OPEN_ZONES, 'All'].map(z => `<button data-bf-zone="${z}" class="${z === bfZone ? 'on' : ''}">${
        withCount(z, th(`zoneTab.${z}`))}</button>`).join(''));
    $('bf-title').textContent = t(`zoneTitle.${bfZone}`);
    $('bf-counts').textContent = t('bf.counts', { hand: p.handCount, library: p.libraryCount });

    const pick = mineShown ? '' : `<div class="bf-pick"><button data-bf-pick>${th('bf.pickFrom', { name: esc(p.name) })}</button></div>`;
    const section = z => bfZone === 'All' ? `<h3>${withCount(z, th(`zoneTitle.${z}`))}</h3>` : '';
    setHtml($('bf-view'), pick + (bfZone === 'All' ? OPEN_ZONES : [bfZone])
        .map(z => section(z) + (z === 'Battlefield' ? battlefieldHtml(p, mineShown) : pileHtml(p, z, mineShown))).join(''));
}

// Graveyard, exile or command zone, top (most recent) first.
function pileHtml(p, zone, mineShown) {
    const cards = p[zone.toLowerCase()].slice().reverse();
    return cards.length
        ? `<div class="hand">${cards.map(c => `<div class="card" data-bf-card="${c.cardId}" data-bf-zone="${zone}">${
            cardHtml(c, { large: columns <= 2, peek: mineShown })}</div>`).join('')}</div>`
        : `<div class="muted small">${th(`pile.empty.${zone}`)}</div>`;
}

function battlefieldHtml(p, mineShown) {
    const docked = p.battlefield.filter(c => c.docked);
    const groups = manaGroups(docked);
    const group = g => `<div class="mgroup${g.tapped ? ' tapped' : ''}" data-mgroup="${esc(g.key)}" style="--n:${Math.min(4, g.cards.length)}">
        ${g.cards.slice(0, 4).map((c, i) => `<div class="card" style="--i:${i}">${cardHtml(c)}</div>`).join('')}
        ${g.cards.length > 1 ? `<span class="mcount">×${g.cards.length}</span>` : ''}</div>`;
    const mana = docked.length ? `<div class="phone-mana">
        <div class="mb-side mb-untapped">${groups.filter(g => !g.tapped).map(group).join('') || `<span class="muted small">${th('mana.allTapped')}</span>`}</div>
        <div class="mb-side mb-tapped"><div class="mb-sum"><span class="muted">${th('mana.tapped')}</span> ${manaPipsHtml(tappedMana(docked))}
            ${mineShown && groups.some(g => g.tapped) ? `<button data-untap-mana>${th('mana.untapLands')}</button>` : ''}</div>
            ${groups.filter(g => g.tapped).map(group).join('')}</div></div>
        ${mineShown ? `<div class="muted small">${th('mana.phoneHelp')}</div>` : ''}`
        : `<div class="muted small">${th('mana.noLands')}</div>`;

    const cards = p.battlefield.filter(c => !c.docked).sort((a, b) => (a.inCombat === b.inCombat ? 0 : a.inCombat ? -1 : 1) || a.y - b.y || a.x - b.x);
    return mana + (cards.length
        ? `<div class="hand">${cards.map(c => `<div class="card${c.tapped ? ' is-tapped' : ''}${c.inCombat ? ' combat' : ''}" data-bf-card="${c.cardId}">${
            cardHtml(c, { large: columns <= 2, stats: true, peek: mineShown })}</div>`).join('')}</div>`
        : `<div class="muted small">${th('bf.noPermanents')}</div>`);
}

// Something changed while the sheet is open (maybe the library, from the table): show the current state.
// The library is only fetched again when it actually changed.
let libraryStamp = null;

async function refreshSheet() {
    if ((sheet.type === 'library' || sheet.type === 'scry' || sheet.back) && mine.libraryStamp !== libraryStamp) await fetchLibrary();
    if (sheet?.type === 'pick') await loadPick(false);
    renderSheet();
}

async function fetchLibrary() {
    libraryStamp = mine?.libraryStamp;
    library = await getJson(`/api/V1/game/seat/${seatIndex}/library`);
}

const runAction = (list, id) => list.find(a => a.id === id)?.run(seatIndex);

$('game').onclick = e => {
    const el = e.target.closest('[data-life],[data-card],[data-action],[data-start],[data-browse],[data-cmd-dmg],[data-cmd-tax],[data-cols],[data-bf-seat],[data-bf-zone],[data-bf-card],[data-bf-pick],[data-mgroup],[data-untap-mana]');
    if (!el) return;
    if (el.dataset.cols) return setColumns(+el.dataset.cols);
    if (el.dataset.bfSeat) {
        bfSeat = +el.dataset.bfSeat;
        return render();
    }
    if (el.dataset.bfCard) return openSheet({ type: 'card', cardId: +el.dataset.bfCard, zone: el.dataset.bfZone ?? 'Battlefield', seat: bfSeat });
    if (el.dataset.bfZone) {
        bfZone = el.dataset.bfZone;
        return render();
    }
    if (el.dataset.bfPick !== undefined) return openPick({ targets: [bfSeat], from: bfZone });
    if (el.dataset.mgroup) {
        if (bfSeat !== seatIndex) return;
        const g = manaGroups(mine.battlefield.filter(c => c.docked)).find(g => g.key === el.dataset.mgroup);
        const c = g?.cards[0];
        if (c) act(seatIndex, { kind: 'tap', cardId: c.cardId, tapped: !c.tapped });
        return;
    }
    if (el.dataset.untapMana !== undefined) {
        const tapped = mine.battlefield.filter(c => c.docked && c.tapped);
        if (tapped.length) act(seatIndex, { kind: 'batch', label: t('batch.untapped'), actions: tapped.map(c => ({ kind: 'tap', cardId: c.cardId, tapped: false })) });
        return;
    }
    if (el.dataset.cmdDmg) return commanderDamage(seatIndex, seatIndex, el);
    if (el.dataset.cmdTax) return commanderTax(seatIndex, el);
    if (el.dataset.life) return act(seatIndex, { kind: 'life', delta: +el.dataset.life });
    if (el.dataset.card) return openSheet({ type: 'card', cardId: +el.dataset.card, zone: 'Hand' });
    if (el.dataset.start === 'hand') return act(seatIndex, { kind: 'mulligan', count: 7 });
    if (el.dataset.start === 'commander') return openSheet({ type: 'library', top: null, commander: true });
    if (el.dataset.browse === 'all') return openSheet({ type: 'library', top: null });
    if (el.dataset.browse === 'sideboard') return openSheet({ type: 'sideboard' });
    if (el.dataset.browse === 'scry') {
        const n = parseInt(prompt(t('scry.howMany'), '1'));
        if (n > 0) openScry(n);
        return;
    }
    if (el.dataset.browse === 'top') {
        const n = parseInt(prompt(t('library.topHowMany'), '3'));
        if (n > 0) openSheet({ type: 'library', top: n });
        return;
    }
    if (el.dataset.action) runAction(el.closest('#library-actions') ? libraryActions : playerActions, el.dataset.action);
};

$('pick-open').onclick = () => openPick();

$('token-open').onclick = () => {
    document.body.classList.add('building'); // don't reload the page under the picker
    openTokenPicker($('token-sheet'), { seat: seatIndex, onClose: () => document.body.classList.remove('building') });
};
installSteppers();
$('g-undo').onclick = () => undo();
$('g-redo').onclick = () => redo();

// ---- Sheet: one card's actions, or the library (search / top N) ----

let sheet = null; // { type: 'card', cardId, zone, seat?, back? } | { type: 'library', top, commander? } | { type: 'scry', top: [], bottom: [] } | { type: 'sideboard' }
                  // | { type: 'pick', step: 'menu' | 'choose', count, targets, from, mode, to, hidden, looked, chosen }
let library = null; // my library, top first, fetched when the sheet opens and after each change while it's open
let sheetActions = [];

// Tell the table this player is looking at their library (search / top N / scry), or stopped. Best effort, no alerts.
let browsing = null;
function setBrowsing(kind, count = 0) {
    const key = kind && `${kind}:${count}`;
    if (key === browsing) return;
    browsing = key;
    fetch(`/api/V1/game/seat/${seatIndex}/browsing`, {
        method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify({ kind, count }),
    }).catch(() => {});
}

async function openSheet(s) {
    sheet = s;
    if (s.type === 'library') setBrowsing(s.top ? 'top' : 'search', s.top ?? 0);
    else if (s.type === 'scry') setBrowsing('scry', s.n);
    else if (!s.back) setBrowsing(null);
    $('sheet').hidden = false;
    document.body.classList.add('building');
    if (s.type === 'library' || s.type === 'scry' || s.back) await fetchLibrary();
    renderSheet();
}

// Scry: everything starts on top in its current order; send cards to the bottom and reorder, then Done.
async function openScry(n) {
    await openSheet({ type: 'scry', n, top: [], bottom: [] });
    sheet.top = library.slice(0, n).map(c => c.cardId);
    renderSheet();
}

function scryHtml() {
    const card = id => library.find(c => c.cardId === id);
    const pile = (ids, where) => ids.length
        ? `<div class="hand">${ids.map((id, i) => `<div class="scry-card">
              <div class="card">${cardHtml(card(id), { large: columns <= 2 })}</div>
              <div class="scry-buttons">
                  <button data-scry-move="${id}">${th(where === 'top' ? 'scry.toBottom' : 'scry.toTop')}</button>
                  <button data-scry-shift="${id}" data-by="-1" ${i === 0 ? 'disabled' : ''} title="${th('scry.earlier')}">◀</button>
                  <button data-scry-shift="${id}" data-by="1" ${i === ids.length - 1 ? 'disabled' : ''} title="${th('scry.later')}">▶</button>
              </div></div>`).join('')}</div>`
        : `<div class="muted small">${th('scry.none')}</div>`;
    const n = sheet.top.length + sheet.bottom.length;
    return `<h2>${th('scry.title', { n })}</h2>
        <div class="row-between"><span class="muted small">${th('scry.help')}</span>
        ${columnPicker()}</div>
        <h3>${th('scry.topHeading')} <small class="muted">${th('scry.topNote')}</small></h3>${pile(sheet.top, 'top')}
        <h3>${th('scry.bottomHeading')} <small class="muted">${th('scry.bottomNote')}</small></h3>${pile(sheet.bottom, 'bottom')}
        <button class="primary" data-scry-done>${th('button.done')}</button>`;
}

function onScryClick(el) {
    const id = +(el.dataset.scryMove ?? el.dataset.scryShift);
    if (el.dataset.scryMove) {
        const [from, to] = sheet.top.includes(id) ? [sheet.top, sheet.bottom] : [sheet.bottom, sheet.top];
        from.splice(from.indexOf(id), 1);
        to.push(id);
    } else if (el.dataset.scryShift) {
        const list = sheet.top.includes(id) ? sheet.top : sheet.bottom;
        const i = list.indexOf(id), j = i + +el.dataset.by;
        if (j >= 0 && j < list.length) [list[i], list[j]] = [list[j], list[i]];
    } else if (el.dataset.scryDone !== undefined) {
        return act(seatIndex, { kind: 'scry', top: sheet.top, bottom: sheet.bottom }).then(closeSheet);
    }
    renderSheet();
}

function closeSheet() {
    setBrowsing(null);
    sheet = library = libraryStamp = null;
    $('sheet').hidden = true;
    document.body.classList.remove('building');
}

function findMine(cardId, zone) {
    if (zone === 'Library') return library?.find(c => c.cardId === cardId);
    if (zone === 'Hand') return mine.hand.find(c => c.cardId === cardId);
    return mine[zone.toLowerCase()]?.find(c => c.cardId === cardId);
}

function renderSheet() {
    if (!sheet) return;
    let html;
    sheetActions = [];
    if (sheet.type === 'scry') {
        html = scryHtml();
    } else if (sheet.type === 'card') {
        const owner = sheet.seat ?? seatIndex, own = owner === seatIndex;
        const onField = sheet.zone === 'Battlefield';
        const c = OPEN_ZONES.includes(sheet.zone)
            ? game.players.find(p => p.seat === owner)?.[sheet.zone.toLowerCase()].find(c => c.cardId === sheet.cardId)
            : findMine(sheet.cardId, sheet.zone);
        if (!c) return sheet.back ? openSheet(sheet.back) : closeSheet();
        // Panels that only exist on the table (counters, attach) are left out; counters get quick −/+ rows here.
        sheetActions = own ? cardActions(c, sheet.zone).filter(a => !a.ui) : [];
        const pt = onField ? ptOf(c) : null;
        html = `<div class="card sheet-card">${cardHtml(c, { peek: own, large: true, stats: onField })}</div>
                <h2>${esc(c.name ?? t('card.faceDownTitle'))}</h2>${c.type ? `<div class="muted">${esc(c.type)}</div>` : ''}
                ${pt ? `<div><b class="pt big ${pt.change}">${esc(pt.power)}/${esc(pt.toughness)}</b>${pt.change ? ` <span class="muted small">${th('card.printed', { power: esc(c.power), toughness: esc(c.toughness) })}</span>` : ''}</div>` : ''}
                ${onField ? (c.boosts ?? []).map(b => `<div class="small">${esc(boostText(b))}</div>`).join('') : ''}
                ${onField && own ? quickCountersHtml(c) : ''}
                <div class="options">${actionButtons(sheetActions)}</div>`;
    } else if (sheet.type === 'pick') {
        // Cards picked that are gone now (someone else moved them) drop out.
        if (sheet.step === 'choose')
            for (const [id, t] of sheet.chosen) if (!pickCards(sheet, t).some(c => c.cardId === id)) sheet.chosen.delete(id);
        html = pickHtml();
    } else if (sheet.type === 'sideboard') {
        const cards = mine.sideboard ?? [];
        html = `<h2>${th('sideboard.title', { count: cards.length })}</h2>
                <div class="row-between"><span class="muted small">${th('sheet.tapCardHelp')}</span>${columnPicker()}</div>
                ${cards.length ? `<div class="hand">${cardGrid(cards)}</div>` : `<div class="muted">${th('sideboard.empty')}</div>`}
                <div class="sheet-bar"><button data-close>${th('button.close')}</button></div>`;
    } else {
        let cards = sheet.top ? library.slice(0, sheet.top) : library;
        // The commander may be kept in the sideboard instead of the main deck: offer those first.
        if (sheet.commander) cards = [...(mine.sideboard ?? []).map(c => ({ ...c, zone: 'Sideboard' })), ...cards];
        // Find your commander: legendary creatures, each with a one-tap button; "Show all cards" for the rest
        // (planeswalkers that "can be your commander", backgrounds, ...).
        const onlyLegends = sheet.commander && !sheet.showAll;
        if (onlyLegends) cards = cards.filter(c => /\bLegendary\b/.test(c.type ?? '') && /\bCreature\b/.test(c.type ?? ''));
        const grid = sheet.commander
            ? `<div class="hand">${cards.map(c => `<div class="scry-card">
                  <div class="card" data-card="${c.cardId}"${c.zone ? ` data-zone="${c.zone}"` : ''}>${cardHtml(c, { large: columns <= 2 })}</div>
                  <button class="primary" data-to-command="${c.cardId}">${th('commander.toCommandZone')}</button></div>`).join('')}</div>`
            : `<div class="hand">${cardGrid(cards)}</div>`;
        html = `<h2>${sheet.commander ? th('commander.find')
                    : sheet.top ? th('library.topN', { count: cards.length }) : th('library.yours', { count: library.length })}</h2>
                <div class="row-between"><span class="muted small">${sheet.commander
                    ? th(`commander.${onlyLegends ? 'legends' : 'all'}${mine.sideboard?.length ? 'WithSideboard' : ''}`, { count: cards.length })
                    : th('library.topFirstHelp')}</span>
                ${columnPicker()}</div>
                ${sheet.commander ? `<div><button data-show-all>${th(onlyLegends ? 'commander.showAll' : 'commander.legendsOnly')}</button></div>` : ''}
                ${cards.length ? grid : `<div class="muted">${th('commander.noLegends')}</div>`}
                <div class="sheet-bar">
                    <button data-close>${th('button.close')}</button>
                    ${actionButtons(libraryActions.filter(a => a.id === 'shuffle'))}
                    <button class="primary" data-shuffle-close>${th('library.shuffleClose')}</button>
                </div>`;
        sheetActions = libraryActions;
    }
    setHtml($('sheet'), `<button class="sheet-close" data-close>${th(sheet.back ? 'button.back' : 'button.close')}</button>${html}`);
}

$('sheet').onclick = async e => {
    const el = e.target.closest('[data-close],[data-card],[data-action],[data-cols],[data-scry-move],[data-scry-shift],[data-scry-done],[data-shuffle-close],[data-show-all],[data-to-command],[data-counter],[data-pick-count],[data-pick-target],[data-pick-from],[data-pick-mode],[data-pick-to],[data-pick-go],[data-pick-back],[data-pick-card],[data-pick-done]');
    if (!el) return;
    if (sheet?.type === 'pick' && el.dataset.close === undefined && el.dataset.cols === undefined) return onPickClick(el);
    if (el.dataset.counter) return changeCounter(seatIndex, sheet.cardId, el.dataset.counter, +el.dataset.delta);
    if (el.dataset.showAll !== undefined) {
        sheet.showAll = !sheet.showAll;
        return renderSheet();
    }
    if (el.dataset.toCommand) return act(seatIndex, { kind: 'move', cardId: +el.dataset.toCommand, to: 'Command' }).then(closeSheet);
    if (el.dataset.shuffleClose !== undefined) return act(seatIndex, { kind: 'shuffle' }).then(closeSheet);
    if (el.dataset.cols) return setColumns(+el.dataset.cols);
    if (sheet.type === 'scry' && el.dataset.close === undefined) return onScryClick(el);
    if (el.dataset.close !== undefined) return sheet.back ? openSheet(sheet.back) : closeSheet();
    if (el.dataset.card) {
        const zone = el.dataset.zone ?? (sheet.type === 'sideboard' ? 'Sideboard' : 'Library');
        return openSheet({ type: 'card', cardId: +el.dataset.card, zone, back: sheet });
    }
    const a = sheetActions.find(a => a.id === el.dataset.action);
    if (!a) return;
    await a.run(seatIndex);
    if (sheet.type === 'library') return openSheet(sheet); // reshuffled: refetch
    if (sheet.back) return openSheet(sheet.back); // moved a card out of the library / sideboard: back to the list
    if (!/^(plus|minus|loyalty|charge|counter)/.test(a.id)) closeSheet();
};

// ---- Pick cards: a menu, "pick N cards from each of these players' <zone>, by choosing / at random / from the top,
// then put them <somewhere>". Random and top are done by the server (one "pick" action), so nobody sees the hidden
// cards. Choosing shows the cards first; another player's hand or library is logged as looked at ("look" action).

const PICK_ZONES = ['Hand', 'Library', 'Graveyard', 'Exile', 'Battlefield', 'Command'];
const HIDDEN = ['Hand', 'Library'];
const PICK_MODES = ['Chosen', 'Random', 'Top']; // pickMode.* text
// Where picked cards go. pickTo.* is the button, pickInto.* the same inside a sentence.
const PICK_TO = {
    myHand: { to: 'Hand', mine: true },
    myField: { to: 'Battlefield', mine: true },
    hand: { to: 'Hand' },
    graveyard: { to: 'Graveyard' },
    exile: { to: 'Exile' },
    top: { to: 'Library' },
    bottom: { to: 'Library', bottom: true },
    look: {}, // choosing only
};
const zoneName = z => t(`zone.${z}`);
// The last menu settings, so doing the same thing again is one tap.
let pickPrefs = { count: 1, from: 'Hand', mode: 'Chosen', to: 'myHand', targets: null };

function openPick({ targets, from } = {}) {
    const players = game.players.map(p => p.seat);
    const keep = (pickPrefs.targets ?? []).filter(t => players.includes(t));
    const opponent = players.find(t => t !== seatIndex) ?? seatIndex;
    return openSheet({
        type: 'pick', step: 'menu', ...pickPrefs,
        from: PICK_ZONES.includes(from) ? from : pickPrefs.from,
        targets: new Set(targets ?? (keep.length ? keep : [opponent])),
        hidden: {}, looked: new Set(), chosen: new Map(), // cardId -> target seat
    });
}

function fixPick(s) {
    if (s.mode === 'Top' && s.from !== 'Library') s.mode = 'Chosen';
    if (s.to === 'look' && s.mode !== 'Chosen') s.to = 'myHand';
    pickPrefs = { count: s.count, from: s.from, mode: s.mode, to: s.to, targets: [...s.targets] };
}

// Choosing from hidden zones: fetch them. look: the player is opening them now (log each once per visit);
// otherwise it's a refresh after some change, of what was already looked at.
async function loadPick(look, s = sheet) {
    if (s.step !== 'choose' || !HIDDEN.includes(s.from)) return;
    for (const t of s.targets) {
        if (t === seatIndex && s.from === 'Hand') continue; // mine.hand
        const key = `${t}:${s.from}`;
        if (look && t !== seatIndex && !s.looked.has(key)) {
            s.looked.add(key);
            await act(seatIndex, { kind: 'look', target: t, zone: s.from });
        }
        if (s.looked.has(key) || t === seatIndex) s.hidden[key] = await getJson(`/api/V1/game/seat/${t}/zone/${s.from}`);
    }
}

function pickCards(s, target) {
    const p = game.players.find(p => p.seat === target);
    if (!p) return [];
    if (s.from === 'Hand' && target === seatIndex) return mine.hand;
    if (HIDDEN.includes(s.from)) return s.hidden[`${target}:${s.from}`] ?? [];
    const cards = p[s.from.toLowerCase()];
    return s.from === 'Battlefield' ? cards : cards.slice().reverse(); // piles: most recent first
}

const whoseName = seat => seat === seatIndex ? t('whose.your')
    : t('whose.player', { name: game.players.find(p => p.seat === seat)?.name ?? t('seat.default', { seat }) });
const zoneCount = (p, z) => z === 'Hand' ? p.handCount : z === 'Library' ? p.libraryCount : p[z.toLowerCase()].length;

/** "Take 1 card at random from Bob's hand, into your hand." */
function pickSummary(s) {
    const who = [...s.targets].map(x => esc(whoseName(x))).join(th('list.and'));
    const what = th(`pick.what.${s.mode === 'Top' ? 'top' : s.mode === 'Random' ? 'random' : 'chosen'}`,
        { cards: thn('pick.cards', s.count), who, zone: th(`zone.${s.from}`) });
    return th('pick.summary', {
        verb: th(s.mode !== 'Chosen' ? 'pick.verb.take' : s.to === 'look' ? 'pick.verb.look' : 'pick.verb.choose'),
        what,
        each: s.targets.size > 1 && s.mode !== 'Top' ? th('pick.each') : '',
        where: s.to === 'look' ? '' : th('pick.where', { where: th(`pickInto.${s.to}`) }),
    });
}

function pickMenuHtml() {
    const s = sheet;
    const chips = (attr, items, isOn) => `<div class="cols-picker pick-tabs">${items.map(([v, label]) =>
        `<button ${attr}="${v}" class="${isOn(v) ? 'on' : ''}">${label}</button>`).join('')}</div>`;
    const players = game.players.map(p => [p.seat, p.seat === seatIndex ? th('bf.you') : esc(p.name)]);
    const opponents = game.players.filter(p => p.seat !== seatIndex).map(p => p.seat);
    const total = z => game.players.filter(p => s.targets.has(p.seat)).reduce((n, p) => n + zoneCount(p, z), 0);
    return `<h2>${th('pick.title')}</h2>
        <div class="pick-row"><span>${th('pick.pick')}</span>
            <div class="life-box"><button data-pick-count="-1">−</button><b>${s.count}</b><button data-pick-count="1">+</button></div>
            <span>${thn(s.targets.size > 1 ? 'pick.unitEach' : 'pick.unit', s.count)}</span></div>
        <h3>${th('pick.from')}</h3>
        <div class="pick-row">${chips('data-pick-target', players, v => s.targets.has(v))}
            ${opponents.length > 1 ? `<button data-pick-target="opponents">${th('pick.eachOpponent')}</button>` : ''}</div>
        <h3>${th('pick.in')}</h3>${chips('data-pick-from', PICK_ZONES.map(z => [z, th('zone.withCount', { zone: th(`zoneTab.${z}`), count: total(z) })]), v => v === s.from)}
        <h3>${th('pick.how')}</h3>${chips('data-pick-mode', PICK_MODES.filter(m => m !== 'Top' || s.from === 'Library').map(m => [m, th(`pickMode.${m}`)]), v => v === s.mode)}
        <h3>${thn('pick.thenPut', s.count)}</h3>${chips('data-pick-to',
            Object.keys(PICK_TO).filter(k => k !== 'look' || s.mode === 'Chosen').map(k => [k, th(`pickTo.${k}`)]), v => v === s.to)}
        <p class="pick-summary">${pickSummary(s)}${s.mode === 'Chosen' && HIDDEN.includes(s.from) && [...s.targets].some(x => x !== seatIndex)
            ? `<br><span class="muted small">${th('pick.lookLogged', { zone: th(`zone.${s.from}`) })}</span>` : ''}</p>
        <div class="sheet-bar"><button data-close>${th('button.close')}</button>
            <button class="primary" data-pick-go ${s.targets.size ? '' : 'disabled'}>${th(s.mode === 'Chosen' ? 'pick.showCards' : 'pick.doIt')}</button></div>`;
}

function pickChooseHtml() {
    const s = sheet;
    const groups = [...s.targets].map(target => {
        const cards = pickCards(s, target);
        const picked = [...s.chosen.values()].filter(x => x === target).length;
        const whose = esc(whoseName(target)).replace(/^./, c => c.toUpperCase());
        const title = th('pick.groupTitle', { whose, zone: th(`zone.${s.from}`), count: cards.length });
        return `<h3>${title}${s.to === 'look' ? '' : ` <small class="muted">${th('pick.pickedOf', { picked, count: s.count })}</small>`}</h3>`
            + (cards.length
                ? `<div class="hand">${cards.map(c => `<div class="card${s.chosen.has(c.cardId) ? ' picked' : ''}${c.tapped ? ' is-tapped' : ''}" data-pick-card="${c.cardId}" data-target="${target}">${
                    cardHtml(c, { large: columns <= 2, peek: c.owner === seatIndex, stats: s.from === 'Battlefield' })}</div>`).join('')}</div>`
                : `<div class="muted small">${th('pick.empty')}</div>`);
    }).join('');
    const n = s.chosen.size;
    return `<h2>${th(s.to === 'look' ? 'pick.lookTitle' : 'pick.chooseTitle')}</h2>
        <div class="row-between"><span class="muted small">${s.to === 'look' ? '' : th('pick.tapUpTo', { count: s.count })}${
            s.from === 'Library' ? th('pick.topFirst') : ''}</span>${columnPicker()}</div>
        ${groups}
        <div class="sheet-bar"><button data-pick-back>${th('button.back')}</button>${s.to === 'look'
            ? `<button class="primary" data-close>${th('button.done')}</button>`
            : `<button class="primary" data-pick-done ${n ? '' : 'disabled'}>${thn('pick.put', n, { where: th(`pickInto.${s.to}`) })}</button>`}</div>`;
}

const pickHtml = () => sheet.step === 'choose' ? pickChooseHtml() : pickMenuHtml();

function pickAction(s, extra) {
    const d = PICK_TO[s.to];
    return { kind: 'pick', targets: [...s.targets], from: s.from, to: d.to, count: s.count, mode: s.mode,
        toSeat: d.mine ? seatIndex : null, bottom: !!d.bottom, ...extra };
}

async function onPickClick(el) {
    const s = sheet;
    const d = el.dataset;
    if (d.pickCount) s.count = Math.min(30, Math.max(1, s.count + +d.pickCount));
    else if (d.pickTarget === 'opponents') s.targets = new Set(game.players.map(p => p.seat).filter(x => x !== seatIndex));
    else if (d.pickTarget) {
        const seat = +d.pickTarget;
        s.targets.has(seat) ? s.targets.delete(seat) : s.targets.add(seat);
    }
    else if (d.pickFrom) s.from = d.pickFrom;
    else if (d.pickMode) s.mode = d.pickMode;
    else if (d.pickTo) s.to = d.pickTo;
    else if (d.pickBack !== undefined) {
        s.step = 'menu';
        s.chosen.clear();
    } else if (d.pickGo !== undefined) {
        if (s.mode !== 'Chosen') {
            try {
                await act(seatIndex, pickAction(s));
                return closeSheet();
            } catch (err) {
                return alert(err.message);
            }
        }
        s.step = 'choose';
        s.chosen.clear();
        await loadPick(true);
    } else if (d.pickCard) {
        if (s.to === 'look') return;
        const id = +d.pickCard, target = +d.target;
        if (s.chosen.has(id)) s.chosen.delete(id);
        else {
            // Already picked enough from this player: the earliest one makes room.
            const mineHere = [...s.chosen].filter(([, x]) => x === target);
            if (mineHere.length >= s.count) s.chosen.delete(mineHere[0][0]);
            s.chosen.set(id, target);
        }
    } else if (d.pickDone !== undefined) {
        try {
            await act(seatIndex, pickAction(s, { cardIds: [...s.chosen.keys()], count: s.count }));
            return closeSheet();
        } catch (err) {
            return alert(err.message);
        }
    }
    fixPick(s);
    renderSheet();
}

// ---- Beep when it becomes my turn ----
// Phones only allow sound after the page has been touched, so the audio is unlocked on the first tap.
// Vibrates too where supported (Android). Can be turned off from the game bar; remembered on this phone.

let audio = null;
let beepOn = localStorage.getItem('turnBeep') !== 'off';
document.addEventListener('pointerdown', () => {
    audio ??= new AudioContext();
    if (audio.state === 'suspended') audio.resume();
}, { capture: true });

function beep() {
    if (!beepOn) return;
    navigator.vibrate?.([150, 80, 150]);
    if (!audio || audio.state !== 'running') return;
    // Two rising tones.
    [[880, 0], [1320, 0.18]].forEach(([freq, at]) => {
        const t = audio.currentTime + at;
        const osc = audio.createOscillator(), gain = audio.createGain();
        osc.frequency.value = freq;
        gain.gain.setValueAtTime(0.0001, t);
        gain.gain.exponentialRampToValueAtTime(0.4, t + 0.02);
        gain.gain.exponentialRampToValueAtTime(0.0001, t + 0.16);
        osc.connect(gain).connect(audio.destination);
        osc.start(t);
        osc.stop(t + 0.17);
    });
}

function renderBeepToggle() {
    $('beep-toggle').textContent = t(beepOn ? 'beep.on' : 'beep.off');
    $('beep-toggle').classList.toggle('on', beepOn);
}
$('beep-toggle').onclick = () => {
    beepOn = !beepOn;
    localStorage.setItem('turnBeep', beepOn ? 'on' : 'off');
    renderBeepToggle();
    if (beepOn) setTimeout(beep, 50); // let the tap unlock audio first, then play a sample
};
renderBeepToggle();

// Beep when the turn passes to me, or a game starts with me going first. Not on page load (already my turn),
// and not when an undo hands the turn back.
let lastTurn = undefined; // undefined = no snapshot yet, null = no game

watchGame(seatIndex, g => {
    const prev = lastTurn;
    lastTurn = g ? { turn: g.turn, active: g.activeSeat } : null;
    if (prev !== undefined && g?.activeSeat === seatIndex
        && (prev === null ? true : g.turn > prev.turn && prev.active !== seatIndex)) beep();

    game = g;
    mine = g?.players.find(p => p.seat === seatIndex) ?? null;
    render();
});

watchLobby(s => {
    const wasJoined = me?.joined, oldLibrary = snap?.libraryVersion;
    snap = s;
    render();
    // Reload the deck/playfield/sleeve lists on sitting down, and whenever someone uploads or deletes one.
    if (me?.joined && (!wasJoined || s.libraryVersion !== oldLibrary)) loadLibrary();
    // The page was reloaded with the deck builder open: open it again, with any unsaved changes.
    if (!draftChecked && me) {
        draftChecked = true;
        const draft = loadDraft('phone');
        if (me.joined && draft?.open) openBuilder(draft.deckUuid ?? null);
    }
});
let draftChecked = false;

// ---- Browser back button: backs out of the open dialog instead of leaving the page ----
// While any dialog is open there is one extra history entry. Back pops it, and that presses the topmost dialog's own
// back / close button (a card opened from the library list goes back to the list). In the deck builder back closes
// a card preview, otherwise cancels the builder outright (unsaved changes are dropped without asking).
// If something is still open afterwards the entry is pushed again; closing the last dialog by hand removes it.
const dialogs = ['builder', 'token-sheet', 'sheet'].map(id => $(id)); // topmost first
const visible = el => el && el.offsetParent !== null;
const backButtons = {
    builder: '[data-act="close-preview"]',
    'token-sheet': '[data-arts-back], [data-close]',
    sheet: '[data-close]',
};
let backGuard = false, ownBacks = 0;

function syncBackGuard() {
    const open = dialogs.some(d => !d.hidden);
    if (open && !backGuard) {
        backGuard = true;
        history.pushState({ dialog: true }, '');
    } else if (!open && backGuard) {
        backGuard = false;
        ownBacks++;
        history.back();
    }
}

addEventListener('popstate', () => {
    if (ownBacks) return void ownBacks--; // our own history.back() after a dialog was closed by hand
    if (!backGuard) return;
    backGuard = false;
    const top = dialogs.find(d => !d.hidden);
    const button = top && [...top.querySelectorAll(backButtons[top.id])].find(visible);
    if (button) button.click();
    else if (top?.id === 'builder') builder?.close(true);
    // Let the click's handlers (some async) settle, then guard again if a dialog is still open.
    setTimeout(syncBackGuard, 50);
});

const guardWatch = new MutationObserver(() => syncBackGuard());
for (const d of dialogs) guardWatch.observe(d, { attributes: true, attributeFilter: ['hidden'] });
