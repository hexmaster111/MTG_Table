import { art, esc, getJson, installSteppers, pasteDeck, postJson, seatName, setHtml, t, th, thn, uploadMany, watchLobby } from '/common.js';
import { loadDraft, openDeckBuilder } from '/deckbuilder.js';
import { openTokenPicker } from '/tokenpicker.js';
import { act, evokeAction, morphAction, faceUpAction, foretellAction, actionButtons, askAbilityX, awardsHtml, recordsHtml, statsGridHtml, boostText, cardActions, cardArt, cardHtml, castAction, changeCounter, chooseOption, choiceShown, closeReveal, commanderDamage, commanderDamageBadges, commanderDamageHtml, commanderTax, commanderTaxBadges, commanderTaxHtml, goToPhase, groupByType, libraryActions, looksDead, manaColors, manaGroups, manaCountersHtml, manaPipsHtml, pickMana, playerActions, preparedAction, preparedSpell, ptOf, quickCountersHtml, redo, setManaSources, splitStyle, phaseStrip, pipText, tapPick, tappedMana, undo, watchGame } from '/game.js';
import { DICE_TRAY_SELECTOR, diceTrayClick, diceTrayHtml, flingFromPhone } from '/dice.js';

const $ = id => document.getElementById(id);
const seatIndex = +location.pathname.split('/').pop();
const seatApi = `/api/V1/seat/${seatIndex}`;

let snap = null;
let game = null, mine = null; // GameSnapshot (with my hand) and my PlayerView
setManaSources(() => game?.mana ?? []); // casting and abilities ask which of these pay, when there's a choice
let me = null;
let decks = [], playFields = [], sleeves = [];

$('title').textContent = t('seat.default', { seat: seatIndex });

// ---- Layout: guided (tabs, a big next step, the hand as a carousel, quick actions in thumb reach) or classic (one
// long page). Remembered on this phone: one that has played here before keeps the classic page it knows, a new one
// starts guided. Tablet: for holding the hand on a tablet, the whole hand in view in a wide column with the rest beside
// it; only offered on a screen big enough, where it is what a new device starts with. All draw the same sections and
// send the same actions; guided only rearranges and adds to them. ----

const LAYOUT_KEY = 'phoneLayout';
/** Both sides count, so turning a tablet changes nothing and a phone on its side isn't one. */
const tabletSized = () => Math.min(innerWidth, innerHeight) >= 600;
if (!localStorage.getItem(LAYOUT_KEY))
    localStorage.setItem(LAYOUT_KEY, tabletSized() ? 'tablet'
        : localStorage.getItem('cardColumns') || localStorage.getItem('name') ? 'classic' : 'guided');
const layouts = () => tabletSized() ? ['guided', 'classic', 'tablet'] : ['guided', 'classic'];
/** The layout picked on this device; guided while its window is too small for the tablet one (split screen). */
function savedLayout() {
    const saved = localStorage.getItem(LAYOUT_KEY);
    return layouts().includes(saved) ? saved : 'guided';
}
let layout = savedLayout();
let guided = layout === 'guided';
let tab = 'play'; // guided: which tab shows (play, board, more); sections say where they belong with data-tab

function applyLayout() {
    const root = document.documentElement;
    root.classList.toggle('guided', guided);
    root.classList.toggle('hand-tablet', layout === 'tablet');
    root.dataset.tab = tab;
    for (const b of document.querySelectorAll('[data-layout]')) {
        b.classList.toggle('on', b.dataset.layout === layout);
        b.hidden = !layouts().includes(b.dataset.layout);
    }
    for (const b of document.querySelectorAll('[data-tab-go]')) b.classList.toggle('on', b.dataset.tabGo === tab);
    const title = t({ guided: 'layout.toGuided', classic: 'layout.toClassic', tablet: 'layout.toTablet' }[nextLayout()]);
    $('layout-toggle').title = title;
    $('layout-toggle').setAttribute('aria-label', title);
}

/** The one the ▤ button switches to. */
function nextLayout() {
    const all = layouts();
    return all[(all.indexOf(layout) + 1) % all.length];
}

function useLayout(name) {
    layout = name;
    guided = name === 'guided';
    tab = 'play';
    applyLayout();
    loadColumns();
    render();
}

function setLayout(name) {
    localStorage.setItem(LAYOUT_KEY, name);
    useLayout(name);
}

// The window got too small for the tablet layout, or big enough again. Only its width changing counts: the on-screen
// keyboard takes height away too, and that shouldn't switch the page while typing.
let lastWidth = innerWidth;
addEventListener('resize', () => {
    if (innerWidth === lastWidth) return;
    lastWidth = innerWidth;
    if (savedLayout() !== layout) useLayout(savedLayout());
    else applyLayout();
});

function setTab(name) {
    if (tab === name) return;
    tab = name;
    applyLayout();
    window.scrollTo(0, 0);
}

applyLayout();
$('layout-toggle').onclick = () => setLayout(nextLayout());
document.querySelector('.layout-pick').onclick = e => {
    const b = e.target.closest('[data-layout]');
    if (b) setLayout(b.dataset.layout);
};

// ---- Quick actions (guided): the actions this phone uses most, counted as they are used anywhere on the page.
// A few common ones start with a small head start, so a new phone has something there; real use soon outweighs it.

const USAGE_KEY = 'actionUsage';
let usage = {};
try { usage = JSON.parse(localStorage.getItem(USAGE_KEY)) ?? {}; } catch { usage = {}; }
const QUICK_SEED = { attack: 0.4, draw: 0.3, token: 0.2, untapAll: 0.1 };
const QUICK_SLOTS = 3; // and More… as the fourth

function noteUse(key) {
    usage[key] = (usage[key] ?? 0) + 1;
    localStorage.setItem(USAGE_KEY, JSON.stringify(usage));
}

/** Most used first; ties keep the list's own order. `prefix` + id is the usage key. */
const byUse = (list, prefix) => list.map((a, i) => ({ a, i, n: usage[prefix + a.id] ?? 0 }))
    .sort((x, y) => y.n - x.n || x.i - y.i).map(x => x.a);

/** Everything that can be a quick action: label, run, and whether it can be done now. Not the ones that ask "are you
 * sure?" (discard hand, lose, concede) or only make sense once (opening hand). */
const QUICK = {
    attack: { label: () => t('attack.open'), run: () => openAttack() },
    block: { label: () => t('block.open'), run: () => openBlock() },
    token: { label: () => t('tokens.create'), run: () => openTokens() },
    pick: { label: () => t('pick.open'), run: () => openPick() },
    all: { label: () => t('library.search'), run: () => browse('all') },
    top: { label: () => t('library.lookTop'), run: () => browse('top') },
    scry: { label: () => t('library.scry'), run: () => browse('scry') },
    stats: { label: () => t('stats.button'), run: () => openStats() },
};
const NOT_QUICK = new Set(['discardHand', 'lose', 'concede', 'openingHand']);
for (const [list, ok] of [[libraryActions, () => true], [playerActions, a => a.id !== 'nextTurn' || game?.activeSeat === seatIndex]])
    for (const a of list.filter(a => !NOT_QUICK.has(a.id)))
        QUICK[a.id] = { label: () => a.label, run: () => runAction(list, a.id), ok: () => ok(a) };

/** In combat, attack and block aren't up to what this phone uses most: the one that is mine to do comes first. */
function quickKeys() {
    const combat = inCombat(), mineToDo = combat ? combatQuick() : null;
    const most = Object.keys(QUICK).filter(k => (QUICK[k].ok?.() ?? true) && !(combat && (k === 'attack' || k === 'block')))
        .map(k => [k, (usage[k] ?? 0) + (QUICK_SEED[k] ?? 0)])
        .sort((a, b) => b[1] - a[1]).map(([k]) => k);
    return [...(mineToDo ? [mineToDo] : []), ...most].slice(0, QUICK_SLOTS);
}

function renderQuickBar() {
    const lit = inCombat() ? combatQuick() : null;
    setHtml($('quick-bar'), quickKeys().map(k => `<button data-quick="${k}"${k === lit ? ' class="primary"' : ''}>${esc(QUICK[k].label())}</button>`).join('')
        + `<button data-quick="more">${th('quick.more')}</button>`);
}

// ---- Toast (guided): what I just did, with Undo, for a few seconds. ----

let lastLogIndex = null, toastTimer = 0;

function noteLog(g) {
    const last = g?.log?.at(-1);
    if (guided && last && lastLogIndex != null && last.index > lastLogIndex && last.seat === seatIndex) {
        setHtml($('toast'), `<span>${esc(last.text)}</span><button data-toast-undo>${th('toast.undo')}</button>`);
        $('toast').hidden = false;
        clearTimeout(toastTimer);
        toastTimer = setTimeout(() => $('toast').hidden = true, 4000);
    } else if (last && lastLogIndex != null && last.index < lastLogIndex) $('toast').hidden = true; // undone
    lastLogIndex = last?.index ?? null;
}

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

$('ready').onclick = () => postJson(`${seatApi}/ready`, { ready: !me?.ready });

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
    $('ready').hidden = !lobby;
    const joined = snap.seats.filter(s => s.joined);
    $('start-game').hidden = !lobby || !me.ready || joined.some(s => !s.ready);
    $('last-stats').hidden = !lobby;
    $('ready').disabled = !me.deckUuid;
    $('ready').textContent = t(me.ready ? 'seat.notReady' : 'seat.ready');
    $('ready').classList.toggle('primary', !me.ready);
    if (me.joined) renderLibrary();

    const iChoose = snap.phase === 'WhoStarts' && !snap.settingUp && snap.chosenSeat === seatIndex;
    $('prompt').hidden = !iChoose;
    if (iChoose) {
        $('prompt-options').innerHTML = snap.seats.filter(s => s.joined).map(s =>
            `<button data-seat="${s.seatIndex}">${esc(s.name)}</button>`).join('');
    }

    $('status').textContent = {
        Lobby: !me.joined ? (me.name ? '' : t('seat.status.enterName'))
            : me.ready ? t('seat.status.ready')
            : me.deckUuid ? t('seat.status.tapReady')
            : t('seat.status.pickDeck'),
        Choosing: t('status.choosing'),
        WhoStarts: snap.settingUp ? t('status.settingUp') : iChoose ? t('seat.status.picked') : t('seat.status.waitingOnPick', { name: seatName(snap, snap.chosenSeat) }),
        Playing: !me.joined ? t('seat.status.gameInProgress') : game ? '' : t('status.settingUp'),
    }[snap.phase];
}

// ---- Playing ----

const sleeve = () => me?.sleeveUuid;

// Cards per row for the hand and library (1-4), remembered on this phone. Fewer columns = bigger, readable cards;
// at 1-2 columns the full-size image is used so the rules text stays sharp. The tablet layout has its own count (3-7).
let columns;
const columnsKey = () => layout === 'tablet' ? 'tabletColumns' : 'cardColumns';
function loadColumns() {
    columns = +localStorage.getItem(columnsKey()) || (layout === 'tablet' ? 4 : 3);
    document.body.style.setProperty('--cols', columns);
}
loadColumns();

const columnPicker = (value = columns, attr = 'data-cols') => `<div class="cols-picker" aria-label="${th('cols.label')}">${(layout === 'tablet' ? [3, 4, 5, 6, 7] : [1, 2, 3, 4]).map(n =>
    `<button ${attr}="${n}" class="${n === value ? 'on' : ''}">${n}</button>`).join('')}</div>`;

/** `dim`: the cards not highlighted get faded (the guided hand, when some can be played). */
const cardGrid = (cards, highlight = new Set(), { dim = false, large = columns <= 2 } = {}) => cards.map(c =>
    `<div class="card${highlight.has(c.cardId) ? ' castable' : dim ? ' dim' : ''}" data-card="${c.cardId}">${cardHtml(c, { large })}</div>`).join('');

// The hand sorted by card type (creatures first, lands last; in the order drawn within a type), or all in the order
// drawn: the button by the Hand heading, remembered on this phone. Sorted to start with.
let handByType = localStorage.getItem('handSort') !== 'order';
const sortedHand = () => handByType ? groupByType(mine.hand).flatMap(([, cards]) => cards) : [...mine.hand];

function toggleHandSort() {
    handByType = !handByType;
    localStorage.setItem('handSort', handByType ? 'type' : 'order');
    handFocus = 0;
    render();
}

// ---- The guided hand: held like a hand of cards. Two in front, big; the rest fanned out behind them, peeking past the
// edges. Swipe it sideways and it turns under the finger, then settles with two in front; tap a card behind to bring it
// forward, a card in front to open it. ----

let handFocus = 0; // the left one of the cards in front (a whole number once settled)
// How many cards the fan holds in front, side by side (1-4, the picker by the Hand heading), remembered on this phone.
let handFront = Math.min(4, Math.max(1, +localStorage.getItem('handFront') || 2));
const handCards = () => [...$('hand').children].filter(e => e.dataset.card);
const handMaxFocus = () => Math.max(0, handCards().length - handFront);
/** The focus that brings card `i` to the front, moving the hand as little as it can. */
const handFocusFor = i => i < handFocus ? i : i > handFocus + handFront - 1 ? i - handFront + 1 : handFocus;
// Card width for each count: one big, four still readable (the cards behind peek in past the edges).
const HAND_WIDTH = { 1: 'min(66vw, 21rem)', 2: 'min(42vw, 15rem)', 3: 'min(27vw, 11rem)', 4: 'min(20vw, 8.5rem)' };

function setHandFront(n) {
    handFront = n;
    localStorage.setItem('handFront', n);
    render();
    layoutHand(handFocus);
}

/** Lay the hand out with `f` as the left front card (fractional while dragging). `animate`: settle into place. */
function layoutHand(f = handFocus, animate = true) {
    const el = $('hand'), cards = handCards();
    if (!guided || !el) return;
    const n = cards.length;
    if (animate) handFocus = f = Math.max(0, Math.min(handMaxFocus(), Math.round(f)));
    el.classList.toggle('fan', true);
    el.classList.toggle('settling', animate);
    el.style.setProperty('--hw', HAND_WIDTH[handFront]);
    // The front cards centred (fewer cards than that: all of them, centred).
    const k = Math.min(handFront, n), centre = (k - 1) / 2, tilt = k > 2 ? 3 : 5;
    cards.forEach((c, i) => {
        const p = i - f - centre, a = Math.max(0, Math.abs(p) - centre), side = Math.sign(p);
        // Front cards side by side; the ones behind tucked in closer and closer, down the arc, smaller, darker.
        const x = p * 104 - side * (a * 52 - Math.min(a, 1) * 10);
        c.style.transform = `translateX(${x}%) translateY(${a * a * 3 + a * 5}%) rotate(${p * tilt}deg) scale(${1 - Math.min(a, 2.5) * 0.09})`;
        c.style.zIndex = String(50 - Math.round(Math.abs(p) * 4));
        c.style.filter = a > 0.05 ? `brightness(${1 - Math.min(a, 1) * 0.35})` : '';
        c.style.opacity = String(Math.max(0, Math.min(1, 3.2 - a)) * (c.classList.contains('dim') ? 0.5 : 1));
        c.classList.toggle('front', a < 0.5);
    });
}

{
    const el = $('hand');
    let drag = null, swallow = false;
    el.addEventListener('pointerdown', e => {
        if (!guided || !e.target.closest('.card')) return;
        drag = { x: e.clientX, y: e.clientY, id: e.pointerId, axis: null, f: handFocus, t: performance.now(),
            w: handCards()[0]?.offsetWidth || 160, last: e.clientX, lastT: performance.now(), v: 0 };
    });
    el.addEventListener('pointermove', e => {
        if (!drag || e.pointerId !== drag.id) return;
        const dx = e.clientX - drag.x, dy = e.clientY - drag.y;
        if (!drag.axis) {
            if (Math.hypot(dx, dy) < 8) return;
            drag.axis = Math.abs(dx) > Math.abs(dy) ? 'x' : 'y';
            if (drag.axis === 'x') try { el.setPointerCapture(e.pointerId); } catch { /* not a live pointer */ }
        }
        if (drag.axis !== 'x') return;
        const now = performance.now();
        drag.v = (e.clientX - drag.last) / Math.max(1, now - drag.lastT); // px per ms, for a flick
        drag.last = e.clientX; drag.lastT = now;
        let f = drag.f - dx / (drag.w * 1.04);
        const max = handMaxFocus();
        if (f < 0) f /= 3; else if (f > max) f = max + (f - max) / 3; // past the ends it gives a little
        layoutHand(f, false);
        drag.now = f;
    });
    const end = e => {
        if (!drag || e.pointerId !== drag.id) return;
        const d = drag;
        drag = null;
        if (d.axis !== 'x') return;
        swallow = true;
        setTimeout(() => { swallow = false; }, 0);
        // A flick carries on a card or two.
        const fling = Math.abs(d.v) > 0.5 ? -Math.sign(d.v) * Math.min(2, Math.abs(d.v)) : 0;
        layoutHand((d.now ?? d.f) + fling * 0.8);
    };
    el.addEventListener('pointerup', end);
    el.addEventListener('pointercancel', end);
    // A swipe isn't a tap; a card behind comes forward instead of opening.
    el.addEventListener('click', e => {
        if (!guided) return;
        if (swallow) { e.stopImmediatePropagation(); e.preventDefault(); return; }
        const card = e.target.closest('.card');
        if (card && !card.classList.contains('front')) {
            e.stopImmediatePropagation();
            layoutHand(handFocusFor(handCards().indexOf(card)));
        }
    }, true);
}

// ---- Hints: what the rules engine suggests doing next (Game/Advisor.cs), as buttons ----

// A card a hint is about: in my hand, command zone or exile, on top of my library (Realmwalker), or a graveyard (flashback, Gisa and Geralf, Havengul Lich:
// anyone's graveyard).
const hintCard = id => mine.hand.find(c => c.cardId === id) ?? mine.command.find(c => c.cardId === id) ?? mine.battlefield.find(c => c.cardId === id)
    ?? (mine.topCard?.cardId === id ? mine.topCard : undefined)
    ?? game.players.flatMap(p => [...p.exile, ...p.graveyard]).find(c => c.cardId === id);
/** One of my prepared creatures: "cast" is a copy of its prepare spell. */
const castPrepared = c => !!c.prepare?.prepared && mine.battlefield.includes(c);

// ---- Mana: one segment per mana my permanents make; lit ones are still untapped. Tapping a segment makes that
// card glow on the table, to find it. ----

function renderManaSegments() {
    const mana = game.mana ?? [];
    $('mana-section').hidden = !mana.length;
    if (!mana.length) return;
    const ready = mana.filter(m => !m.tapped && !m.sick).length;
    $('mana-left').textContent = t('mana.left', { left: ready, total: mana.length });
    keepScroll($('mana-section'), ['.mana-segs'], () => setHtml($('mana-bar'), mana.map(m => {
        // A dual land: one block, split into its colors.
        const split = m.unit === 'multi' && m.colors.length > 1;
        const cls = m.unit === '*' ? 'any' : split ? 'split' : m.unit === 'multi' ? 'multi' : m.unit;
        const label = m.unit === '*' ? pipText('*') : split ? pipText(m.colors) : m.unit === 'multi' ? '?' : pipText(m.unit);
        const state = m.tapped ? t('mana.segTapped') : m.sick ? t('mana.segSick') : '';
        return `<button class="seg pip-${cls}${m.tapped ? ' used' : ''}${m.sick ? ' sick' : ''}" ${split ? `style="${splitStyle(m.colors)}"` : ''} data-mana-seg="${m.cardId}" title="${esc(m.name)}${state ? ` (${esc(state)})` : ''}">${label}</button>`;
    }).join('')));
}

// ---- What someone just played, small; tap for a large view ----

function renderPlayedBanner() {
    const pl = game.played;
    const show = pl && pl.seat !== seatIndex;
    $('played-section').hidden = !show;
    if (!show) return;
    setHtml($('played-section'), `<div class="played-row" data-played-open>
        ${pl.cards.map(c => `<div class="card">${cardHtml(c)}</div>`).join('')}
        <span>${th(`played.${pl.kind}`, { name: esc(seatName(snap, pl.seat)), cards: pl.cards.map(c => `<b>${esc(c.name)}</b>`).join(t('list.comma')) })}</span></div>`);
}

/** Ability text the server cut short ("…"): a More button that opens the card, when it can be found. */
const moreHtml = (text, cardId, attr) => text?.endsWith('…') && cardId != null && whereIs(cardId)
    ? ` <button class="small" ${attr}>${th('ability.more')}</button>` : '';

/** Where a card I can look at is: { zone, seat } (my hand, or any player's open zones), or null. */
function whereIs(cardId) {
    if (mine.hand.some(c => c.cardId === cardId)) return { zone: 'Hand', seat: seatIndex };
    for (const p of game.players) for (const zone of OPEN_ZONES)
        if (p[zone.toLowerCase()]?.some(c => c.cardId === cardId)) return { zone, seat: p.seat };
    return null;
}

/** Open a card's sheet (Close comes back to `back`). */
function openCardAt(cardId, back = null) {
    const at = whereIs(cardId);
    if (at) return openSheet({ type: 'card', cardId, zone: at.zone, seat: at.seat, back });
}

/** "Do it" straight away, or "Choose…" when it opens a menu first (targets to pick, mana to pay with, an X). */
const doLabel = (h, ab = null) => h.doText ? esc(h.doText) : th(h.choices?.some(ch => choiceShown(ch, h.choices.map(() => [])) && ch.options?.length) || ab?.mana || ab?.hasX ? 'hint.doMenu' : 'hint.do');

/** `offset`: where these hints start in shownHints (the data-hint-go etc. indexes). */
function hintsHtml(hints, offset = 0) {
    return hints.map((h, j) => {
        const i = j + offset;
        if (h.kind === 'trigger') {
            // A triggered ability (or a spell's effect) waiting: do it (choosing targets first), skip it, or say it was done by hand.
            // The same trigger waiting several times (Blood Artist as Squirrels die): one line, "Do all ×n" as well.
            const many = (h.count ?? 1) > 1;
            const doIt = h.supported ? `<button class="primary" data-hint-go="${i}"${h.blocked ? ` disabled title="${esc(h.blocked)}"` : ''}>${doLabel(h)}</button>` : '';
            const doAll = h.supported && many ? `<button class="primary" data-hint-all="${i}">${th('hint.doAll', { n: h.count })}</button>` : '';
            const skip = h.supported ? (h.optional ? `<button data-hint-skip="${h.pendingId}">${h.skipText ? esc(h.skipText) : th('hint.skip')}</button>` : '')
                : `<button data-hint-skip="${h.pendingId}"${many ? ' data-all="1"' : ''}>${th(many ? 'hint.doneByHandAll' : 'hint.doneByHand', { n: h.count })}</button>`;
            const skipAll = h.supported && h.optional && many ? `<button data-hint-skip="${h.pendingId}" data-all="1">${th('hint.skipAll', { n: h.count })}</button>` : '';
            return `<div class="hint"><span><b>${th('hint.trigger', { card: esc(h.card ?? '') })}</b>${many ? ` <span class="badge">×${h.count}</span>` : ''} ${esc(h.text)}${moreHtml(h.text, h.cardIds?.[0], `data-hint-more="${i}"`)}${h.supported ? h.byHand ? ` <i class="muted">${th('hint.partlyByHand', { parts: esc(h.byHand.join(' ')) })}</i>` : '' : ` <i class="muted">${th('hint.byHand')}</i>`}${h.blocked ? ` <i class="muted">⏳ ${esc(h.blocked)}</i>` : ''}</span>${doIt}${doAll}${skip}${skipAll}</div>`;
        }
        if (h.kind === 'ability') return `<div class="hint"><span><b>${esc(h.card ?? '')}:</b> ${esc(h.text)}${moreHtml(h.text, h.cardIds?.[0], `data-hint-more="${i}"`)}${h.byHand ? ` <i class="muted">${th('hint.partlyByHand', { parts: esc(h.byHand.join(' ')) })}</i>` : ''}</span><button class="primary" data-hint-go="${i}">${doLabel(h, findAbility(h.cardIds[0], h.ability))}</button></div>`;
        // Foretelling: what that costs is in the text, not the card's own cost.
        const cards = h.kind === 'foretell' ? h.cardIds.map(hintCard).filter(Boolean).map(c =>
            `<button data-hint-foretell="${c.cardId}">${esc(c.name)}</button>`).join('')
            : h.kind === 'evoke' ? h.cardIds.map(hintCard).filter(c => c?.evoke).map(c =>
            `<button data-hint-evoke="${c.cardId}">${esc(c.name)} <span class="small">${esc(c.evoke.cost)}</span></button>`).join('')
            : h.kind === 'morph' ? h.cardIds.map(hintCard).filter(c => c?.morph).map(c =>
            `<button data-hint-morph="${c.cardId}">${esc(c.name)}</button>`).join('')
            : h.cardIds.map(hintCard).filter(Boolean).map(c => castPrepared(c) ? preparedSpell(c) : c).map(c =>
            `<button class="primary" data-hint-cast="${c.cardId}">${esc(c.name)}${c.flashback || c.manaCost ? ` <span class="small">${esc(c.flashback?.cost ?? c.manaCost)}</span>` : ''}</button>`).join('');
        const button = { mulligan: 'hint.mulliganDo', untap: 'action.untapAll', draw: 'action.draw', pass: 'game.nextTurn', combat: 'hint.combatDeal' }[h.kind];
        // Untap and draw: the start of the turn, easy to forget; they stand out.
        const urgent = h.kind === 'untap' || h.kind === 'draw' ? ' reminder' : '';
        return `<div class="hint${urgent}"><span>${esc(h.text)}</span>${button ? `<button class="primary${urgent}" data-hint="${h.kind}">${th(button)}</button>` : ''}${cards}</div>`;
    }).join('');
}

/** Run a hint's ability: straight away when there's nothing to choose, else open the choose sheet. */
function runHint(h, all = false) {
    const submit = h.kind === 'trigger' ? { kind: 'resolve', pendingId: h.pendingId, ...(all ? { all: true } : {}) } : { kind: 'activate', cardId: h.cardIds[0], ability: h.ability };
    // An ability with a mana cost: the same as from the card (asks which mana pays).
    const ab = h.kind === 'ability' ? findAbility(h.cardIds[0], h.ability) : null;
    return runChoices(h.card ?? '', h.text, h.choices ?? [], submit, h.kind === 'trigger' ? h.pendingId : null, null, ab, h.cardIds?.[0]);
}

/** An activated ability (AbilityView) of one of my battlefield cards. */
const findAbility = (cardId, index) => mine.battlefield.find(c => c.cardId === cardId)?.abilities?.find(a => a.index === index) ?? null;

/** Send an activation / resolve, first asking which mana pays for it when it costs mana and there's a choice.
 * `ab`: the AbilityView ({ mana, payWith }), or null. */
async function submitWithMana(submit, choices, ab, card) {
    let sources;
    const xs = submit.kind === 'activate' ? await askAbilityX(ab, card) : {};
    if (xs === null) return false;
    // With an X the game picks the mana (the planned payment is for X = 0).
    if (submit.kind === 'activate' && ab?.mana && !xs.x) {
        sources = await pickMana(t('pay.titleAbility', { card }), ab.mana, ab.payWith);
        if (sources === null) return false;
    }
    await act(seatIndex, { ...submit, choices, ...xs, ...(sources ? { sources } : {}) });
    return true;
}

/** `sourceId`: the card the ability is on (for More when its text is cut short); defaults to the activated card. */
function runChoices(card, text, choices, submit, pendingId = null, back = null, ab = null, sourceId = submit.cardId) {
    if (!choices.length) return submitWithMana(submit, [], ab, card);
    return openSheet({ type: 'choose', card, text, choices, submit, pendingId, picks: choices.map(() => []), back, ab, sourceId });
}

function setColumns(n) {
    columns = n;
    localStorage.setItem(columnsKey(), n);
    document.body.style.setProperty('--cols', n);
    render();
}

let bfSeat = seatIndex; // whose battlefield the Battlefield section shows
let bfTurn = null; // the turn bfSeat last followed: when the turn passes, the tabs move to the player whose turn it is
// "Follow turn" (after the player tabs, like a player tablet's): on unless turned off, remembered on this phone.
let bfFollow = localStorage.getItem('bfFollow') !== 'off';
let bfZone = 'Battlefield'; // and which zone: Battlefield, Graveyard, Exile, Command, or All of them
const OPEN_ZONES = ['Battlefield', 'Graveyard', 'Exile', 'Command'];
let logOpen = false, fullLog = null;
let shownHints = []; // the hints as drawn (data-hint-go indexes them)
// Guided: which suggestion is the next step. What holds up the game first, then the turn in order; a mulligan is an
// option, not a step (still listed under it).
const NEXT_ORDER = ['trigger', 'untap', 'draw', 'land', 'cast', 'ability', 'combat', 'pass', 'mulligan'];

function renderGame() {
    $('my-life').textContent = mine.life;
    const counters = Object.entries(mine.counters).map(([k, v]) => `${k} ${v}`).join(' · ');
    setHtml($('my-turn'), th('game.turnLine', { turn: game.turn, name: game.activeSeat === seatIndex ? `<b class="gold">${th('seat.yourTurn')}</b>` : esc(seatName(snap, game.activeSeat)) })
        + (counters ? `<div class="muted small">${esc(counters)}</div>` : '')
        + `<div>${commanderTaxBadges(game, seatIndex)}${commanderDamageBadges(game, mine)}</div>`);
    setHtml($('my-phases'), phaseStrip(game, game.activeSeat === seatIndex));
    $('cmd-section').hidden = snap.config.format !== 'Commander' && !game.commanders?.length;
    setHtml($('cmd-damage'), commanderDamageHtml(game, mine));
    setHtml($('cmd-tax'), commanderTaxHtml(game, seatIndex));
    $('g-undo').disabled = !game.canUndo;
    $('g-redo').disabled = !game.canRedo;

    $('hand-count').textContent = `(${mine.hand.length})`;
    $('hand-sort').classList.toggle('on', handByType);
    $('hand-sort').setAttribute('aria-pressed', handByType);
    // Guided: how many cards the hand's fan holds in front; classic: cards per row.
    setHtml($('hand-cols'), guided ? columnPicker(handFront, 'data-hand-front') : columnPicker());
    renderDead();
    renderRevealBanner();
    renderRollBanner();
    renderPlayedBanner();
    renderManaSegments();
    renderStackPanel();
    renderCombatPanel();
    // Combat has its own panel (with Deal damage), so not a hint as well.
    let hints = (game.hints ?? []).filter(h => !(game.combat && (h.kind === 'combat' || h.kind === 'combatProblem')));
    // Guided: the most pressing suggestion is the big next step (NEXT_ORDER); the rest are listed under it.
    const next = guided && hints.length > 0;
    if (next) {
        const rank = h => (NEXT_ORDER.indexOf(h.kind) + 1) || NEXT_ORDER.length + 1;
        const first = hints.reduce((best, h) => rank(h) < rank(best) ? h : best);
        hints = [first, ...hints.filter(h => h !== first)];
    }
    shownHints = hints;
    $('next-section').hidden = !next;
    setHtml($('next-step'), next ? hintsHtml(hints.slice(0, 1)) : '');
    const rest = next ? hints.slice(1) : hints;
    $('hints-section').hidden = !rest.length;
    $('hints-heading').textContent = t(next ? 'next.more' : 'hint.heading');
    setHtml($('hints'), hintsHtml(rest, next ? 1 : 0));
    // Hints name one card of each name; every copy in hand lights up.
    const playable = new Set(hints.filter(h => h.kind === 'cast' || h.kind === 'land').flatMap(h => h.cardIds).map(hintCard).filter(c => c && !castPrepared(c)).map(c => c.name));
    const lit = new Set(mine.hand.filter(c => playable.has(c.name)).map(c => c.cardId));
    if (guided) {
        // A carousel: what can be played first, the rest faded.
        const hand = sortedHand().sort((a, b) => lit.has(b.cardId) - lit.has(a.cardId));
        setHtml($('hand'), cardGrid(hand, lit, { dim: lit.size > 0, large: handFront <= 2 }));
        layoutHand(handFocus, false);
        renderQuickBar();
    } else {
        setHtml($('hand'), cardGrid(sortedHand(), lit, { large: columns <= 2 || layout === 'tablet' }));
        // Back from guided: no fan.
        $('hand').classList.remove('fan', 'settling');
        for (const c of $('hand').children) { c.style.transform = c.style.zIndex = c.style.filter = c.style.opacity = ''; c.classList.remove('front'); }
    }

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
        + `<button data-browse="top">${th('library.lookTop')}</button>`
        // Vivien, Monsters' Advocate: "You may look at the top card of your library any time".
        + (mine.topCard ? `<button data-top-card="${mine.topCard.cardId}">${th('library.topCard', { name: esc(mine.topCard.name ?? '') })}</button>` : ''));
    $('sideboard-section').hidden = !mine.sideboard?.length;
    $('side-count').textContent = `(${mine.sideboard?.length ?? 0})`;
    setHtml($('player-actions'), actionButtons(playerActions.filter(a => a.id !== 'nextTurn' || game.activeSeat === seatIndex)));
    setHtml($('dice-tray'), diceTrayHtml());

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
    // Follow the turn: a new turn shows the active player's battlefield (a tab tapped meanwhile stays until then).
    const turnKey = `${game.turn}:${game.activeSeat}`;
    if (turnKey !== bfTurn) {
        bfTurn = turnKey;
        if (bfFollow && game.players.some(p => p.seat === game.activeSeat)) bfSeat = game.activeSeat;
    }
    if (!game.players.some(p => p.seat === bfSeat)) bfSeat = seatIndex;
    const p = game.players.find(p => p.seat === bfSeat);
    const mineShown = bfSeat === seatIndex;
    setHtml($('bf-tabs'), game.players.map(pl => `<button data-bf-seat="${pl.seat}" class="${pl.seat === bfSeat ? 'on' : ''}">${
        pl.seat === seatIndex ? th('bf.you') : esc(pl.name)}</button>`).join('')
        + `<button class="follow${bfFollow ? ' on' : ''}" data-bf-follow aria-pressed="${bfFollow}">${th('tablet.followTurn')}</button>`);
    const withCount = (z, name) => z === 'Battlefield' || z === 'All' ? name : th('zone.withCount', { zone: name, count: p[z.toLowerCase()].length });
    setHtml($('bf-zones'), [...OPEN_ZONES, 'All'].map(z => `<button data-bf-zone="${z}" class="${z === bfZone ? 'on' : ''}">${
        withCount(z, th(`zoneTab.${z}`))}</button>`).join(''));
    $('bf-title').textContent = t(`zoneTitle.${bfZone}`);
    $('bf-counts').textContent = t('bf.counts', { hand: p.handCount, library: p.libraryCount });

    const pick = mineShown ? '' : `<div class="bf-pick"><button data-bf-pick>${th('bf.pickFrom', { name: esc(p.name) })}</button></div>`;
    const section = z => bfZone === 'All' ? `<h3>${withCount(z, th(`zoneTitle.${z}`))}</h3>` : '';
    keepScroll($('bf-view'), ['.mb-untapped', '.mb-tapped'], () => setHtml($('bf-view'), pick + (bfZone === 'All' ? OPEN_ZONES : [bfZone])
        .map(z => section(z) + (z === 'Battlefield' ? battlefieldHtml(p, mineShown) : pileHtml(p, z, mineShown))).join('')));
}

/** Redraw inside `box` without the sideways strips in it (`selectors`) jumping back to their start. */
function keepScroll(box, selectors, redraw) {
    const before = selectors.map(sel => box.querySelector(sel)?.scrollLeft ?? 0);
    redraw();
    selectors.forEach((sel, i) => { const el = box.querySelector(sel); if (el && before[i]) el.scrollLeft = before[i]; });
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
        <button class="mopen" data-mopen="${g.cards[0].cardId}" title="${th('mana.cardMenu')}">⋯</button>
        ${g.cards.length > 1 ? `<span class="mcount">×${g.cards.length}</span>` : ''}${manaCountersHtml(g)}
        ${g.attached.length ? `<span class="mattached">🔗 ${esc([...new Set(g.attached.map(a => a.name ?? t('card.faceDownTitle')))].join(', '))}</span>` : ''}</div>`;
    const mana = docked.length ? `<div class="phone-mana">
        <div class="mb-side mb-untapped">${groups.filter(g => !g.tapped).map(group).join('') || `<span class="muted small">${th('mana.allTapped')}</span>`}</div>
        <div class="mb-side mb-tapped"><div class="mb-sum"><span class="muted">${th('mana.tapped')}</span> ${manaPipsHtml(tappedMana(docked))}
            ${mineShown && groups.some(g => g.tapped) ? `<button data-untap-mana>${th('mana.untapLands')}</button>` : ''}</div>
            ${groups.filter(g => g.tapped).map(group).join('')}</div></div>
        ${mineShown ? `<div class="muted small">${th('mana.phoneHelp')}</div>` : ''}`
        : `<div class="muted small">${th('mana.noLands')}</div>`;

    // Auras and equipment are shown under what they're attached to (when it is on this battlefield too).
    const onField = new Set(p.battlefield.map(c => c.cardId));
    const attachedTo = c => c.attachedTo != null && onField.has(c.attachedTo);
    const cards = p.battlefield.filter(c => !c.docked && !attachedTo(c)).sort((a, b) => (a.inCombat === b.inCombat ? 0 : a.inCombat ? -1 : 1) || a.y - b.y || a.x - b.x);
    // Lands in the mana bar with something attached (Wild Growth) are listed too, so it can be seen.
    const dockedHosts = p.battlefield.filter(c => c.docked && p.battlefield.some(a => a.attachedTo === c.cardId));
    const tile = c => {
        const attached = p.battlefield.filter(a => a.attachedTo === c.cardId);
        return `<div class="bf-tile${attached.length ? ' has-attached' : ''}">
            <div class="card${c.tapped ? ' is-tapped' : ''}${c.inCombat ? ' combat' : ''}" data-bf-card="${c.cardId}">${cardHtml(c, { large: columns <= 2, stats: true, peek: mineShown })}</div>
            ${attached.map(a => `<div class="attached-chip" data-bf-card="${a.cardId}"><div class="card mini">${cardHtml(a, { peek: mineShown })}</div>
                <span>🔗 ${esc(a.name ?? t('card.faceDownTitle'))}</span></div>`).join('')}</div>`;
    };
    const all = [...dockedHosts, ...cards];
    return mana + (all.length
        ? `<div class="hand">${all.map(tile).join('')}</div>`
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
    const el = e.target.closest('[data-stack-resolve],[data-stack-pass],[data-stack-respond],[data-stack-card],[data-roll-close],[data-reveal-open],[data-reveal-close],[data-back-in],[data-go-out],[data-not-dead],[data-mopen],[data-phase],[data-life],[data-card],[data-top-card],[data-action],[data-start],[data-browse],[data-cmd-dmg],[data-cmd-tax],[data-cols],[data-hand-sort],[data-hand-front],[data-bf-seat],[data-bf-follow],[data-bf-zone],[data-bf-card],[data-bf-pick],[data-mgroup],[data-untap-mana],[data-hint],[data-hint-cast],[data-hint-foretell],[data-hint-evoke],[data-hint-morph],[data-hint-go],[data-hint-all],[data-hint-skip],[data-hint-more],[data-mana-seg],[data-played-open],[data-quick],[data-tab-go],[data-toast-undo],' + DICE_TRAY_SELECTOR);
    if (!el) return;
    if (el.dataset.quick) return el.dataset.quick === 'more' ? setTab('more') : QUICK[el.dataset.quick]?.run();
    if (el.dataset.tabGo) return setTab(el.dataset.tabGo);
    if (el.dataset.toastUndo !== undefined) {
        $('toast').hidden = true;
        return undo(seatIndex);
    }
    if (el.dataset.revealClose !== undefined) return closeReveal();
    if (el.dataset.rollClose !== undefined) return postJson('/api/V1/game/roll/close', {});
    if (el.dataset.stackPass) return postJson(`/api/V1/game/seat/${seatIndex}/pass`, { pendingId: +el.dataset.stackPass, passed: true });
    if (el.dataset.stackRespond) return postJson(`/api/V1/game/seat/${seatIndex}/pass`, { pendingId: +el.dataset.stackRespond, passed: false, respond: true });
    if (el.dataset.stackResolve) {
        const h = shownHints.find(h => h.kind === 'trigger' && h.pendingId === +el.dataset.stackResolve);
        return h && runHint(h);
    }
    if (el.dataset.stackCard) return openCardAt(+el.dataset.stackCard);
    if (el.dataset.revealOpen !== undefined) {
        const r = game.reveal;
        const zone = r && myZoneOf(r.card.cardId);
        return r && openSheet(zone ? { type: 'card', cardId: r.card.cardId, zone } : { type: 'reveal' });
    }
    if (el.dataset.backIn !== undefined) return act(seatIndex, { kind: 'lose', lost: false });
    if (el.dataset.goOut !== undefined) return confirm(t('action.loseConfirm')) && act(seatIndex, { kind: 'lose' });
    if (el.dataset.notDead !== undefined) {
        deadDismissed = el.dataset.notDead;
        return render();
    }
    if (el.dataset.mopen) return openSheet({ type: 'card', cardId: +el.dataset.mopen, zone: 'Battlefield', seat: bfSeat });
    if (el.dataset.phase) return goToPhase(game, el.dataset.phase);
    if (el.dataset.cols) return setColumns(+el.dataset.cols);
    if (el.dataset.handSort !== undefined) return toggleHandSort();
    if (el.dataset.handFront) return setHandFront(+el.dataset.handFront);
    if (el.dataset.manaSeg) return postJson(`/api/V1/game/seat/${seatIndex}/highlight`, { cardIds: [+el.dataset.manaSeg] });
    if (el.dataset.playedOpen !== undefined) return openSheet({ type: 'played' });
    if (el.dataset.hintGo) return runHint(shownHints[+el.dataset.hintGo]);
    if (el.dataset.hintMore) return openCardAt(shownHints[+el.dataset.hintMore]?.cardIds?.[0]);
    if (el.dataset.hintAll) return runHint(shownHints[+el.dataset.hintAll], true);
    if (el.dataset.hintSkip) return act(seatIndex, { kind: 'resolve', pendingId: +el.dataset.hintSkip, skip: true, ...(el.dataset.all ? { all: true } : {}) });
    if (el.dataset.hint === 'mulligan') return act(seatIndex, { kind: 'mulligan', count: 7 });
    if (el.dataset.hint) return act(seatIndex, { kind: { untap: 'untapAll', draw: 'draw', pass: 'nextTurn', combat: 'combatDamage' }[el.dataset.hint] });
    if (el.dataset.hintEvoke) {
        const c = hintCard(+el.dataset.hintEvoke);
        return c?.evoke && evokeAction(c).run(seatIndex);
    }
    if (el.dataset.hintMorph) {
        const c = hintCard(+el.dataset.hintMorph);
        return c?.morph && morphAction(c).run(seatIndex);
    }
    if (el.dataset.hintForetell) {
        const c = hintCard(+el.dataset.hintForetell);
        return c?.foretell && foretellAction(c).run(seatIndex);
    }
    if (el.dataset.hintCast) {
        const c = hintCard(+el.dataset.hintCast);
        return c && (c.faceUp && mine.battlefield.includes(c) ? faceUpAction(c) : castPrepared(c) ? preparedAction(c) : castAction(c)).run(seatIndex);
    }
    if (el.dataset.bfSeat) {
        bfSeat = +el.dataset.bfSeat;
        return render();
    }
    if (el.dataset.bfFollow !== undefined) {
        bfFollow = !bfFollow;
        localStorage.setItem('bfFollow', bfFollow ? '' : 'off');
        if (bfFollow) bfTurn = null; // turning it on jumps to the active player now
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
        if (!c) return;
        // Makes one of several colors: which one (so the tapped side adds up right).
        const colors = c.tapped ? [] : manaColors(c);
        if (colors.length) {
            return chooseOption(t('mana.whichColor', { card: c.name ?? '' }), colors.map(col => t('action.tapFor', { mana: pipText(col) })))
                .then(i => i !== null && act(seatIndex, { kind: 'tap', cardId: c.cardId, tapped: true, mana: colors[i] }));
        }
        act(seatIndex, { kind: 'tap', cardId: c.cardId, tapped: !c.tapped });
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
    if (el.dataset.topCard) return openSheet({ type: 'card', cardId: +el.dataset.topCard, zone: 'Library', back: { type: 'library', top: 1 } });
    if (el.dataset.start === 'hand') return act(seatIndex, { kind: 'mulligan', count: 7 });
    if (el.dataset.start === 'commander') return openSheet({ type: 'library', top: null, commander: true });
    if (el.dataset.browse) return browse(el.dataset.browse);
    if (el.matches(DICE_TRAY_SELECTOR)) {
        const roll = diceTrayClick(el);
        if (!roll) return;
        flingFromPhone(roll.sides, roll.count, el); // off to the table
        return act(seatIndex, { kind: 'roll', ...roll });
    }
    if (el.dataset.action) runAction(el.closest('#library-actions') ? libraryActions : playerActions, el.dataset.action);
};

$('pick-open').onclick = () => openPick();
$('attack-open').onclick = () => openAttack();
$('block-open').onclick = () => openBlock();

$('token-open').onclick = () => openTokens();

function openTokens() {
    document.body.classList.add('building'); // don't reload the page under the picker
    setBrowsing('tokens');
    openTokenPicker($('token-sheet'), { seat: seatIndex, onClose: () => {
        document.body.classList.remove('building');
        setBrowsing(null);
    } });
}

/** Library views: search it all, the top N, scry N (asks how many), or the sideboard. */
function browse(kind) {
    if (kind === 'all') return openSheet({ type: 'library', top: null });
    if (kind === 'sideboard') return openSheet({ type: 'sideboard' });
    if (kind === 'scry') {
        const n = parseInt(prompt(t('scry.howMany'), '1'));
        if (n > 0) openScry(n);
    } else if (kind === 'top') {
        const n = parseInt(prompt(t('library.topHowMany'), '3'));
        if (n > 0) openSheet({ type: 'library', top: n });
    }
}

// Count what is used, wherever it was pressed (quick bar, More tab, a hint), for the quick actions.
const QUICK_BUTTONS = { 'attack-open': 'attack', 'block-open': 'block', 'token-open': 'token', 'pick-open': 'pick', 'stats-open': 'stats' };
$('game').addEventListener('click', e => {
    const el = e.target.closest('[data-quick],[data-action],[data-browse],[data-hint],#attack-open,#block-open,#token-open,#pick-open,#stats-open');
    if (!el) return;
    const key = el.dataset.quick ?? el.dataset.action ?? el.dataset.browse ?? QUICK_BUTTONS[el.id]
        ?? { untap: 'untapAll', draw: 'draw', pass: 'nextTurn' }[el.dataset.hint];
    if (key && QUICK[key]) noteUse(key);
}, true);
installSteppers();
$('g-undo').onclick = () => undo(seatIndex);
$('g-redo').onclick = () => redo();

// ---- Sheet: one card's actions, or the library (search / top N) ----

let sheet = null; // { type: 'card', cardId, zone, seat?, back? } | { type: 'library', top, commander? } | { type: 'scry', top: [], bottom: [] } | { type: 'sideboard' }
                  // | { type: 'pick', step: 'menu' | 'choose', count, targets, from, mode, to, hidden, looked, chosen }
                  // | { type: 'played' } (what someone just cast, large)
                  // | { type: 'choose', card, text, choices: [ChoiceView], picks: [[id]], submit, pendingId } (an ability's targets)
let library = null; // my library, top first, fetched when the sheet opens and after each change while it's open
let sheetActions = [];
let cvShown = null; // the card view's last card: { cardId, tapped, dir } (see cvAfterRender)

// Tell the table this player is looking at their library (search / top N / scry), has the Attack sheet open, or
// stopped. Best effort, no alerts.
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
    if (s !== sheet) cvShown = null; // another sheet (or card): the card comes in afresh
    sheet = s;
    if (s.type === 'library') setBrowsing(s.top ? 'top' : 'search', s.top ?? 0);
    else if (s.type === 'scry') setBrowsing('scry', s.n);
    else if (s.type === 'attack') setBrowsing('attack'); // a tablet following the turn switches to the whole table
    // The table shows what kind of thing this phone is busy with (never which card).
    else if (s.type === 'block') setBrowsing('block');
    else if (s.type === 'choose') setBrowsing('choose');
    else if (s.type === 'pick') setBrowsing('pick');
    else if (s.type === 'card' && s.zone === 'Hand') setBrowsing('card');
    else if (!s.back) setBrowsing(null);
    $('sheet').hidden = false;
    document.body.classList.add('building');
    if (s.type === 'library' || s.type === 'scry' || s.type === 'fetch' || s.back) await fetchLibrary();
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

// ---- Choose: the targets / cards an ability needs (Game/Rules/Engine.cs ChoiceView), one block per choice. Options
// with the same label (library cards: "Forest" ×6) are one button; tapping it picks the next copy.

function chooseHtml() {
    const blocks = sheet.choices.map((ch, i) => {
        if (!choiceShown(ch, sheet.picks)) return '';
        const picks = sheet.picks[i];
        const groups = new Map();
        const artOf = new Map(); // label -> the card's art (cards only: search, scry, targets)
        for (const o of ch.options) {
            if (!groups.has(o.label)) groups.set(o.label, []);
            groups.get(o.label).push(o.id);
            if (o.artUuid && !artOf.has(o.label)) artOf.set(o.label, o.artUuid);
        }
        const buttons = [...groups].map(([label, ids]) => {
            const n = picks.filter(id => ids.includes(id)).length;
            const caption = `${esc(label)}${ids.length > 1 ? ` ×${ids.length}` : ''}${n ? ` · ${th('choice.picked', { n })}` : ''}`;
            const artUuid = artOf.get(label);
            return artUuid
                ? `<button class="choice-card${n ? ' primary' : ''}" data-choose="${i}" data-label="${esc(label)}"><img src="${(columns <= 2 ? cardArt.full : cardArt.thumb)(artUuid)}" alt="" draggable="false" loading="lazy"><span>${caption}</span></button>`
                : `<button class="${n ? 'primary' : ''}" data-choose="${i}" data-label="${esc(label)}">${caption}</button>`;
        }).join('');
        const power = ch.crewPower ? picks.reduce((n, id) => n + (ch.options.find(o => o.id === id)?.power ?? 0), 0) : 0;
        const help = ch.crewPower ? th('choice.crewPower', { n: ch.crewPower, power })
            : ch.min === ch.max ? th('choice.pickExactly', { n: ch.max }) : th('choice.pickUpTo', { n: ch.max });
        // Card options (art) get the same cards-per-row picker as the hand; text options stay a row of buttons.
        const cards = artOf.size > 0;
        return `<div class="row-between"><h3>${esc(ch.prompt)} <small class="muted">${help}</small></h3>${cards ? columnPicker() : ''}</div>
            <div class="options${cards ? ' choice-grid' : ''}">${buttons || `<span class="muted">${th('choice.none')}</span>`}</div>
            ${picks.length ? `<div><button class="small" data-choose-clear="${i}">${th('choice.clear')}</button></div>` : ''}`;
    }).join('');
    const ready = sheet.choices.every((ch, i) => !choiceShown(ch, sheet.picks) || sheet.picks[i].length >= Math.min(ch.min, ch.options.length)
        && (!ch.crewPower || sheet.picks[i].reduce((n, id) => n + (ch.options.find(o => o.id === id)?.power ?? 0), 0) >= ch.crewPower));
    return `<h2>${th('choice.title', { card: esc(sheet.card) })}</h2><div class="muted">${esc(sheet.text)}${moreHtml(sheet.text, sheet.sourceId, 'data-choose-more')}</div>${blocks}
        <div class="sheet-bar">
            <button data-close>${th('button.cancel')}</button>
            ${sheet.pendingId != null ? `<button data-choose-skip>${th('hint.doneByHand')}</button>` : ''}
            <button class="primary" data-choose-go ${ready ? '' : 'disabled'}>${th('choice.go')}</button>
        </div>`;
}

function onChooseClick(el) {
    if (el.dataset.chooseMore !== undefined) return openCardAt(sheet.sourceId, sheet);
    if (el.dataset.chooseGo !== undefined)
        return submitWithMana(sheet.submit, sheet.picks.map((p, i) => choiceShown(sheet.choices[i], sheet.picks) ? p : []), sheet.ab, sheet.card)
            .then(done => done && closeSheet());
    if (el.dataset.chooseSkip !== undefined)
        return act(seatIndex, { kind: 'resolve', pendingId: sheet.pendingId, skip: true }).then(closeSheet);
    if (el.dataset.chooseClear !== undefined) sheet.picks[+el.dataset.chooseClear] = [];
    else if (el.dataset.choose !== undefined) {
        const i = +el.dataset.choose, ch = sheet.choices[i], picks = sheet.picks[i];
        const ids = ch.options.filter(o => o.label === el.dataset.label).map(o => o.id);
        sheet.picks[i] = tapPick(ch, picks, ids);
    }
    renderSheet();
}

/** Buttons for a card's activated abilities (and cycling from hand); blocked ones say why. */
function abilitiesHtml(c) {
    if (!c.abilities?.length) return '';
    return `<h3>${th('ability.heading')}</h3><div class="options">${c.abilities.map(a => a.supported
        ? `<button class="primary" data-ability="${a.index}" ${a.blocked ? `disabled title="${esc(a.blocked)}"` : ''}>${esc(a.text)}</button>${a.blocked ? `<div class="small muted">${esc(a.blocked)}</div>` : ''}${a.byHand ? `<div class="small muted">${th('hint.partlyByHand', { parts: esc(a.byHand.join(' ')) })}</div>` : ''}`
        : `<div class="small muted">${esc(a.text)} ${th('ability.byHand')}</div>`).join('')}</div>`;
}

// On a card's sheet: what it is attached to, and what is attached to it (tap to open that card).
function attachedLinesHtml(c) {
    const all = game.players.flatMap(p => p.battlefield.map(x => ({ c: x, seat: p.seat })));
    const host = c.attachedTo != null ? all.find(x => x.c.cardId === c.attachedTo) : null;
    const on = all.filter(x => x.c.attachedTo === c.cardId);
    const link = x => `<button class="small" data-attached-open="${x.c.cardId}" data-attached-seat="${x.seat}">${esc(x.c.name ?? t('card.faceDownTitle'))}</button>`;
    return (host ? `<div class="small">🔗 ${th('attach.onto')} ${link(host)}</div>` : '')
        + (on.length ? `<div class="small">🔗 ${th('attach.has')} ${on.map(link).join(' ')}</div>` : '');
}

function closeSheet() {
    // Back from looking through the hand: the card looked at last is in front.
    if (sheet?.type === 'card' && sheet.zone === 'Hand') {
        const i = [...$('hand').children].findIndex(e => +e.dataset.card === sheet.cardId);
        if (i >= 0) layoutHand(handFocusFor(i));
    }
    setBrowsing(null);
    sheet = library = libraryStamp = cvShown = null;
    $('sheet').hidden = true;
    $('sheet').classList.remove('cv-zoomed');
    document.body.classList.remove('building');
}

function findMine(cardId, zone) {
    if (zone === 'Library') return library?.find(c => c.cardId === cardId);
    if (zone === 'Sideboard') return mine.sideboard?.find(c => c.cardId === cardId);
    if (zone === 'Hand') return mine.hand.find(c => c.cardId === cardId);
    return mine[zone.toLowerCase()]?.find(c => c.cardId === cardId);
}

function renderSheet() {
    if (!sheet) return;
    let html;
    sheetActions = [];
    if (sheet.type === 'scry') {
        html = scryHtml();
    } else if (sheet.type === 'choose') {
        html = chooseHtml();
    } else if (sheet.type === 'played') {
        const pl = game.played;
        if (!pl) return closeSheet();
        html = `<h2>${th(`played.${pl.kind}`, { name: esc(seatName(snap, pl.seat)), cards: pl.cards.map(c => esc(c.name)).join(t('list.comma')) })}</h2>
            ${pl.cards.map(c => `<div class="card sheet-card">${cardHtml(c, { large: true })}</div>`).join('')}`;
    } else if (sheet.type === 'card') {
        html = cardViewHtml();
        if (html == null) return sheet.back ? openSheet(sheet.back) : closeSheet();
    } else if (sheet.type === 'reveal') {
        const r = game.reveal;
        if (!r) return closeSheet();
        html = `<h2>${th('reveal.phone', { name: esc(seatName(snap, r.seat)), card: esc(r.card.name ?? '') })}</h2>
            <div class="card sheet-card">${cardHtml(r.card, { large: true })}</div>`;
    } else if (sheet.type === 'attack') {
        html = attackHtml();
    } else if (sheet.type === 'block') {
        html = blockHtml();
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
        if (onlyLegends) cards = cards.filter(c => /\bLegendary\b/.test(c.type ?? '')
            && (/\bCreature\b/.test(c.type ?? '') || c.power != null && /\b(Spacecraft|Vehicle)\b/.test(c.type ?? '')));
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
    $('sheet').dataset.type = sheet.type;
    if (sheet.type !== 'card') $('sheet').classList.remove('cv-zoomed');
    // The card view brings its own close (over the card, and in the bar at the bottom).
    setHtml($('sheet'), `${sheet.type === 'card' ? '' : `<button class="sheet-close" data-close>${th(sheet.back ? 'button.back' : 'button.close')}</button>`}${html}`);
    if (sheet.type === 'card') cvAfterRender();
}

// ---- Card view (the card sheet): the card on a stage lit by its own art, what it is as chips, and its moves
// grouped (the main one big in the bar at the bottom, in thumb reach). Swipe the card sideways for the next card in
// the same zone, down to close; tap it to see it full screen; it tilts under a finger. ----

/** The card the card view shows, and whose it is; null when it's gone. */
function cvCard() {
    const owner = sheet.seat ?? seatIndex;
    const c = OPEN_ZONES.includes(sheet.zone)
        ? game.players.find(p => p.seat === owner)?.[sheet.zone.toLowerCase()].find(c => c.cardId === sheet.cardId)
        : findMine(sheet.cardId, sheet.zone);
    return c ? { c, owner, own: owner === seatIndex } : null;
}

/** The cards next to it, in the order they are shown where it was opened from (the hand as the hand shows it). */
function cvSiblings() {
    const owner = sheet.seat ?? seatIndex;
    if (sheet.zone === 'Hand') {
        const shown = [...$('hand').querySelectorAll('[data-card]')].map(e => +e.dataset.card);
        return shown.length === mine.hand.length ? shown : mine.hand.map(c => c.cardId);
    }
    if (OPEN_ZONES.includes(sheet.zone)) {
        const cards = game.players.find(p => p.seat === owner)?.[sheet.zone.toLowerCase()] ?? [];
        // On the battlefield: the same side of the mana bar as this card (lands with lands, the rest with the rest).
        const here = cards.find(c => c.cardId === sheet.cardId);
        return cards.filter(c => sheet.zone !== 'Battlefield' || !!c.docked === !!here?.docked).map(c => c.cardId);
    }
    if (sheet.zone === 'Library' && sheet.back?.type === 'library' && library) {
        const list = sheet.back.top ? library.slice(0, sheet.back.top) : library;
        return list.map(c => c.cardId);
    }
    if (sheet.zone === 'Sideboard') return (mine.sideboard ?? []).map(c => c.cardId);
    return [sheet.cardId];
}

/** Another card of the same zone as the card view's (for the fan of cards either side of it). */
function cvCardOf(id) {
    const owner = sheet.seat ?? seatIndex;
    if (OPEN_ZONES.includes(sheet.zone)) return game.players.find(p => p.seat === owner)?.[sheet.zone.toLowerCase()].find(c => c.cardId === id);
    return findMine(id, sheet.zone);
}

const CV_FAN = 2; // cards shown either side of the one looked at, like the rest of a hand held behind it

// An icon for each of a card's moves (by action id; the colors one gets its pip).
const CV_ICONS = {
    cast: '✨', castHalf: '✨', castFused: '✨', castPaying: '💰', castPayingHalf: '💰', castPrepared: '📖', prepare: '📖', suspend: '⏳', foretell: '🔮', evoke: '🍂', castFaceDown: '🂠', play: '▶', playTapped: '⤵', playFaceDown: '🂠',
    tap: '↷', transform: '🔄', faceDown: '🂠', turnFaceUp: '🔓', turnFaceUp1: '🔓', dock: '⛲', undock: '⛲', copy: '🧬', reveal: '👁', detach: '⛓', remove: '🗑',
    taxUp: '👑', taxDown: '👑', toHand: '✋', toGraveyard: '🪦', toExile: '🌀', toCommand: '👑', toGraveyardKeep: '🪦',
    toExileKeep: '🌀', toLibraryTop: '⤒', toLibraryBottom: '⤓',
};
const cvGroup = a => /^(to[A-Z]|remove$)/.test(a.id) ? 'move' : /^(cast|play|suspend|foretell|evoke|tapFor|turnFaceUp)/.test(a.id) ? 'play' : 'more';

/** Mana symbols in an action's label ("Cast {1}{G}") as colored pips. */
const pips = html => html.replace(/\{([WUBRGC]|\d+|X)\}/g, (_, k) =>
    `<span class="pip cost-pip${/^[WUBRGC]$/.test(k) ? ` pip-${k}` : ''}">${k === 'C' ? '◇' : k}</span>`);
const costPips = text => pips(esc(text));

const cvIcon = a => a.mana ? `<span class="pip pip-${a.mana}">${esc(pipText(a.mana))}</span>` : esc(CV_ICONS[a.id] ?? '•');
const cvTile = a => `<button class="cv-tile" data-action="${esc(a.id)}"><span class="cv-icon" aria-hidden="true">${cvIcon(a)}</span><span>${costPips(a.label)}</span></button>`;

function cardViewHtml() {
    const found = cvCard();
    if (!found) return null;
    const { c, owner, own } = found;
    const onField = sheet.zone === 'Battlefield';
    // Panels that only exist on the table (counters, attach) are left out; counters get quick −/+ rows here.
    let actions = own ? cardActions(c, sheet.zone).filter(a => !a.ui) : [];
    // Guided: the moves used most from this zone first.
    if (guided) actions = byUse(actions, `card:${sheet.zone}:`);
    sheetActions = actions;

    // The main move, big at the bottom: cast it (or "Play" when the rules won't let it be cast), tap / untap it.
    const castable = !c.castBlocked;
    const primary = onField ? actions.find(a => a.id === 'tap')
        : actions.find(a => castable && /^cast/.test(a.id) && a.id !== 'castPaying' && a.id !== 'castFaceDown') ?? actions.find(a => a.id === 'evoke' && !c.evoke.blocked) ?? actions.find(a => a.id === 'castFaceDown' && !c.morph.blocked) ?? actions.find(a => a.id === 'foretell' && !c.foretell.blocked)
            ?? actions.find(a => a.id === 'play' || a.id === 'suspend');
    const rest = actions.filter(a => a !== primary);
    const groups = ['play', 'move', 'more'].map(g => [g, rest.filter(a => cvGroup(a) === g)]).filter(([, list]) => list.length);

    // In hand / command zone: why the rules won't let it be cast right now ("Play" still puts it out).
    const halves = (c.name ?? '').split(' // ');
    const blocked = own && (sheet.zone === 'Hand' || sheet.zone === 'Command' || sheet.zone === 'Library' || c.foretold) ? [
        c.castBlocked && `${c.splitBlocked !== undefined && c.split ? `<b>${esc(halves[0])}:</b> ` : ''}${esc(c.castBlocked)}`,
        !c.castBlocked && c.evoke?.blocked && esc(c.evoke.blocked),
        !c.castBlocked && c.morph?.blocked && esc(c.morph.blocked),
        c.foretell?.blocked && esc(c.foretell.blocked),
        c.split && c.splitBlocked && `<b>${esc(halves[1] ?? '')}:</b> ${esc(c.splitBlocked)}`,
        // When a half can't be cast, neither can both: said above.
        !c.castBlocked && !c.splitBlocked && c.fuse?.blocked && `<b>${esc(t('action.castFused'))}:</b> ${esc(c.fuse.blocked)}`,
    ].filter(Boolean) : own && onField && c.prepare?.prepared && c.prepare.blocked ? [`<b>${esc(c.prepare.name)}:</b> ${esc(c.prepare.blocked)}`] : [];

    const faceShown = c.name && !(c.faceDown && !own) && c.artUuid;
    const pt = onField ? ptOf(c) : null;
    const zoneName = t(`zone.${sheet.zone}`).replace(/^./, ch => ch.toUpperCase());
    const chips = [
        `<span class="cv-chip">${esc(own ? zoneName : t('cardView.theirs', { name: seatName(snap, owner), zone: zoneName }))}</span>`,
        pt && `<span class="cv-chip cv-pt ${pt.change}" title="${pt.change ? th('card.printed', { power: esc(c.power), toughness: esc(c.toughness) }) : ''}"><b>${esc(pt.power)}/${esc(pt.toughness)}</b>${pt.change ? `<small>${th('card.printed', { power: esc(c.power), toughness: esc(c.toughness) })}</small>` : ''}</span>`,
        onField && c.tapped && `<span class="cv-chip cv-warn">↷ ${th('mana.tapped')}</span>`,
        onField && c.sick && `<span class="cv-chip cv-warn">💤 ${th('cardView.sick')}</span>`,
        onField && c.inCombat && `<span class="cv-chip cv-combat">⚔ ${th(c.blocking != null ? 'combat.blocking' : 'combat.attacking')}</span>`,
        c.token && `<span class="cv-chip">${th('card.token')}</span>`,
        c.faceDown && `<span class="cv-chip">${c.foretold ? `🔮 ${th('card.foretoldTag')}` : `🂠 ${th('card.faceDownTag')}`}</span>`,
        c.chosen && `<span class="cv-chip">${th('card.chosenLine', { chosen: `<b>${esc(c.chosen)}</b>` })}</span>`,
    ].filter(Boolean).join('');

    const ids = cvSiblings(), at = ids.indexOf(c.cardId);
    const nav = ids.length > 1 && at >= 0 ? `<div class="cv-nav">
            <button class="cv-arrow" data-cv-step="-1" ${at === 0 ? 'disabled' : ''} aria-label="${th('cardView.prev')}">‹</button>
            <span class="cv-dots">${ids.length <= 12 ? ids.map((_, i) => `<i class="${i === at ? 'on' : ''}"></i>`).join('') : `${at + 1} / ${ids.length}`}</span>
            <button class="cv-arrow" data-cv-step="1" ${at === ids.length - 1 ? 'disabled' : ''} aria-label="${th('cardView.next')}">›</button>
        </div>` : '';

    // The card, big, with the cards either side of it fanned out behind it (tap one to bring it forward).
    const slot = k => {
        if (k === 0) return `<div class="cv-slot cv-card-wrap" style="--slot:0;z-index:10"><div class="card sheet-card cv-card" data-cv-zoom>${
            cardHtml(c, { peek: own, large: true, stats: onField })}<span class="cv-glare"></span></div></div>`;
        const o = at >= 0 && cvCardOf(ids[at + k]);
        return o ? `<div class="cv-slot cv-side" style="--slot:${k};z-index:${10 - Math.abs(k)}" data-cv-step="${k}"><div class="card${onField && o.tapped ? ' is-tapped' : ''}">${
            cardHtml(o, { peek: own, large: true, stats: onField })}</div></div>` : '';
    };
    const fan = [...Array(2 * CV_FAN + 1)].map((_, i) => slot(i - CV_FAN)).sort((a, b) => (a ? 0 : 1) - (b ? 0 : 1)).join('');

    const section = (key, body) => body ? `<section class="cv-section"><h4>${th(key)}</h4>${body}</section>` : '';
    const combat = onField && own ? combatButtonsHtml(c) : '';
    const details = onField ? (c.boosts ?? []).map(b => `<div class="cv-line">⬆ ${esc(boostText(b))}</div>`).join('') + attachedLinesHtml(c) : '';

    return `<div class="cv-stage${onField && c.tapped ? ' tapped' : ''}"${faceShown ? ` style="--cv-art:url('${cardArt.thumb(c.artUuid, c.transformed)}')"` : ''}>
            <button class="sheet-close cv-close" data-close aria-label="${th(sheet.back ? 'button.back' : 'button.close')}">${sheet.back ? '‹' : '✕'}</button>
            <div class="cv-fan">${fan}</div>
            ${nav}
        </div>
        <div class="cv-head">
            <h2>${esc(c.name ?? t('card.faceDownTitle'))}</h2>
            ${c.type ? `<div class="cv-type">${esc(c.type)}</div>` : ''}
            <div class="cv-chips">${chips}</div>
        </div>
        ${blocked.map(b => `<div class="cast-blocked">⚠ ${pips(b)}</div>`).join('')}
        ${combat ? `<section class="cv-section cv-combat-section">${combat}</section>` : ''}
        ${details ? `<div class="cv-details">${details}</div>` : ''}
        ${section('cardView.counters', onField && own ? quickCountersHtml(c) : '')}
        ${own ? abilitiesHtml(c) : ''}
        ${groups.map(([g, list]) => section(`cardView.${g}${g === 'play' && onField ? 'Mana' : ''}`, `<div class="cv-tiles${g === 'move' ? ' cv-move' : ''}">${list.map(cvTile).join('')}</div>`)).join('')}
        <div class="sheet-bar cv-bar">
            <button data-close>${th(sheet.back ? 'button.back' : 'button.close')}</button>
            ${primary ? `<button class="primary cv-primary" data-action="${esc(primary.id)}"><span class="cv-icon" aria-hidden="true">${cvIcon(primary)}</span> ${costPips(primary.label)}</button>` : ''}
        </div>`;
}

// What the card view showed last, to animate the change: a new card slides in, tapping turns it.
function cvAfterRender() {
    const found = cvCard(), fan = $('sheet').querySelector('.cv-fan');
    if (!found || !fan) return;
    const { c } = found, tapped = sheet.zone === 'Battlefield' && !!c.tapped;
    const changed = cvShown?.cardId !== c.cardId, dir = cvShown?.dir ?? 0, from = (cvShown?.drag ?? 0) + dir;
    const anim = changed ? (dir ? null : 'cv-enter') : cvShown.tapped !== tapped ? (tapped ? 'cv-tapping' : 'cv-untapping') : null;
    cvShown = { cardId: c.cardId, tapped };
    if (changed && dir) {
        // Stepped along the hand: every card starts where it was drawn a moment ago and slides into its new place.
        fan.classList.add('dragging');
        fan.style.setProperty('--drag', String(from));
        void fan.offsetWidth;
        fan.classList.remove('dragging');
        fan.style.setProperty('--drag', '0');
    }
    const el = anim === 'cv-enter' ? fan : fan.querySelector('.cv-card-wrap');
    if (!anim || !el) return;
    el.classList.remove('cv-enter', 'cv-tapping', 'cv-untapping');
    void el.offsetWidth; // restart the animation
    el.classList.add(anim);
    el.addEventListener('animationend', () => el.classList.remove(anim), { once: true });
}

/** Show the card `by` places along (−1 back, +1 on). */
function cvStep(by, drag = 0) {
    const ids = cvSiblings(), i = ids.indexOf(sheet.cardId), j = i + by;
    if (i < 0 || j < 0 || j >= ids.length) return false;
    sheet.cardId = ids[j];
    if (cvShown) { cvShown.dir = by; cvShown.drag = drag; }
    $('sheet').scrollTo({ top: 0 });
    renderSheet();
    return true;
}

// Gestures on the stage: sideways for the next card, down to close (at the top of the sheet), up scrolls the sheet.
// Under a still finger (or the mouse) the card tilts toward it and catches the light.
let cvDrag = null, cvSwallowClick = false;
const sheetEl = $('sheet');
const cvTilt = (card, x, y) => {
    const r = card.getBoundingClientRect();
    const px = Math.min(1, Math.max(0, (x - r.left) / r.width)), py = Math.min(1, Math.max(0, (y - r.top) / r.height));
    card.style.setProperty('--rx', `${(0.5 - py) * 14}deg`);
    card.style.setProperty('--ry', `${(px - 0.5) * 16}deg`);
    card.style.setProperty('--gx', `${px * 100}%`);
    card.style.setProperty('--gy', `${py * 100}%`);
    card.classList.add('tilting');
};
const cvUntilt = card => {
    card?.classList.remove('tilting');
    card?.style.removeProperty('--rx');
    card?.style.removeProperty('--ry');
};
sheetEl.addEventListener('pointerdown', e => {
    if (sheet?.type !== 'card' || sheetEl.classList.contains('cv-zoomed')) return;
    const stage = e.target.closest('.cv-stage');
    if (!stage || e.target.closest('button')) return;
    cvDrag = { x: e.clientX, y: e.clientY, id: e.pointerId, axis: null, scroll: sheetEl.scrollTop,
        stage, wrap: stage.querySelector('.cv-fan'), card: stage.querySelector('.cv-card'),
        width: stage.querySelector('.cv-card-wrap')?.offsetWidth || 300, drag: 0 };
    if (e.target.closest('.cv-card')) cvTilt(cvDrag.card, e.clientX, e.clientY);
});
sheetEl.addEventListener('pointermove', e => {
    if (sheet?.type !== 'card') return;
    if (!cvDrag || e.pointerId !== cvDrag.id) {
        // The mouse over the card: tilt it.
        const card = e.pointerType === 'mouse' && e.target.closest('.cv-card');
        if (card && !sheetEl.classList.contains('cv-zoomed')) cvTilt(card, e.clientX, e.clientY);
        return;
    }
    const dx = e.clientX - cvDrag.x, dy = e.clientY - cvDrag.y;
    if (!cvDrag.axis) {
        if (Math.hypot(dx, dy) < 10) return cvTilt(cvDrag.card, e.clientX, e.clientY);
        cvDrag.axis = Math.abs(dx) > Math.abs(dy) ? 'x' : 'y';
        cvUntilt(cvDrag.card);
        cvDrag.wrap.classList.add('dragging');
        try { cvDrag.stage.setPointerCapture(e.pointerId); } catch { /* not a live pointer */ }
    }
    if (cvDrag.axis === 'x') {
        const ids = cvSiblings(), i = ids.indexOf(sheet.cardId);
        const edge = (dx > 0 && i <= 0) || (dx < 0 && i >= ids.length - 1);
        // The hand turns under the finger: a card's width (as the fan spaces them) per card.
        const x = edge ? dx / 4 : dx; // nothing that way: it gives a little, then stops
        cvDrag.drag = Math.max(-1.5, Math.min(1.5, x / (cvDrag.width * 0.68)));
        cvDrag.wrap.style.setProperty('--drag', String(cvDrag.drag));
    } else if (cvDrag.scroll <= 0 && dy > 0) {
        cvDrag.wrap.style.transform = `translateY(${dy}px) scale(${1 - Math.min(0.15, dy / 1500)})`;
        sheetEl.style.setProperty('--cv-pull', String(Math.min(1, dy / 300)));
    } else sheetEl.scrollTop = cvDrag.scroll - dy;
});
const cvEnd = e => {
    if (!cvDrag || e.pointerId !== cvDrag.id) return;
    const d = cvDrag;
    cvDrag = null;
    const dx = e.clientX - d.x, dy = e.clientY - d.y;
    if (e.pointerType !== 'mouse') cvUntilt(d.card);
    if (!d.axis) return;
    cvSwallowClick = true;
    setTimeout(() => { cvSwallowClick = false; }, 0);
    d.wrap.classList.remove('dragging');
    sheetEl.style.removeProperty('--cv-pull');
    const reset = () => { d.wrap.style.transform = ''; d.wrap.style.setProperty('--drag', '0'); };
    // A long or quick swipe goes along the hand; past one and a half cards, two.
    const by = Math.abs(d.drag) >= 1.4 ? 2 : 1;
    if (e.type !== 'pointercancel' && d.axis === 'x' && Math.abs(dx) > 50 && cvStep((dx < 0 ? 1 : -1) * by, d.drag)
        || e.type !== 'pointercancel' && d.axis === 'x' && by === 2 && cvStep(dx < 0 ? 1 : -1, d.drag)) return;
    if (e.type !== 'pointercancel' && d.axis === 'y' && d.scroll <= 0 && dy > 110) {
        reset();
        return sheet.back ? openSheet(sheet.back) : closeSheet();
    }
    reset();
};
sheetEl.addEventListener('pointerup', cvEnd);
sheetEl.addEventListener('pointercancel', cvEnd);
sheetEl.addEventListener('pointerleave', e => { if (e.pointerType === 'mouse') cvUntilt(sheetEl.querySelector('.cv-card')); });
// Tap the card: full screen; tap anywhere to come back. A swipe isn't a tap.
sheetEl.addEventListener('click', e => {
    if (sheet?.type !== 'card') return;
    if (cvSwallowClick) { e.stopImmediatePropagation(); e.preventDefault(); return; }
    if (sheetEl.classList.contains('cv-zoomed')) {
        sheetEl.classList.remove('cv-zoomed');
        e.stopImmediatePropagation();
        return;
    }
    const step = e.target.closest('[data-cv-step]');
    if (step) { e.stopImmediatePropagation(); return cvStep(+step.dataset.cvStep); }
    if (e.target.closest('[data-cv-zoom]')) {
        cvUntilt(e.target.closest('.cv-card'));
        sheetEl.classList.add('cv-zoomed');
        e.stopImmediatePropagation();
    }
}, true);
document.addEventListener('keydown', e => {
    if (sheet?.type !== 'card' || sheetEl.hidden || e.target.closest('input, textarea, select')) return;
    if (e.key === 'ArrowLeft' || e.key === 'ArrowRight') cvStep(e.key === 'ArrowLeft' ? -1 : 1);
    else if (e.key === 'Escape') sheetEl.classList.contains('cv-zoomed') ? sheetEl.classList.remove('cv-zoomed') : (sheet.back ? openSheet(sheet.back) : closeSheet());
});

$('sheet').onclick = async e => {
    const el = e.target.closest('[data-attack-one],[data-attack-walker-one],[data-block-one],[data-leave-combat],[data-attack-pick],[data-attack-target],[data-attack-walker],[data-attack-go],[data-attack-back],[data-attack-all],[data-attack-none],[data-attack-peek],[data-block-target],[data-block-pick],[data-block-none],[data-block-back],[data-block-go],[data-bf-card],[data-mopen],[data-close],[data-card],[data-action],[data-cols],[data-scry-move],[data-scry-shift],[data-scry-done],[data-shuffle-close],[data-show-all],[data-to-command],[data-counter],[data-pick-count],[data-pick-target],[data-pick-from],[data-pick-mode],[data-pick-to],[data-pick-go],[data-pick-back],[data-pick-card],[data-pick-done],[data-ability],[data-choose],[data-choose-clear],[data-choose-go],[data-choose-skip],[data-choose-more],[data-attached-open]');
    if (!el) return;
    if (sheet?.type === 'choose' && el.dataset.close === undefined && el.dataset.cols === undefined) return onChooseClick(el);
    if (sheet?.type === 'attack' && el.dataset.close === undefined) return onAttackClick(el);
    if (sheet?.type === 'block' && el.dataset.close === undefined) return onBlockClick(el);
    if (el.dataset.attackOne) {
        const c = cardOnField(+sheet.cardId);
        return c && act(seatIndex, attackStep(c, attackPlace(c, +el.dataset.attackOne), game.players.find(p => p.seat === +el.dataset.attackOne)?.name ?? '')).then(closeSheet);
    }
    if (el.dataset.attackWalkerOne) {
        const c = cardOnField(+sheet.cardId);
        return c && act(seatIndex, attackStep(c, attackPlace(c, undefined, undefined, +el.dataset.attackWalkerOne), anyOnField(+el.dataset.attackWalkerOne)?.name ?? '')).then(closeSheet);
    }
    if (el.dataset.blockOne) return act(seatIndex, blockPlace(cardOnField(+sheet.cardId), +el.dataset.blockOne)).then(closeSheet);
    if (el.dataset.leaveCombat !== undefined) return act(seatIndex, leavePlace(cardOnField(+sheet.cardId))).then(closeSheet);
    if (el.dataset.attachedOpen) return openSheet({ type: 'card', cardId: +el.dataset.attachedOpen, zone: 'Battlefield', seat: +el.dataset.attachedSeat });
    if (el.dataset.ability !== undefined) {
        const c = findMine(sheet.cardId, sheet.zone);
        const ab = c?.abilities?.find(a => a.index === +el.dataset.ability);
        if (!ab) return;
        return runChoices(c.name, ab.text, ab.choices, { kind: 'activate', cardId: c.cardId, ability: ab.index }, null, null, ab)
            .then(done => { if (!ab.choices.length && done) closeSheet(); });
    }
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
    if (sheet.type === 'card') noteUse(`card:${sheet.zone}:${a.id}`);
    await a.run(seatIndex);
    if (sheet.type === 'library') return openSheet(sheet); // reshuffled: refetch
    // Looking at the top of the library (top card / top N) and sent one to the graveyard or exile: done looking.
    if (sheet.back?.type === 'library' && sheet.back.top && /^to(Graveyard|Exile)/.test(a.id)) return closeSheet();
    if (sheet.back) return openSheet(sheet.back); // moved a card out of the library / sideboard: back to the list
    // Counters, and on the card view tapping / turning it over: stay, to see it change (and do more with it).
    if (!/^(plus|minus|loyalty|charge|counter)/.test(a.id) && !(sheet.type === 'card' && /^(tap|untap|transform|faceDown)$/.test(a.id))) closeSheet();
};


// ---- Combat from the phone: attack from a card's sheet or the Attack sheet (several at once), block an attacker,
// pull a card back off the front line. The same "place" actions as dragging on the table. ----

const FRONT_Y = 0.16; // where a card on the front line sits (as table.js puts it)
const cardOnField = id => mine.battlefield.find(c => c.cardId === id);
const anyOnField = id => game.players.flatMap(p => p.battlefield).find(c => c.cardId === id);
const opponentsIn = () => game.players.filter(p => p.seat !== seatIndex && !p.lost);
const isCreature = c => c.faceDown || /\bCreature\b/.test(c.type ?? '');
const isWalker = c => !c.faceDown && /\bPlaneswalker\b/.test(c.type ?? '');
/** Attack the player `target`, or (given) their planeswalker `walker` (card id). */
const attackPlace = (c, target, x = c.x, walker = undefined) =>
    ({ kind: 'place', cardId: c.cardId, x: c.docked ? 0.5 : x, y: FRONT_Y, attackTarget: target, attackWalker: walker });
/** Opponents' planeswalkers, which can be attacked instead of the players. */
const opponentWalkers = () => opponentsIn().flatMap(o => o.battlefield.filter(isWalker).map(w => ({ w, o })));
/** Whom an attacking card of mine attacks: its planeswalker's name, else the player's (not escaped). */
const attackedName = c => c.attackWalker != null ? anyOnField(c.attackWalker)?.name ?? '?' : game.players.find(p => p.seat === c.attackTarget)?.name ?? '?';
const walkerButton = (w, o, attr) => `<button class="primary" ${attr}="${w.cardId}">${
    th('combat.attackWalker', { name: esc(w.name ?? ''), player: esc(o.name), loyalty: w.counters?.loyalty ?? 0 })}</button>`;
/** Attacking taps the creature, unless it has vigilance: the place action, then the tap, as one step. */
const hasVigilance = c => (c.keywords ?? []).includes('vigilance');
const attackActions = (c, place) => c.tapped || hasVigilance(c) ? [place] : [place, { kind: 'tap', cardId: c.cardId, tapped: true }];
const attackStep = (c, place, name) => {
    const actions = attackActions(c, place);
    return actions.length === 1 ? actions[0] : { kind: 'batch', label: t('batch.attacked', { name }), actions };
};
const blockPlace = (c, attackerId) => ({ kind: 'place', cardId: c.cardId, x: c.docked ? 0.5 : c.x, y: FRONT_Y, blocks: attackerId });
const leavePlace = c => ({ kind: 'place', cardId: c.cardId, x: c.x, y: 0.42, home: true });

/** Attackers the active player has on the front line that could be blocked by me (attacking me, or no one picked). */
const attackersAtMe = () => (game.players.find(p => p.seat === game.activeSeat)?.battlefield ?? [])
    .filter(a => a.inCombat && (a.attackTarget == null || a.attackTarget === seatIndex));

/** The turn is in its combat phase, or there are attackers on the front line. */
const inCombat = () => game.turnPhase === 'Combat' || !!game.combat;

/** What I'd do in this combat (a QUICK key): attack on my turn; block on someone else's, unless their attackers are
 * all going at other players; null when there's nothing for me to do. */
function combatQuick() {
    if (mine.lost) return null;
    if (game.activeSeat === seatIndex) return 'attack';
    return !game.combat || attackersAtMe().length ? 'block' : null;
}

/** On one of my creatures' sheet: attack each opponent, block each attacker, or leave the front line. */
function combatButtonsHtml(c) {
    if (c.inCombat) return `<div class="options"><button data-leave-combat>${th('combat.leave')}</button></div>`;
    if (!isCreature(c) || c.attachedTo != null) return '';
    if (game.activeSeat === seatIndex) {
        if (c.tapped) return '';
        return `<h3>${th('combat.heading')}</h3><div class="options">${opponentsIn().map(o =>
            `<button class="primary" data-attack-one="${o.seat}">${th('combat.attackName', { name: esc(o.name) })}</button>`).join('')}${
            opponentWalkers().map(({ w, o }) => walkerButton(w, o, 'data-attack-walker-one')).join('')}</div>`
            + (c.sick ? `<div class="small muted">${th('card.sickTitle')}</div>` : '');
    }
    const attackers = c.tapped ? [] : attackersAtMe();
    return attackers.length ? `<h3>${th('combat.heading')}</h3><div class="options">${attackers.map(a =>
        `<button class="primary" data-block-one="${a.cardId}">${th('combat.blockName', { name: esc(a.name ?? t('card.faceDownTitle')) })}</button>`).join('')}</div>` : '';
}

function openAttack() {
    return openSheet({ type: 'attack', picked: new Map(), target: null, walker: null });
}

// The Attack sheet: pick whom (a player tab, or one of their planeswalkers), then tap creatures to send them there.
// Each creature remembers whom it was picked for, so one Attack can go at several players. "All" picks every creature
// that can attack (then tap the ones to keep home). Attacking taps them, except with vigilance.

/** Whom a picked creature attacks: { target: seat } or { walker: cardId }. */
const pickOf = s => s.walker != null ? { walker: s.walker } : { target: s.target };
const pickName = p => p.walker != null ? anyOnField(p.walker)?.name ?? '?' : game.players.find(o => o.seat === p.target)?.name ?? '?';
/** Can attack now (for "All"): untapped, not summoning sick, no defender. */
const canAttackNow = c => !c.tapped && !c.sick && !(c.keywords ?? []).includes('defender');
/** The opponent picked on the Attack sheet (a planeswalker's controller when one is picked). */
const attackFoe = (s, walkers = opponentWalkers()) => {
    const w = walkers.find(x => x.w.cardId === s.walker);
    return w ? w.o : opponentsIn().find(o => o.seat === s.target);
};
/** The Attack sheet shows the picked opponent's cards (kept on or off per phone). */
let attackPeek = localStorage.attackPeek === '1';

function attackHtml() {
    const s = sheet;
    const opps = opponentsIn();
    if (!opps.some(o => o.seat === s.target)) s.target = opps[0]?.seat ?? null;
    const walkers = opponentWalkers();
    const walker = walkers.find(x => x.w.cardId === s.walker)?.w;
    if (!walker) s.walker = null;
    const myTurn = game.activeSeat === seatIndex;
    const ready = mine.battlefield.filter(c => isCreature(c) && c.attachedTo == null && !c.inCombat);
    const attacking = mine.battlefield.filter(c => c.inCombat);
    // Picks that can't go any more (tapped, gone) or whose player / planeswalker has gone drop out.
    for (const [id, p] of [...s.picked]) {
        const gone = p.walker != null ? !walkers.some(x => x.w.cardId === p.walker) : !opps.some(o => o.seat === p.target);
        if (gone || !ready.some(c => c.cardId === id && !c.tapped)) s.picked.delete(id);
    }
    const many = new Set([...s.picked.values()].map(pickName)).size > 1 || opps.length > 1 || walkers.length > 0;
    const tile = c => {
        const p = s.picked.get(c.cardId);
        return `<div class="card${p ? ' picked' : ''}${c.tapped ? ' is-tapped' : ''}" data-attack-pick="${c.cardId}">${
            cardHtml(c, { large: columns <= 2, stats: true, peek: true })}${p && many ? `<span class="attack-to">→ ${esc(pickName(p))}</span>` : ''}</div>`;
    };
    // The button: "Attack Bob with 3", or "Attack with 5 (Bob 3, Cara 2)" across several.
    const byName = new Map();
    for (const p of s.picked.values()) byName.set(pickName(p), (byName.get(pickName(p)) ?? 0) + 1);
    const goLabel = byName.size <= 1
        ? th('attack.go', { name: esc([...byName.keys()][0] ?? (walker?.name ?? opps.find(o => o.seat === s.target)?.name ?? '?')), n: s.picked.size })
        : th('attack.goMany', { n: s.picked.size, who: esc([...byName].map(([n, k]) => `${n} ${k}`).join(t('list.comma'))) });
    const allable = ready.filter(canAttackNow);
    // Whose cards to look at before attacking: the picked player's, or the picked planeswalker's controller's.
    const foe = attackFoe(s, walkers);
    const peek = foe ? `<div class="options"><button data-attack-peek>${th(attackPeek ? 'attack.peekHide' : 'attack.peekShow', { name: esc(foe.name) })}</button></div>
        ${attackPeek ? `<div class="attack-peek"><div class="muted small">${th('bf.counts', { hand: foe.handCount, library: foe.libraryCount })}</div>
            ${battlefieldHtml(foe, false)}</div>` : ''}` : '';
    return `<h2>${th('attack.title')}</h2>
        ${myTurn ? '' : `<div class="cast-blocked">⚠ ${th('attack.notYourTurn')}</div>`}
        <h3>${th('attack.who')}</h3>
        <div class="cols-picker pick-tabs">${opps.map(o => `<button data-attack-target="${o.seat}" class="${o.seat === s.target && !walker ? 'on' : ''}">${esc(o.name)}</button>`).join('')}${
            walkers.map(({ w, o }) => `<button data-attack-walker="${w.cardId}" class="${w === walker ? 'on' : ''}">${
                th('combat.attackWalker', { name: esc(w.name ?? ''), player: esc(o.name), loyalty: w.counters?.loyalty ?? 0 })}</button>`).join('')}</div>
        ${opps.length > 1 || walkers.length ? `<div class="muted small">${th('attack.manyHelp')}</div>` : ''}
        ${peek}
        <div class="row-between"><h3>${th('attack.with')}</h3>${columnPicker()}</div>
        ${allable.length ? `<div class="options"><button data-attack-all>${th('attack.all', { n: allable.length, name: esc(walker?.name ?? opps.find(o => o.seat === s.target)?.name ?? '?') })}</button>${
            s.picked.size ? `<button data-attack-none>${th('attack.clear')}</button>` : ''}</div>` : ''}
        ${ready.length ? `<div class="hand">${ready.map(tile).join('')}</div>` : `<div class="muted small">${th('attack.none')}</div>`}
        ${attacking.length ? `<h3>${th('attack.already')}</h3><div class="options">${attacking.map(c => `<button data-attack-back="${c.cardId}">${
            th('attack.pullBack', { name: esc(c.name ?? t('card.faceDownTitle')), target: esc(attackedName(c)) })}</button>`).join('')}</div>` : ''}
        <div class="sheet-bar"><button data-close>${th('button.close')}</button>
            <button class="primary" data-attack-go ${myTurn && s.picked.size ? '' : 'disabled'}>${goLabel}</button></div>`;
}

async function onAttackClick(el) {
    const s = sheet, d = el.dataset;
    if (d.cols) return setColumns(+d.cols);
    // One of the opponent's cards (or a land stack's ⋯): its sheet, then Back to the Attack sheet as it was.
    if (d.bfCard || d.mopen) {
        const foe = attackFoe(s);
        return foe && openSheet({ type: 'card', cardId: +(d.bfCard || d.mopen), zone: 'Battlefield', seat: foe.seat, back: s });
    }
    if (d.attackPeek !== undefined) {
        attackPeek = !attackPeek;
        localStorage.attackPeek = attackPeek ? '1' : '';
    } else if (d.attackPick) {
        const c = cardOnField(+d.attackPick);
        if (!c || c.tapped) return;
        if (!s.picked.delete(c.cardId) && (s.target != null || s.walker != null)) s.picked.set(c.cardId, pickOf(s));
    } else if (d.attackTarget) (s.target = +d.attackTarget, s.walker = null);
    else if (d.attackWalker) s.walker = +d.attackWalker;
    else if (d.attackAll !== undefined) {
        for (const c of mine.battlefield.filter(c => isCreature(c) && c.attachedTo == null && !c.inCombat && canAttackNow(c)))
            if (!s.picked.has(c.cardId)) s.picked.set(c.cardId, pickOf(s));
    } else if (d.attackNone !== undefined) s.picked.clear();
    else if (d.attackBack) {
        const c = cardOnField(+d.attackBack);
        if (c) await act(seatIndex, leavePlace(c));
    } else if (d.attackGo !== undefined) {
        const picks = [...s.picked].map(([id, p]) => ({ c: cardOnField(id), p })).filter(x => x.c);
        if (!picks.length) return;
        // Spread out along the front line (each player's lane), so they don't sit on top of each other.
        const lanes = new Map();
        for (const x of picks) {
            const k = x.p.walker != null ? `w${x.p.walker}` : `p${x.p.target}`;
            lanes.set(k, [...lanes.get(k) ?? [], x]);
        }
        const actions = [...lanes.values()].flatMap(xs => xs.flatMap(({ c, p }, i) => attackActions(c, p.walker != null
            ? attackPlace(c, undefined, (i + 1) / (xs.length + 1), p.walker)
            : attackPlace(c, p.target, (i + 1) / (xs.length + 1)))));
        const names = [...new Set(picks.map(x => pickName(x.p)))].join(t('list.comma'));
        await act(seatIndex, { kind: 'batch', label: t('batch.attacked', { name: names }), actions });
        s.picked.clear();
    }
    renderSheet();
}

// The Block sheet, the defender's side of the Attack sheet: pick an attacker, then tap creatures to block it. Each
// creature remembers which attacker it was picked for, so one Block can stop several. Blocking doesn't tap. A block
// that isn't allowed (flying, ...) is refused with the reason, and the picks stay to be changed.

function openBlock() {
    return openSheet({ type: 'block', picked: new Map(), target: null }); // picked: my card id -> attacker's card id
}

/** My creatures that aren't blocking yet (tapped ones are shown, but can't be picked). */
const blockersReady = () => mine.battlefield.filter(c => isCreature(c) && c.attachedTo == null && c.blocking == null);

/** An attacker's name (not escaped), numbered when several share it. */
function attackerName(id, attackers = attackersAtMe()) {
    const nameOf = a => a?.name ?? t('card.faceDownTitle');
    const a = attackers.find(a => a.cardId === id) ?? anyOnField(id);
    if (!a) return '?';
    const same = attackers.filter(x => nameOf(x) === nameOf(a));
    const i = same.indexOf(a);
    return same.length > 1 && i >= 0 ? t('block.nth', { name: nameOf(a), n: i + 1 }) : nameOf(a);
}

function blockHtml() {
    const s = sheet;
    const myTurn = game.activeSeat === seatIndex;
    const attackers = myTurn ? [] : attackersAtMe();
    if (!attackers.some(a => a.cardId === s.target)) s.target = attackers[0]?.cardId ?? null;
    const ready = blockersReady();
    const blocking = myTurn ? [] : mine.battlefield.filter(c => c.blocking != null);
    // Picks that can't block any more, or whose attacker has gone, drop out.
    for (const [id, a] of [...s.picked])
        if (!attackers.some(x => x.cardId === a) || !ready.some(c => c.cardId === id && !c.tapped)) s.picked.delete(id);
    const picks = [...s.picked.values()];
    const name = id => esc(attackerName(id, attackers));
    const large = columns <= 2;
    const attackerTile = a => {
        const n = game.players.flatMap(p => p.battlefield).filter(c => c.blocking === a.cardId).length + picks.filter(id => id === a.cardId).length;
        const label = [attackers.length > 1 ? name(a.cardId) : '', n ? th('block.count', { n }) : ''].filter(Boolean).join(' ');
        return `<div class="card${a.cardId === s.target ? ' picked' : ''}" data-block-target="${a.cardId}">${
            cardHtml(a, { large, stats: true, peek: true })}${label ? `<span class="attack-to">${label}</span>` : ''}</div>`;
    };
    const blockerTile = c => {
        const a = s.picked.get(c.cardId);
        return `<div class="card${a != null ? ' picked' : ''}${c.tapped ? ' is-tapped' : ''}" data-block-pick="${c.cardId}">${
            cardHtml(c, { large, stats: true, peek: true })}${a != null && attackers.length > 1 ? `<span class="attack-to block-to">🛡 ${name(a)}</span>` : ''}</div>`;
    };
    // The button: "Block Hill Giant with 2", or "Block with 3 (Hill Giant ×2, Serra Angel ×1)" across several.
    const by = new Map();
    for (const a of picks) by.set(a, (by.get(a) ?? 0) + 1);
    const goLabel = !attackers.length ? th('block.title')
        : by.size <= 1 ? th('block.go', { name: name([...by.keys()][0] ?? s.target), n: picks.length })
        : th('block.goMany', { n: picks.length, who: [...by].map(([a, k]) => `${name(a)} ×${k}`).join(t('list.comma')) });
    return `<h2>${th('block.title')}</h2>
        ${myTurn ? `<div class="cast-blocked">⚠ ${th('block.yourTurn')}</div>` : ''}
        <div class="row-between"><h3>${th('block.who')}</h3>${columnPicker()}</div>
        ${attackers.length ? `<div class="hand">${attackers.map(attackerTile).join('')}</div>`
            : myTurn ? '' : `<div class="muted small">${th('block.noAttackers')}</div>`}
        ${attackers.length > 1 ? `<div class="muted small">${th('block.manyHelp')}</div>` : ''}
        <h3>${th('block.with')}</h3>
        ${picks.length ? `<div class="options"><button data-block-none>${th('block.clear')}</button></div>` : ''}
        ${ready.length ? `<div class="hand">${ready.map(blockerTile).join('')}</div>` : `<div class="muted small">${th('block.none')}</div>`}
        ${blocking.length ? `<h3>${th('block.already')}</h3><div class="options">${blocking.map(c => `<button data-block-back="${c.cardId}">${
            th('block.pullBack', { name: esc(c.name ?? t('card.faceDownTitle')), target: name(c.blocking) })}</button>`).join('')}</div>` : ''}
        <div class="sheet-bar"><button data-close>${th('button.close')}</button>
            <button class="primary" data-block-go ${picks.length ? '' : 'disabled'}>${goLabel}</button></div>`;
}

async function onBlockClick(el) {
    const s = sheet, d = el.dataset;
    if (d.cols) return setColumns(+d.cols);
    if (d.blockTarget) s.target = +d.blockTarget;
    else if (d.blockPick) {
        const c = cardOnField(+d.blockPick);
        if (!c || c.tapped) return;
        // Picked for another attacker: over to this one. Picked for this one: off.
        if (s.picked.get(c.cardId) === s.target) s.picked.delete(c.cardId);
        else if (s.target != null) s.picked.set(c.cardId, s.target);
    } else if (d.blockNone !== undefined) s.picked.clear();
    else if (d.blockBack) {
        const c = cardOnField(+d.blockBack);
        if (c) await act(seatIndex, leavePlace(c));
    } else if (d.blockGo !== undefined) {
        const picks = [...s.picked].map(([id, a]) => ({ c: cardOnField(id), a })).filter(x => x.c);
        if (!picks.length) return;
        // Spread out along the front line, the ones on the same attacker side by side (in the order picked).
        const targets = [...new Set(picks.map(x => x.a))];
        const actions = targets.flatMap(a => picks.filter(x => x.a === a))
            .map(({ c, a }, i) => ({ ...blockPlace(c, a), x: (i + 1) / (picks.length + 1) }));
        const names = targets.map(a => attackerName(a)).join(t('list.comma'));
        await act(seatIndex, { kind: 'batch', label: t('batch.blocked', { name: names }), actions });
        s.picked.clear();
    }
    renderSheet();
}

/** Combat on the phone too (the table's box covers the field), from when the turn reaches combat: Attack… or Block…,
 * whichever is mine to do; then attacks, blocks, results; Deal damage on my turn. */
function renderCombatPanel() {
    const cb = game.combat;
    const quick = inCombat() ? combatQuick() : null;
    $('combat-section').hidden = !cb && !quick;
    if (!cb && !quick) return;
    // Once creatures attack, dealing the damage is the main thing; Attack… is still there to send more.
    const quickButton = quick ? `<button${cb && quick === 'attack' ? '' : ' class="primary"'} data-quick="${quick}">${esc(QUICK[quick].label())}</button>` : '';
    if (!cb) return setHtml($('combat-section'), `<h2>${th('combat.heading')}</h2>${quickButton}`);
    const name = id => esc(anyOnField(id)?.name ?? '?');
    const who = seat => esc(game.players.find(p => p.seat === seat)?.name ?? '?');
    const all = cb.attacks.map(a => a.blockers.length
        ? th('combat.blockedBy', { name: name(a.attacker), blockers: a.blockers.map(name).join(t('list.comma')) })
        : a.walkerGone ? th('combat.walkerGone', { name: name(a.attacker) })
        : th('combat.unblocked', { name: name(a.attacker), target: a.walker ? name(a.walker) : a.target ? who(a.target) : '?' }));
    // Twelve Plant tokens attacking Bob: one line, ×12.
    const counts = new Map();
    for (const l of all) counts.set(l, (counts.get(l) ?? 0) + 1);
    const lines = [...counts].map(([l, n]) => n > 1 ? `${l} <span class="badge">×${n}</span>` : l);
    const results = [
        ...Object.entries(cb.playerDamage).map(([seat, n]) => th('combat.toPlayer', { player: who(+seat), n })),
        ...Object.entries(cb.playerPoison ?? {}).map(([seat, n]) => th('combat.toPlayerPoison', { player: who(+seat), n })),
        ...Object.entries(cb.walkerDamage ?? {}).map(([id, n]) => th('combat.toWalker', { name: name(+id), n,
            left: Math.max(0, (anyOnField(+id)?.counters?.loyalty ?? 0) - n) })),
        ...Object.entries(cb.lifeGain).map(([seat, n]) => th('combat.gain', { player: who(+seat), n })),
        ...(cb.dies.length ? [`💀 ${cb.dies.map(name).join(t('list.comma'))}`] : []),
    ];
    setHtml($('combat-section'), `<h2>${th('combat.heading')}</h2>
        ${lines.map(l => `<div class="small">${l}</div>`).join('')}
        ${results.length ? `<div class="combat-results">${results.map(r => `<div>${r}</div>`).join('')}</div>` : ''}
        ${(cb.problems ?? []).map(p => `<div class="combat-problem">⚠ ${esc(p)}</div>`).join('')}
        ${quickButton}
        ${game.activeSeat === seatIndex ? `<button class="primary" data-hint="combat"${cb.problems?.length ? ' disabled' : ''}>${th('combat.deal')}</button>` : ''}`);
}

// ---- The stack: spells waiting to resolve, top (cast last) first. Everyone plays at one table, so nobody has to
// pass: the top one's caster resolves it (its Do it, with its targets) a few seconds after it went on top, unless
// someone says "wait, I want to respond" (then not until they let it, or their instant goes on top). Anyone else can
// let it resolve at once, or respond. Only the top one can resolve (the server refuses the others). ----

let stackSeen = null, stackDeadline = 0, stackTimer = 0;

function renderStackPanel() {
    const st = game.stack ?? [];
    $('stack-section').hidden = !st.length;
    clearTimeout(stackTimer);
    if (!st.length) return;
    // The grace time left, counted down here from when this snapshot came (the server sends no tick).
    if (game.stack !== stackSeen) { stackSeen = game.stack; stackDeadline = Date.now() + (st[0].waitMs ?? 0); }
    const left = Math.max(0, stackDeadline - Date.now()), secs = Math.ceil(left / 1000);
    if (left > 0) stackTimer = setTimeout(renderStackPanel, Math.min(1000, left % 1000 || 1000));
    const who = seat => seat === seatIndex ? th('bf.you') : esc(seatName(snap, seat));
    const names = seats => seats.map(s => esc(seatName(snap, s))).join(t('list.comma'));
    const item = s => {
        const mine = s.seat === seatIndex;
        let controls = '';
        if (s.top && mine) {
            const h = shownHints.find(h => h.kind === 'trigger' && h.pendingId === s.pendingId);
            const counting = s.waiting.length > 0 && left > 0;
            const ok = !s.responding.length && !counting;
            const note = s.responding.length ? `<div class="small gold">${th('stack.respondingNames', { names: names(s.responding) })}</div>`
                : counting ? `<div class="small muted">${th('stack.respondWindow', { s: secs })}</div>`
                : `<div class="small muted">${th(s.waiting.length ? 'stack.noResponse' : 'stack.allPassed')}</div>`;
            controls = `${note}${h ? `<button class="primary" data-stack-resolve="${s.pendingId}"${ok ? '' : ' disabled'}>${counting && !s.responding.length ? th('stack.resolveIn', { s: secs }) : th('stack.resolve')}</button>` : ''}`;
        } else if (s.top && !mine) {
            const respondBtn = cls => `<button class="${cls}" data-stack-respond="${s.pendingId}">${th('stack.respond')}</button>`;
            const passBtn = cls => `<button class="${cls}" data-stack-pass="${s.pendingId}">${th('stack.pass')}</button>`;
            controls = s.responding.includes(seatIndex) ? `<div class="small gold">${th('stack.youResponding')}</div>${passBtn('primary')}`
                : s.passed.includes(seatIndex) ? `<div class="small muted">${th('stack.youPassed')}</div>${respondBtn('small')}`
                : `<div class="small muted">${left > 0 ? th('stack.respondHelp', { s: secs }) : th('stack.respondHelpLate')}</div>${respondBtn('primary')}${passBtn('small')}`;
            if (s.responding.some(x => x !== seatIndex))
                controls = `<div class="small gold">${th('stack.respondingNames', { names: names(s.responding.filter(x => x !== seatIndex)) })}</div>${controls}`;
        } else controls = `<div class="small muted">${th('stack.under')}</div>`;
        return `<div class="stack-item${s.top ? ' top' : ''}">
            ${s.card ? `<div class="card" data-stack-card="${s.card.cardId}">${cardHtml(s.card)}</div>` : ''}
            <div class="stack-body"><b>${esc(s.name)}</b> <span class="muted small">${th(s.ability ? 'stack.abilityBy' : 'stack.by', { name: who(s.seat) })}</span>
                ${s.top ? ` <span class="badge">${th('stack.next')}</span>` : ''}
                <div class="small">${esc(s.text)}</div>${controls}</div></div>`;
    };
    setHtml($('stack-section'), `<h2>${th('stack.heading', { n: st.length })}</h2>${st.map(item).join('')}`);
}

// ---- The latest dice roll / coin flip, while it is out on the table (any table or phone can put it away) ----

function renderRollBanner() {
    const r = game.roll;
    $('roll-section').hidden = !r?.open;
    if (!r?.open) return;
    const name = esc(seatName(snap, r.seat));
    const what = r.sides === 2 ? r.results.map(v => t(v === 1 ? 'dice.heads' : 'dice.tails')).join(t('list.comma'))
        : r.results.length > 1 ? t('roll.phoneTotal', { results: r.results.join(t('list.comma')), total: r.results.reduce((a, b) => a + b, 0) })
        : String(r.results[0]);
    setHtml($('roll-section'), `<div class="played-row"><span>🎲 ${r.sides === 2
        ? th('roll.phoneCoin', { name, what: `<b>${esc(what)}</b>` })
        : th('roll.phoneDice', { name, count: r.results.length, sides: r.sides, what: `<b>${esc(what)}</b>` })}</span>
        <button class="small" data-roll-close>${th('roll.putAway')}</button></div>`);
}

// ---- A card shown to everyone: small here; tap it for what to do with it when it's mine (discard it...), else large.

function renderRevealBanner() {
    const r = game.reveal;
    $('reveal-section').hidden = !r;
    if (!r) return;
    const mineNow = myZoneOf(r.card.cardId);
    setHtml($('reveal-section'), `<div class="played-row" data-reveal-open>
        <div class="card">${cardHtml(r.card)}</div>
        <span>${th('reveal.phone', { name: esc(seatName(snap, r.seat)), card: `<b>${esc(r.card.name ?? '')}</b>` })}${
            mineNow ? ` <span class="muted small">${th('reveal.tapForActions')}</span>` : ''}</span>
        <button class="small" data-reveal-close>${th('reveal.hide')}</button></div>`);
}

/** Which of my zones a card is in now (null: not mine, or in my library). */
function myZoneOf(cardId) {
    for (const z of ['Hand', 'Battlefield', 'Graveyard', 'Exile', 'Command'])
        if (mine[z.toLowerCase()]?.some(c => c.cardId === cardId)) return z;
    return null;
}

// ---- Out of the game: said at the top, with the button to go out (or back in). "Looks dead" (no life, poison,
// commander damage) asks; "Not yet" hides it until the reason changes. ----

let deadDismissed = null;

function renderDead() {
    const reason = looksDead(mine);
    const show = mine.lost || (reason && reason !== deadDismissed);
    $('dead-section').hidden = !show;
    if (!show) return;
    setHtml($('dead-section'), mine.lost
        ? `<b>${th('dead.youreOut')}</b> <button data-back-in>${th('dead.backIn')}</button>`
        : `<b>${esc(reason)}</b> <span class="muted small">${th('dead.question')}</span>
           <div class="options"><button class="danger" data-go-out>${th('dead.goOut')}</button><button data-not-dead="${esc(reason)}">${th('dead.notYet')}</button></div>`);
}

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
    $('beep-toggle').textContent = t(beepOn ? 'beep.onIcon' : 'beep.offIcon');
    $('beep-toggle').title = t(beepOn ? 'beep.on' : 'beep.off');
    $('beep-toggle').setAttribute('aria-label', $('beep-toggle').title);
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
        && (prev === null ? true : g.turn > prev.turn && prev.active !== seatIndex)) {
        beep();
        if (guided) setTab('play'); // my turn: the next step and my hand
    }
    noteLog(g);

    game = g;
    mine = g?.players.find(p => p.seat === seatIndex) ?? null;
    render();
    followStats();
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

// ---- Game stats (Game/GameStats.cs): awards, everyone's numbers and the table's records, on the phone. Opens by
// itself once one player is left; after New Game, the Stats button in the lobby shows the game that just ended. Once
// the game is over it also has New Game, so a couch game never needs a hand on the TV. ----

const stats = { open: false, data: null, shownOver: false, loading: false };

async function loadStats() {
    if (stats.loading) return;
    stats.loading = true;
    try {
        stats.data = await fetch(`/api/V1/game/stats${game ? '' : '?last=true'}`).then(r => r.ok ? r.json() : null);
        if (!stats.data) stats.data = { records: await getJson('/api/V1/records'), players: [], awards: [], recordsOnly: true };
    }
    catch { stats.data = null; }
    finally { stats.loading = false; }
    renderStats();
}

function renderStats() {
    const box = $('stats-sheet'), d = stats.data;
    box.hidden = !stats.open || !d;
    if (box.hidden) return;
    const records = `<section><h3>${th('records.title')}</h3>${recordsHtml(d.records)}</section>`;
    const close = `<button data-close>${th('button.close')}</button>`;
    if (d.recordsOnly) {
        setHtml(box, `<button class="sheet-close" data-close>${th('button.close')}</button><h2>${th('records.title')}</h2>
            ${records}<div class="sheet-bar">${close}</div>`);
        return;
    }
    const title = !game ? 'stats.lastTitle' : d.over ? 'stats.overTitle' : 'stats.title';
    setHtml(box, `<button class="sheet-close" data-close>${th('button.close')}</button>
        <h2>${th(title)} <small class="muted">${th('stats.turnLine', { turn: d.turn })}</small></h2>
        <section><h3>${th('stats.awards')}</h3>${awardsHtml(d)}</section>
        <section><div class="stats-scroll">${statsGridHtml(d, seatIndex)}</div></section>
        ${records}
        <div class="sheet-bar">${close}${game && d.over ? `<button class="primary danger" data-new-game>${th('stats.newGame')}</button>` : ''}</div>`);
}

function openStats() {
    stats.open = true;
    loadStats();
}

// Follows the game: opens once when it is over (again if an undo takes that back and it ends again), and keeps the
// numbers current while open.
function followStats() {
    const over = !!game && game.players.length > 1 && game.players.filter(p => !p.lost).length <= 1;
    if (over && !stats.shownOver) { stats.shownOver = true; stats.open = true; }
    if (!over) stats.shownOver = false;
    if (stats.open) loadStats();
}

$('stats-open').onclick = openStats;
$('last-stats').onclick = openStats;
$('start-game').onclick = () => postJson('/api/V1/lobby/start').catch(() => {});
$('stats-sheet').onclick = e => {
    if (e.target.closest('[data-close]')) {
        stats.open = false;
        renderStats();
    } else if (e.target.closest('[data-new-game]') && confirm(t('table.endConfirm')))
        postJson('/api/V1/lobby/new-game').then(() => { stats.open = false; renderStats(); }, () => {});
};

// ---- Browser back button: backs out of the open dialog instead of leaving the page ----
// While any dialog is open there is one extra history entry. Back pops it, and that presses the topmost dialog's own
// back / close button (a card opened from the library list goes back to the list). In the deck builder back closes
// a card preview, otherwise cancels the builder outright (unsaved changes are dropped without asking).
// If something is still open afterwards the entry is pushed again; closing the last dialog by hand removes it.
const dialogs = ['builder', 'stats-sheet', 'token-sheet', 'sheet'].map(id => $(id)); // topmost first
const visible = el => el && el.offsetParent !== null;
const backButtons = {
    builder: '[data-act="close-preview"]',
    'token-sheet': '[data-arts-back], [data-close]',
    'stats-sheet': '[data-close]',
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
