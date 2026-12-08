// Game actions and card drawing, shared by the table (TV) and the seat phones.
//
// Every action is a {kind, ...} object POSTed for a seat (see Game/GameActions.cs). The lists below
// (cardActions, libraryActions, playerActions) are the one place actions are described, so menus, a future
// action search, "recent actions" and pinned buttons can all be built from them.

import { art, esc, postJson } from '/common.js';

export const act = (seat, action) => postJson(`/api/V1/game/seat/${seat}/action`, action);
export const undo = () => postJson('/api/V1/game/undo');
export const redo = () => postJson('/api/V1/game/redo');
export const closeReveal = () => postJson('/api/V1/game/reveal/close');

/** Calls onSnapshot with the game (null when none) now and on every change. seat = that phone's view (sees its hand). */
export function watchGame(seat, onSnapshot) {
    const events = new EventSource(`/api/V1/game/events${seat ? `?seat=${seat}` : ''}`);
    events.onmessage = e => onSnapshot(JSON.parse(e.data));
    return events;
}

// ---- Card images ----

export const cardArt = {
    thumb: (artUuid, back = false) => `/art/V1/thumb/${artUuid}${back ? '/back' : ''}`,
    full: (artUuid, back = false) => `/art/V1/${artUuid}${back ? '/back' : ''}`,
    back: cardBackUuid => `/art/V1/back/${cardBackUuid}`,
};

/** URL for the back of a card: the owner's sleeve, else the printing's card back, else null (CSS back). */
export function backUrl(card, sleeveUuid) {
    if (sleeveUuid) return art.sleeve(sleeveUuid);
    return card?.cardBackUuid ? cardArt.back(card.cardBackUuid) : null;
}

/**
 * Inner HTML for a card. Face-down cards show their back to everyone (the controller's phone gets the name and
 * can peek). Tokens without art are drawn as a named blank card.
 */
export function cardHtml(card, { sleeveUuid = null, peek = false, large = false, stats = false } = {}) {
    const showBack = card.faceDown && !peek;
    let face;
    if (showBack || !card.name) {
        const url = backUrl(card, sleeveUuid);
        face = url ? `<img src="${url}" alt="Face-down card" draggable="false">` : '<div class="card-back"></div>';
    } else if (card.artUuid) {
        face = `<img src="${(large ? cardArt.full : cardArt.thumb)(card.artUuid, card.transformed)}" alt="${esc(card.name)}" draggable="false">`;
    } else {
        face = `<div class="card-text"><b>${esc(card.name)}</b><small>Token</small></div>`;
    }
    const counters = Object.entries(card.counters ?? {}).map(([k, v]) =>
        `<span class="counter" title="${esc(k)}">${k === '+1/+1' ? `+${v}/+${v}` : k === '-1/-1' ? `-${v}/-${v}` : `${esc(k)} ${v}`}</span>`).join('');
    const tax = card.commanderTax ? `<span class="counter tax" title="Commander tax">Tax +${card.commanderTax}</span>` : '';
    return face
        + (counters || tax ? `<div class="counters">${tax}${counters}</div>` : '')
        + (stats ? ptHtml(card) : '')
        + (card.token && card.artUuid ? '<span class="token-tag">Token</span>' : '')
        + (card.faceDown && peek ? '<span class="token-tag">Face down</span>' : '');
}

// ---- Power / toughness ----
// Printed P/T (of the face that is up), plus +1/+1 and -1/-1 counters (and "+1/+0"-style counters), plus boosts.

const COUNTER_PT = /^([+-]\d+)\/([+-]\d+)$/;

/** { power, toughness, change } as text ("3", "*+2"), or null for cards without P/T. change: 'up' | 'down' | 'mixed' | ''. */
export function ptOf(card) {
    if (card.power == null || card.toughness == null) return null;
    let dp = 0, dt = 0;
    for (const [name, n] of Object.entries(card.counters ?? {})) {
        const m = COUNTER_PT.exec(name);
        if (m) { dp += +m[1] * n; dt += +m[2] * n; }
    }
    for (const b of card.boosts ?? []) { dp += b.power; dt += b.toughness; }
    const show = (base, d) => /^-?\d+$/.test(base) ? String(+base + d) : d ? `${base}${d > 0 ? '+' : ''}${d}` : base;
    const change = dp > 0 || dt > 0 ? (dp < 0 || dt < 0 ? 'mixed' : 'up') : dp < 0 || dt < 0 ? 'down' : '';
    return { power: show(card.power, dp), toughness: show(card.toughness, dt), change };
}

export function ptHtml(card) {
    const pt = ptOf(card);
    return pt ? `<span class="pt ${pt.change}">${esc(pt.power)}/${esc(pt.toughness)}</span>` : '';
}

/** "+1/+1 while Glorious Anthem is on the battlefield" lines for a card's boosts. */
export const boostText = b => `${b.power >= 0 ? '+' : ''}${b.power}/${b.toughness >= 0 ? '+' : ''}${b.toughness} `
    + (b.source ? `while ${b.source} is out` : 'until end of turn');

// ---- Mana bar ----
// Lands (and anything else a player docks there) sit in a bar along the player's edge, identical cards stacked.
// Tapping a stack taps one card of it; the tapped ones move to the tapped side, which adds up the mana they made.

/** Docked cards grouped by name and tapped state, in a stable order. */
export function manaGroups(cards) {
    const groups = new Map();
    for (const c of cards) {
        const key = `${c.tapped ? 't' : 'u'}|${c.name ?? '?'}|${c.transformed ? 1 : 0}`;
        if (!groups.has(key)) groups.set(key, { key, tapped: c.tapped, name: c.name ?? 'Face-down card', cards: [] });
        groups.get(key).cards.push(c);
    }
    const order = g => `${COLOR_ORDER(g.cards[0].produces)}|${g.name}`;
    return [...groups.values()].sort((a, b) => order(a).localeCompare(order(b)));
}

const COLOR_ORDER = produces => produces === '*' ? '6' : produces ? String('WUBRGC'.indexOf(produces[0])) + produces : '9';

/** Mana made by the tapped docked cards: { total, colors: { W: 2, G: 1, '*': 1, multi: 1 } }. */
export function tappedMana(cards) {
    const colors = {};
    let total = 0;
    for (const c of cards) {
        if (!c.tapped || !c.produces) continue;
        const k = c.produces.length === 1 ? c.produces : c.produces === '*' ? '*' : 'multi';
        colors[k] = (colors[k] ?? 0) + 1;
        total++;
    }
    return { total, colors };
}

/** Mana symbols: "3 {G}{G}{U}"-style pips. */
export function manaPipsHtml({ total, colors }) {
    if (!total) return '<span class="mb-pips muted">none</span>';
    return `<span class="mb-pips"><b>${total}</b> ` + ['W', 'U', 'B', 'R', 'G', 'C', '*', 'multi'].filter(k => colors[k]).map(k =>
        `<span class="pip pip-${k === '*' ? 'any' : k === 'multi' ? 'multi' : k}" title="${k === '*' ? 'any color' : k === 'multi' ? 'one of several colors' : k}">${k === '*' ? '✦' : k === 'multi' ? '?' : k}</span>`.repeat(colors[k])).join('') + '</span>';
}

// ---- Action lists ----
// Each entry: { id, label, run(seat) }. `seat` is who is doing it (the seat whose area / phone it was done from).

const zoneLabel = { Hand: 'hand', Graveyard: 'graveyard', Exile: 'exile', Command: 'command zone', Library: 'library', Sideboard: 'sideboard' };

/** What can be done with `card`, which is in `zone`. `owner` is the seat whose zone/battlefield it is in. */
export function cardActions(card, zone) {
    const id = card.cardId;
    const move = (to, extra = {}) => seat => act(seat, { kind: 'move', cardId: id, to, ...extra });
    const list = [];

    if (zone === 'Battlefield') {
        list.push(
            { id: 'tap', label: card.tapped ? 'Untap' : 'Tap', run: seat => act(seat, { kind: 'tap', cardId: id }) },
            // Open panels (the page handles `ui` actions itself).
            { id: 'counters', label: 'Counters & boosts…', ui: 'counters', cardId: id },
            { id: 'attach', label: card.attachedTo ? 'Attach to another…' : 'Attach to…', ui: 'attach', cardId: id },
        );
        if (card.attachedTo) list.push({ id: 'detach', label: 'Unattach', run: seat => act(seat, { kind: 'attach', cardId: id, targetCardId: null }) });
        list.push(card.docked
            ? { id: 'undock', label: 'Out of mana bar', run: seat => act(seat, { kind: 'place', cardId: id, x: 0.5, y: 0.66 }) }
            : { id: 'dock', label: 'Into mana bar', run: seat => act(seat, { kind: 'place', cardId: id, x: card.x, y: card.y, docked: true }) });
        if (card.doubleFaced) list.push({ id: 'transform', label: 'Transform', run: seat => act(seat, { kind: 'transform', cardId: id }) });
        list.push(
            { id: 'faceDown', label: card.faceDown ? 'Turn face up' : 'Turn face down', run: seat => act(seat, { kind: 'faceDown', cardId: id }) },
            { id: 'copy', label: 'Token copy', run: seat => act(seat, { kind: 'copy', cardId: id }) },
        );
    } else {
        list.push(
            { id: 'play', label: 'Play', run: move('Battlefield') },
            { id: 'playTapped', label: 'Play tapped', run: move('Battlefield', { tapped: true }) },
        );
        if (zone === 'Hand' || zone === 'Library')
            list.push({ id: 'playFaceDown', label: 'Play face down', run: move('Battlefield', { faceDown: true }) });
    }

    list.push({ id: 'reveal', label: 'Show everyone', run: seat => act(seat, { kind: 'reveal', cardId: id }) });

    if (card.commander) {
        list.push({ id: 'taxUp', label: `Commander tax +2 (${card.commanderTax + 2})`, run: seat => act(seat, { kind: 'commanderTax', cardId: id, delta: 1 }) });
        if (card.commanderTax > 0)
            list.push({ id: 'taxDown', label: 'Commander tax −2', run: seat => act(seat, { kind: 'commanderTax', cardId: id, delta: -1 }) });
    }

    if (card.token) {
        if (zone === 'Battlefield') list.push({ id: 'remove', label: 'Remove token', run: move('Graveyard') });
        return list;
    }

    for (const to of ['Hand', 'Graveyard', 'Exile', 'Command'])
        if (to !== zone) list.push({ id: `to${to}`, label: zone === 'Hand' && to === 'Graveyard' ? 'Discard' : `To ${zoneLabel[to]}`, run: move(to) });
    list.push(
        { id: 'toLibraryTop', label: 'Top of library', run: move('Library') },
        { id: 'toLibraryBottom', label: 'Bottom of library', run: move('Library', { bottom: true }) },
    );
    return list;
}

/**
 * What can be done to several battlefield cards at once (rectangle selection on the table). Each runs as one
 * "batch" action: one undo step, one log line. `bar` marks the few shown on the selection bar itself.
 */
export function bulkActions(cards) {
    const batch = (label, each) => seat => {
        const actions = cards.map(each).filter(Boolean);
        return actions.length ? act(seat, { kind: 'batch', label, actions }) : Promise.resolve();
    };
    const move = (to, extra = {}) => c => ({ kind: 'move', cardId: c.cardId, to, ...extra });
    const tap = cards.some(c => !c.tapped);
    const faceDown = cards.some(c => !c.faceDown);
    const list = [
        { id: 'tap', bar: true, label: tap ? 'Tap' : 'Untap',
            run: batch(tap ? 'tapped' : 'untapped', c => c.tapped !== tap && { kind: 'tap', cardId: c.cardId, tapped: tap }) },
        { id: 'plus1', label: '+1/+1 counter', run: batch('put a +1/+1 counter on', c => ({ kind: 'counter', cardId: c.cardId, counter: '+1/+1', delta: 1 })) },
        { id: 'minus1', label: '−1/−1 counter', run: batch('put a -1/-1 counter on', c => ({ kind: 'counter', cardId: c.cardId, counter: '-1/-1', delta: 1 })) },
        { id: 'faceDown', label: faceDown ? 'Turn face down' : 'Turn face up',
            run: batch(faceDown ? 'turned face down' : 'turned face up', c => c.faceDown !== faceDown && { kind: 'faceDown', cardId: c.cardId }) },
        { id: 'copy', label: 'Token copies', run: batch('copied', c => ({ kind: 'copy', cardId: c.cardId })) },
        { id: 'toGraveyard', bar: true, label: 'To graveyard', run: batch('put into the graveyard', move('Graveyard')) },
        { id: 'toExile', bar: true, label: 'Exile', run: batch('exiled', move('Exile')) },
        { id: 'toHand', label: 'To hand', run: batch('returned to hand', move('Hand')) },
        { id: 'toLibraryTop', label: 'Top of library', run: batch('put on top of the library', move('Library')) },
        { id: 'toLibraryBottom', label: 'Bottom of library', run: batch('put on the bottom of the library', move('Library', { bottom: true })) },
        { id: 'toCommand', label: 'To command zone', run: batch('put into the command zone', move('Command')) },
    ];
    return list;
}

export const libraryActions = [
    { id: 'draw', label: 'Draw', run: seat => act(seat, { kind: 'draw', count: 1 }) },
    { id: 'shuffle', label: 'Shuffle', run: seat => act(seat, { kind: 'shuffle' }) },
    { id: 'mill', label: 'Mill 1', run: seat => act(seat, { kind: 'mill', count: 1 }) },
    { id: 'openingHand', label: 'Draw 7 / mulligan', run: seat => act(seat, { kind: 'mulligan', count: 7 }) },
];

/** One-tap tokens at the top of the token menu (tokenpicker.js). The server finds each one's art by name. */
export const tokenPresets = ['1/1 Soldier', '2/2 Zombie', '1/1 Spirit', '3/3 Beast', 'Treasure', 'Clue', 'Food', 'Blood'];

export const playerActions = [
    { id: 'untapAll', label: 'Untap all', run: seat => act(seat, { kind: 'untapAll' }) },
    { id: 'nextTurn', label: 'Next turn', run: seat => act(seat, { kind: 'nextTurn' }) },
    { id: 'poisonUp', label: 'Poison +1', run: seat => act(seat, { kind: 'playerCounter', counter: 'poison', delta: 1 }) },
    { id: 'poisonDown', label: 'Poison −1', run: seat => act(seat, { kind: 'playerCounter', counter: 'poison', delta: -1 }) },
    { id: 'rollD6', label: 'Roll d6', run: seat => act(seat, { kind: 'roll', sides: 6 }) },
    { id: 'rollD20', label: 'Roll d20', run: seat => act(seat, { kind: 'roll', sides: 20 }) },
    { id: 'coin', label: 'Flip a coin', run: seat => act(seat, { kind: 'roll', sides: 2 }) },
];

export const actionButtons = (actions, attr = 'data-action') =>
    actions.map(a => `<button ${attr}="${esc(a.id)}">${esc(a.label)}</button>`).join('');

// ---- Commander damage ----
// Tracked on the player taking it, per commander. A commander is any card that has been put in a command zone.

export const LETHAL_COMMANDER_DAMAGE = 21;

/** Rows of "damage `player` has taken from each opposing commander", with −/+ buttons (data-cmd-dmg / data-delta). */
export function commanderDamageHtml(game, player) {
    const commanders = (game.commanders ?? []).filter(c => c.owner !== player.seat);
    if (!commanders.length)
        return '<div class="muted small">Opposing commanders show up here once they are in a command zone.</div>';
    const ownerName = seat => game.players.find(p => p.seat === seat)?.name ?? `Seat ${seat}`;
    return `<div class="cmd-dmg">${commanders.map(c => {
        const dmg = player.commanderDamage?.[c.cardId] ?? 0;
        return `<div class="cmd-row${dmg >= LETHAL_COMMANDER_DAMAGE ? ' lethal' : ''}">
            ${c.artUuid ? `<img src="${cardArt.thumb(c.artUuid)}" alt="">` : ''}
            <span class="cmd-name">${esc(c.name)}<small class="muted">${esc(ownerName(c.owner))}</small></span>
            <span class="stepper" data-stepper="cmd:${player.seat}:${c.cardId}">
            <button data-cmd-dmg="${c.cardId}" data-delta="-1" data-step="-1">−</button>
            <b>${dmg}</b>
            <button data-cmd-dmg="${c.cardId}" data-delta="1" data-step="1">+</button></span>
        </div>`;
    }).join('')}</div>`;
}

/** Short badges for damage already taken, e.g. "Atraxa 9", for showing next to a player's name. */
export const commanderDamageBadges = (game, player) => Object.entries(player.commanderDamage ?? {}).map(([id, dmg]) => {
    const c = game.commanders?.find(c => c.cardId === +id);
    return `<span class="counter${dmg >= LETHAL_COMMANDER_DAMAGE ? ' lethal' : ''}" title="Commander damage">⚔ ${esc(c?.name.split(/[ ,]/)[0] ?? '?')} ${dmg}</span>`;
}).join('');

export const commanderDamage = (seat, target, button) =>
    act(seat, { kind: 'commanderDamage', commanderCardId: +button.dataset.cmdDmg, delta: +button.dataset.delta, target });

// ---- Commander tax ----
// Counted per commander, by hand: +2 each time it is cast from the command zone.

/** Rows for `seat`'s own commanders: the tax to cast each again, with −/+ buttons (data-cmd-tax / data-delta). */
export function commanderTaxHtml(game, seat) {
    const commanders = (game.commanders ?? []).filter(c => c.owner === seat);
    if (!commanders.length) return '<div class="muted small">Your commander shows up here once it is in the command zone.</div>';
    return `<div class="cmd-dmg">${commanders.map(c => `<div class="cmd-row">
            ${c.artUuid ? `<img src="${cardArt.thumb(c.artUuid)}" alt="">` : ''}
            <span class="cmd-name">${esc(c.name)}<small class="muted">${c.tax ? `Cast ${c.tax / 2}×, costs {${c.tax}} more` : 'Not cast yet'}</small></span>
            <span class="stepper" data-stepper="tax:${c.cardId}">
            <button data-cmd-tax="${c.cardId}" data-delta="-1" data-step="-2"${c.tax ? '' : ' disabled'}>−2</button>
            <b>+${c.tax}</b>
            <button data-cmd-tax="${c.cardId}" data-delta="1" data-step="2">+2</button></span>
        </div>`).join('')}</div>`;
}

/** Short badges for `seat`'s commanders with tax, e.g. "Tax Atraxa +4", for showing next to a player's name. */
export const commanderTaxBadges = (game, seat) => (game.commanders ?? []).filter(c => c.owner === seat && c.tax).map(c =>
    `<span class="counter tax" title="Commander tax: ${esc(c.name)}">Tax ${esc(c.name.split(/[ ,]/)[0])} +${c.tax}</span>`).join('');

export const commanderTax = (seat, button) =>
    act(seat, { kind: 'commanderTax', cardId: +button.dataset.cmdTax, delta: +button.dataset.delta });

// ---- Counters on cards ----

/** Counter names offered with one tap; names used recently at this table come first. */
export const COUNTER_PRESETS = ['+1/+1', '-1/-1', 'loyalty', 'charge', 'shield', 'stun', 'oil', 'time', 'lore',
    'flying', 'lifelink', 'deathtouch', 'first strike', 'indestructible', 'quest', 'level', 'fade', 'age', 'ice', 'page'];

const RECENT_KEY = 'recentCounters';

export function recentCounters() {
    try { return JSON.parse(localStorage.getItem(RECENT_KEY)) ?? []; } catch { return []; }
}

export function rememberCounter(name) {
    localStorage.setItem(RECENT_KEY, JSON.stringify([name, ...recentCounters().filter(n => n !== name)].slice(0, 8)));
}

/** Counter names are kept lower case ("Shield" and "shield" are the same counter), except "+1/+1"-style ones. */
export const counterName = text => text.trim().replace(/\s+/g, ' ').toLowerCase().slice(0, 20);

export function changeCounter(seat, cardId, counter, delta) {
    if (delta > 0) rememberCounter(counter);
    return act(seat, { kind: 'counter', cardId, counter, delta });
}

/** −/+ rows for the counters on a card (data-counter / data-delta), plus a +1/+1 row if it has none yet. */
export function quickCountersHtml(card, keyPrefix = '') {
    const on = Object.entries(card.counters ?? {});
    if (!on.some(([k]) => k === '+1/+1')) on.unshift(['+1/+1', 0]);
    return `<div class="cmd-dmg quick-counters">${on.map(([name, n]) => `<div class="cmd-row">
        <span class="cmd-name">${esc(name)}</span>
        <span class="stepper" data-stepper="${esc(keyPrefix)}ctr:${card.cardId}:${esc(name)}">
        <button data-counter="${esc(name)}" data-delta="-1" data-step="-1"${n ? '' : ' disabled'}>−</button><b>${n}</b>
        <button data-counter="${esc(name)}" data-delta="1" data-step="1">+</button></span></div>`).join('')}</div>`;
}

/** Graveyard / exile grouped by card type, for "sort by type". */
const TYPE_ORDER = ['Creature', 'Planeswalker', 'Battle', 'Instant', 'Sorcery', 'Artifact', 'Enchantment', 'Land'];

export function groupByType(cards) {
    const groups = new Map([...TYPE_ORDER, 'Other'].map(t => [t, []]));
    for (const c of cards) groups.get(TYPE_ORDER.find(t => (c.type ?? '').includes(t)) ?? 'Other').push(c);
    return [...groups].filter(([, list]) => list.length);
}
