import { art, esc, getJson, installSteppers, pasteDeck, postJson, seatName, setHtml, uploadMany, watchLobby } from '/common.js';
import { openDeckBuilder } from '/deckbuilder.js';
import { openTokenPicker } from '/tokenpicker.js';
import { act, actionButtons, boostText, cardActions, cardHtml, changeCounter, commanderDamage, commanderDamageBadges, commanderDamageHtml, commanderTax, commanderTaxBadges, commanderTaxHtml, libraryActions, manaGroups, manaPipsHtml, playerActions, ptOf, quickCountersHtml, redo, tappedMana, undo, watchGame } from '/game.js';

const $ = id => document.getElementById(id);
const seatIndex = 1;
const seatApi = `/api/V1/seat/${seatIndex}`;

let snap = null;
let game = null, mine = null; // GameSnapshot (with my hand) and my PlayerView
let me = null;
let decks = [], playFields = [], sleeves = [];

$('title').textContent = `Seat ${seatIndex}`;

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
    const options = `<option value="">Pick a deck…</option>` + decks.map(d =>
        `<option value="${d.deckUuid}">${esc(d.name)} (${d.cardCount})</option>`).join('');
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
                $('status').textContent = n > 1 ? `Uploading ${i + 1} of ${n}: ${f.name}…` : `Uploading ${f.name}…`);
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

$('leave').onclick = () => confirm('Leave this seat?') && postJson(`${seatApi}/leave`);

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
        $('status').textContent = `This table only has ${snap.seats.length} seats.`;
        $('join').hidden = $('setup').hidden = $('prompt').hidden = true;
        return;
    }

    $('title').textContent = me.name ? `${me.name} · Seat ${seatIndex}` : `Seat ${seatIndex}`;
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
            $('status').textContent = `Couldn't show the game (${err.message}). Try reloading the page.`;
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
        Lobby: !me.joined ? (me.name ? '' : 'Enter your name to take this seat.')
            : me.ready ? 'Ready. Waiting for Start Game on the table.'
            : 'Pick a deck to be ready.',
        Choosing: 'Choosing a player…',
        WhoStarts: iChoose ? 'You were picked!' : `Waiting on ${seatName(snap, snap.chosenSeat)} to pick who starts.`,
        Playing: !me.joined ? 'A game is being played.' : game ? '' : 'Setting up the game…',
    }[snap.phase];
}

// ---- Playing ----

const sleeve = () => me?.sleeveUuid;

// Cards per row for the hand and library (1-4), remembered on this phone. Fewer columns = bigger, readable cards;
// at 1-2 columns the full-size image is used so the rules text stays sharp.
let columns = +localStorage.getItem('cardColumns') || 3;
document.body.style.setProperty('--cols', columns);

const columnPicker = () => `<div class="cols-picker" aria-label="Cards per row">${[1, 2, 3, 4].map(n =>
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
let logOpen = false, fullLog = null;

function renderGame() {
    $('my-life').textContent = mine.life;
    const counters = Object.entries(mine.counters).map(([k, v]) => `${k} ${v}`).join(' · ');
    setHtml($('my-turn'), `Turn ${game.turn} · ${game.activeSeat === seatIndex ? '<b class="gold">Your turn</b>' : esc(seatName(snap, game.activeSeat))}`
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
    if (game.turn === 1 && mine.hand.length === 0) start.push('<button class="primary" data-start="hand">Draw opening hand (7)</button>');
    if (snap.config.format === 'Commander' && mine.command.length === 0 && game.turn === 1)
        start.push('<button data-start="commander">Find your commander</button>');
    setHtml($('hand-start'), start.join(''));

    renderBattlefield();

    $('lib-count').textContent = `(${mine.libraryCount})`;
    setHtml($('library-actions'), actionButtons(libraryActions)
        + '<button data-browse="scry">Scry…</button><button data-browse="all">Search library</button>'
        + '<button data-browse="top">Look at top…</button>');
    $('sideboard-section').hidden = !mine.sideboard?.length;
    $('side-count').textContent = `(${mine.sideboard?.length ?? 0})`;
    setHtml($('player-actions'), actionButtons(playerActions.filter(a => a.id !== 'nextTurn' || game.activeSeat === seatIndex)));

    // Just the latest line; "Show more" fetches the whole log.
    const lines = logOpen && fullLog ? fullLog : game.log.slice(-1);
    setHtml($('game-log'), lines.slice().reverse().map(l => `<li>${esc(l.text)}</li>`).join(''));
    $('log-more').textContent = logOpen ? 'Show less' : 'Show more';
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

// ---- Battlefield on the phone: tabs for each player. Mine: the mana bar (tap a stack to tap one of it, so lands
// can be tapped right before casting from the hand) and my other permanents (tap for what to do). Anyone else's:
// to look at their cards closely.

function renderBattlefield() {
    if (!game.players.some(p => p.seat === bfSeat)) bfSeat = seatIndex;
    const p = game.players.find(p => p.seat === bfSeat);
    const mineShown = bfSeat === seatIndex;
    setHtml($('bf-tabs'), game.players.map(pl => `<button data-bf-seat="${pl.seat}" class="${pl.seat === bfSeat ? 'on' : ''}">${
        pl.seat === seatIndex ? 'You' : esc(pl.name)}</button>`).join(''));

    const docked = p.battlefield.filter(c => c.docked);
    const groups = manaGroups(docked);
    const group = g => `<div class="mgroup${g.tapped ? ' tapped' : ''}" data-mgroup="${esc(g.key)}" style="--n:${Math.min(4, g.cards.length)}">
        ${g.cards.slice(0, 4).map((c, i) => `<div class="card" style="--i:${i}">${cardHtml(c)}</div>`).join('')}
        ${g.cards.length > 1 ? `<span class="mcount">×${g.cards.length}</span>` : ''}</div>`;
    setHtml($('bf-mana'), docked.length ? `<div class="phone-mana">
        <div class="mb-side mb-untapped">${groups.filter(g => !g.tapped).map(group).join('') || '<span class="muted small">All tapped</span>'}</div>
        <div class="mb-side mb-tapped"><div class="mb-sum"><span class="muted">Tapped</span> ${manaPipsHtml(tappedMana(docked))}
            ${mineShown && groups.some(g => g.tapped) ? '<button data-untap-mana>Untap lands</button>' : ''}</div>
            ${groups.filter(g => g.tapped).map(group).join('')}</div></div>
        ${mineShown ? '<div class="muted small">Tap a stack to tap one land; tap the tapped side to untap one.</div>' : ''}`
        : '<div class="muted small">No lands yet.</div>');

    const cards = p.battlefield.filter(c => !c.docked).sort((a, b) => (a.inCombat === b.inCombat ? 0 : a.inCombat ? -1 : 1) || a.y - b.y || a.x - b.x);
    setHtml($('bf-cards'), cards.length
        ? `<div class="hand">${cards.map(c => `<div class="card${c.tapped ? ' is-tapped' : ''}${c.inCombat ? ' combat' : ''}" data-bf-card="${c.cardId}">${
            cardHtml(c, { large: columns <= 2, stats: true, peek: mineShown })}</div>`).join('')}</div>`
        : '<div class="muted small">No other permanents.</div>');
}

// Something changed while the sheet is open (maybe the library, from the table): show the current state.
// The library is only fetched again when it actually changed.
let libraryStamp = null;

async function refreshSheet() {
    if ((sheet.type === 'library' || sheet.type === 'scry' || sheet.back) && mine.libraryStamp !== libraryStamp) await fetchLibrary();
    renderSheet();
}

async function fetchLibrary() {
    libraryStamp = mine?.libraryStamp;
    library = await getJson(`/api/V1/game/seat/${seatIndex}/library`);
}

const runAction = (list, id) => list.find(a => a.id === id)?.run(seatIndex);

$('game').onclick = e => {
    const t = e.target.closest('[data-life],[data-card],[data-action],[data-start],[data-browse],[data-cmd-dmg],[data-cmd-tax],[data-cols],[data-bf-seat],[data-bf-card],[data-mgroup],[data-untap-mana]');
    if (!t) return;
    if (t.dataset.cols) return setColumns(+t.dataset.cols);
    if (t.dataset.bfSeat) {
        bfSeat = +t.dataset.bfSeat;
        return render();
    }
    if (t.dataset.bfCard) return openSheet({ type: 'card', cardId: +t.dataset.bfCard, zone: 'Battlefield', seat: bfSeat });
    if (t.dataset.mgroup) {
        if (bfSeat !== seatIndex) return;
        const g = manaGroups(mine.battlefield.filter(c => c.docked)).find(g => g.key === t.dataset.mgroup);
        const c = g?.cards[0];
        if (c) act(seatIndex, { kind: 'tap', cardId: c.cardId, tapped: !c.tapped });
        return;
    }
    if (t.dataset.untapMana !== undefined) {
        const tapped = mine.battlefield.filter(c => c.docked && c.tapped);
        if (tapped.length) act(seatIndex, { kind: 'batch', label: 'untapped', actions: tapped.map(c => ({ kind: 'tap', cardId: c.cardId, tapped: false })) });
        return;
    }
    if (t.dataset.cmdDmg) return commanderDamage(seatIndex, seatIndex, t);
    if (t.dataset.cmdTax) return commanderTax(seatIndex, t);
    if (t.dataset.life) return act(seatIndex, { kind: 'life', delta: +t.dataset.life });
    if (t.dataset.card) return openSheet({ type: 'card', cardId: +t.dataset.card, zone: 'Hand' });
    if (t.dataset.start === 'hand') return act(seatIndex, { kind: 'mulligan', count: 7 });
    if (t.dataset.start === 'commander') return openSheet({ type: 'library', top: null, commander: true });
    if (t.dataset.browse === 'all') return openSheet({ type: 'library', top: null });
    if (t.dataset.browse === 'sideboard') return openSheet({ type: 'sideboard' });
    if (t.dataset.browse === 'scry') {
        const n = parseInt(prompt('Scry how many?', '1'));
        if (n > 0) openScry(n);
        return;
    }
    if (t.dataset.browse === 'top') {
        const n = parseInt(prompt('How many cards from the top?', '3'));
        if (n > 0) openSheet({ type: 'library', top: n });
        return;
    }
    if (t.dataset.action) runAction(t.closest('#library-actions') ? libraryActions : playerActions, t.dataset.action);
};

$('token-open').onclick = () => {
    document.body.classList.add('building'); // don't reload the page under the picker
    openTokenPicker($('token-sheet'), { seat: seatIndex, onClose: () => document.body.classList.remove('building') });
};
installSteppers();
$('g-undo').onclick = () => undo();
$('g-redo').onclick = () => redo();

// ---- Sheet: one card's actions, or the library (search / top N) ----

let sheet = null; // { type: 'card', cardId, zone, seat?, back? } | { type: 'library', top, commander? } | { type: 'scry', top: [], bottom: [] } | { type: 'sideboard' }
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
                  <button data-scry-move="${id}">${where === 'top' ? 'To bottom' : 'To top'}</button>
                  <button data-scry-shift="${id}" data-by="-1" ${i === 0 ? 'disabled' : ''} title="Earlier">◀</button>
                  <button data-scry-shift="${id}" data-by="1" ${i === ids.length - 1 ? 'disabled' : ''} title="Later">▶</button>
              </div></div>`).join('')}</div>`
        : '<div class="muted small">None</div>';
    const n = sheet.top.length + sheet.bottom.length;
    return `<h2>Scry ${n}</h2>
        <div class="row-between"><span class="muted small">Send cards to the bottom, use ◀ ▶ to change the order, then Done.</span>
        ${columnPicker()}</div>
        <h3>Top of library <small class="muted">first card is your next draw</small></h3>${pile(sheet.top, 'top')}
        <h3>Bottom of library <small class="muted">last card is the very bottom</small></h3>${pile(sheet.bottom, 'bottom')}
        <button class="primary" data-scry-done>Done</button>`;
}

function onScryClick(t) {
    const id = +(t.dataset.scryMove ?? t.dataset.scryShift);
    if (t.dataset.scryMove) {
        const [from, to] = sheet.top.includes(id) ? [sheet.top, sheet.bottom] : [sheet.bottom, sheet.top];
        from.splice(from.indexOf(id), 1);
        to.push(id);
    } else if (t.dataset.scryShift) {
        const list = sheet.top.includes(id) ? sheet.top : sheet.bottom;
        const i = list.indexOf(id), j = i + +t.dataset.by;
        if (j >= 0 && j < list.length) [list[i], list[j]] = [list[j], list[i]];
    } else if (t.dataset.scryDone !== undefined) {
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
        const c = onField ? game.players.find(p => p.seat === owner)?.battlefield.find(c => c.cardId === sheet.cardId)
            : findMine(sheet.cardId, sheet.zone);
        if (!c) return sheet.back ? openSheet(sheet.back) : closeSheet();
        // Panels that only exist on the table (counters, attach) are left out; counters get quick −/+ rows here.
        sheetActions = own ? cardActions(c, sheet.zone).filter(a => !a.ui) : [];
        const pt = onField ? ptOf(c) : null;
        html = `<div class="card sheet-card">${cardHtml(c, { peek: own, large: true, stats: onField })}</div>
                <h2>${esc(c.name ?? 'Face-down card')}</h2>${c.type ? `<div class="muted">${esc(c.type)}</div>` : ''}
                ${pt ? `<div><b class="pt big ${pt.change}">${esc(pt.power)}/${esc(pt.toughness)}</b>${pt.change ? ` <span class="muted small">printed ${esc(c.power)}/${esc(c.toughness)}</span>` : ''}</div>` : ''}
                ${onField ? (c.boosts ?? []).map(b => `<div class="small">${esc(boostText(b))}</div>`).join('') : ''}
                ${onField && own ? quickCountersHtml(c) : ''}
                <div class="options">${actionButtons(sheetActions)}</div>`;
    } else if (sheet.type === 'sideboard') {
        const cards = mine.sideboard ?? [];
        html = `<h2>Your sideboard (${cards.length})</h2>
                <div class="row-between"><span class="muted small">Tap a card for what to do with it.</span>${columnPicker()}</div>
                ${cards.length ? `<div class="hand">${cardGrid(cards)}</div>` : '<div class="muted">Your sideboard is empty.</div>'}
                <div class="sheet-bar"><button data-close>Close</button></div>`;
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
                  <button class="primary" data-to-command="${c.cardId}">Command zone</button></div>`).join('')}</div>`
            : `<div class="hand">${cardGrid(cards)}</div>`;
        html = `<h2>${sheet.commander ? 'Find your commander'
                    : sheet.top ? `Top ${cards.length} of your library` : `Your library (${library.length})`}</h2>
                <div class="row-between"><span class="muted small">${sheet.commander
                    ? `${onlyLegends ? 'Legendary creatures' : 'Every card'} in your library${mine.sideboard?.length ? ' and sideboard' : ''} (${cards.length}).`
                    : 'Top card first. Tap a card for what to do with it.'}</span>
                ${columnPicker()}</div>
                ${sheet.commander ? `<div><button data-show-all>${onlyLegends ? 'Show all cards' : 'Legendary creatures only'}</button></div>` : ''}
                ${cards.length ? grid : '<div class="muted">No legendary creatures in your library. Use “Show all cards” if your commander is something else.</div>'}
                <div class="sheet-bar">
                    <button data-close>Close</button>
                    ${actionButtons(libraryActions.filter(a => a.id === 'shuffle'))}
                    <button class="primary" data-shuffle-close>Shuffle and close</button>
                </div>`;
        sheetActions = libraryActions;
    }
    setHtml($('sheet'), `<button class="sheet-close" data-close>${sheet.back ? 'Back' : 'Close'}</button>${html}`);
}

$('sheet').onclick = async e => {
    const t = e.target.closest('[data-close],[data-card],[data-action],[data-cols],[data-scry-move],[data-scry-shift],[data-scry-done],[data-shuffle-close],[data-show-all],[data-to-command],[data-counter]');
    if (!t) return;
    if (t.dataset.counter) return changeCounter(seatIndex, sheet.cardId, t.dataset.counter, +t.dataset.delta);
    if (t.dataset.showAll !== undefined) {
        sheet.showAll = !sheet.showAll;
        return renderSheet();
    }
    if (t.dataset.toCommand) return act(seatIndex, { kind: 'move', cardId: +t.dataset.toCommand, to: 'Command' }).then(closeSheet);
    if (t.dataset.shuffleClose !== undefined) return act(seatIndex, { kind: 'shuffle' }).then(closeSheet);
    if (t.dataset.cols) return setColumns(+t.dataset.cols);
    if (sheet.type === 'scry' && t.dataset.close === undefined) return onScryClick(t);
    if (t.dataset.close !== undefined) return sheet.back ? openSheet(sheet.back) : closeSheet();
    if (t.dataset.card) {
        const zone = t.dataset.zone ?? (sheet.type === 'sideboard' ? 'Sideboard' : 'Library');
        return openSheet({ type: 'card', cardId: +t.dataset.card, zone, back: sheet });
    }
    const a = sheetActions.find(a => a.id === t.dataset.action);
    if (!a) return;
    await a.run(seatIndex);
    if (sheet.type === 'library') return openSheet(sheet); // reshuffled: refetch
    if (sheet.back) return openSheet(sheet.back); // moved a card out of the library / sideboard: back to the list
    if (!/^(plus|minus|loyalty|charge|counter)/.test(a.id)) closeSheet();
};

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
    $('beep-toggle').textContent = beepOn ? '🔔 Turn beep' : '🔕 Turn beep off';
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
});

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
