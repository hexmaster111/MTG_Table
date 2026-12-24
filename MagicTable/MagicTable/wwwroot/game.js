// Game actions and card drawing, shared by the table (TV) and the seat phones.
//
// Every action is a {kind, ...} object POSTed for a seat (see Game/GameActions.cs). The lists below
// (cardActions, libraryActions, playerActions) are the one place actions are described, so menus, a future
// action search, "recent actions" and pinned buttons can all be built from them.

import { art, esc, postJson, t, th } from '/common.js';

export const act = (seat, action) => postJson(`/api/V1/game/seat/${seat}/action`, action);
/** seat: the phone pressing it (counted in its stats); none from the table, which counts it for whoever did the action. */
export const undo = seat => postJson(seat == null ? '/api/V1/game/undo' : `/api/V1/game/undo?seat=${seat}`);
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
        face = url ? `<img src="${url}" alt="${th('card.faceDownTitle')}" draggable="false">` : '<div class="card-back"></div>';
    } else if (card.artUuid) {
        face = `<img src="${(large ? cardArt.full : cardArt.thumb)(card.artUuid, card.transformed)}" alt="${esc(card.name)}"${card.flipped ? ' class="flipped"' : ''} draggable="false">`;
    } else {
        face = `<div class="card-text"><b>${esc(card.name)}</b><small>${th('card.token')}</small></div>`;
    }
    const counters = Object.entries(card.counters ?? {}).map(([k, v]) =>
        `<span class="counter" title="${esc(k)}">${k === '+1/+1' ? `+${v}/+${v}` : k === '-1/-1' ? `-${v}/-${v}` : `${esc(k)} ${v}`}</span>`).join('');
    const tax = card.commanderTax ? `<span class="counter tax" title="${th('commander.taxHeading')}">${th('card.taxBadge', { tax: card.commanderTax })}</span>` : '';
    return face
        + (counters || tax ? `<div class="counters">${tax}${counters}</div>` : '')
        + (stats ? ptHtml(card) + keywordsHtml(card, large) : '')
        + (card.token && card.artUuid ? `<span class="token-tag">${th('card.token')}</span>` : '')
        + (card.sick ? `<span class="sick-tag" title="${th('card.sickTitle')}">💤</span>` : '')
        + (card.chosen ? `<span class="chosen-tag" title="${th('card.chosenTitle', { chosen: esc(card.chosen) })}">${esc(card.chosen)}</span>` : '')
        + (card.foretold ? `<span class="token-tag">${th('card.foretoldTag')}</span>`
            : card.faceDown && peek ? `<span class="token-tag">${th('card.faceDownTag')}</span>` : '');
}

// ---- Keywords ----
// A battlefield card's keywords (printed, gained, given by another card, or a keyword counter) as colored rings
// around its edge, innermost first, and a badge for each down its left side.

const KEYWORDS = {
    flying: ['#7cc4f5', '🪽'], reach: ['#5fae4f', '🕸️'], deathtouch: ['#a05ad8', '☠️'], trample: ['#c98a3c', '🐘'],
    first: ['#f0d060', '⚔️'], double: ['#ff9a3c', '⚔️'], vigilance: ['#f4f1e4', '👁️'], lifelink: ['#f08cb4', '❤️'], infect: ['#8fbf2f', '☣️'],
    menace: ['#d8443a', '😈'], hexproof: ['#3fc2b8', '🛡️'], shroud: ['#8aa0b0', '🌫️'], indestructible: ['#c9ced6', '💎'],
    haste: ['#ff6a3c', '⚡'], defender: ['#8a7c6a', '🧱'], intimidate: ['#5a4a7a', '👊'], skulk: ['#4a5a4a', '🐾'], shadow: ['#3a3550', '👤'],
    protection: ['#e8d27a', '🔰'], goaded: ['#e0402a', '🎯'], prepared: ['#b48cff', '📖'],
    allTypes: ['#d46cd0', '🧬'], noTypes: ['#77757f', '🚫'],
};
const RINGS = 3; // more than this and the art disappears; the rest only get a badge

/** Its keywords this page knows how to show, in KEYWORDS order. */
export function keywordsOf(card) {
    // "protection from black": one protection ring, whatever it's from.
    const has = new Set([...(card.keywords ?? []).map(k => k.startsWith('protection from ') ? 'protection' : k), ...Object.entries(card.counters ?? {}).filter(([, n]) => n > 0).map(([k]) => k)]);
    return Object.keys(KEYWORDS).filter(k => has.has(k));
}

function keywordsHtml(card, large) {
    const kws = keywordsOf(card);
    if (!kws.length) return '';
    const rings = kws.slice(0, RINGS).map((k, i) => `inset 0 0 0 calc(var(--kw-w) * ${i + 1}) ${KEYWORDS[k][0]}`);
    // Protection: what from, too ("Protection: black, Demons").
    const from = (card.keywords ?? []).filter(k => k.startsWith('protection from ')).map(k => k.slice(16));
    const name = k => k === 'protection' && from.length ? `${th('kw.protection')}: ${esc(from.join(', '))}` : th(`kw.${k}`);
    const badges = kws.map(k => `<span class="kw-badge" style="--kw:${KEYWORDS[k][0]}" title="${name(k)}">${KEYWORDS[k][1]}${large ? ` ${name(k)}` : ''}</span>`);
    return `<div class="kw-frame" style="box-shadow:${rings.join(',')}"></div><div class="kw-badges">${badges.join('')}</div>`;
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
export const boostText = b => {
    const pt = `${b.power >= 0 ? '+' : ''}${b.power}/${b.toughness >= 0 ? '+' : ''}${b.toughness}`;
    if (b.damage) return t('boost.damage', { n: -b.toughness });
    if (b.static) return t('boost.static', { pt, source: b.source ?? '' });
    return b.source ? t('boost.while', { pt, source: b.source }) : t('boost.eot', { pt });
};

// ---- Mana bar ----
// Lands (and anything else a player docks there) sit in a bar along the player's edge, identical cards stacked.
// Tapping a stack taps one card of it; the tapped ones move to the tapped side, which adds up the mana they made.

/** Docked cards grouped by name and tapped state, in a stable order. Cards attached to a docked card (Wild Growth
 * on a Forest) aren't stacks of their own: they're the group's `attached`, and the enchanted lands stack apart from
 * the plain ones. */
export function manaGroups(cards) {
    const ids = new Set(cards.map(c => c.cardId));
    const on = new Map();
    for (const c of cards) if (c.attachedTo != null && ids.has(c.attachedTo)) on.set(c.attachedTo, [...on.get(c.attachedTo) ?? [], c]);
    const groups = new Map();
    for (const c of cards) {
        if (c.attachedTo != null && ids.has(c.attachedTo)) continue;
        const attached = on.get(c.cardId) ?? [];
        const names = attached.map(a => a.name ?? '?').sort().join('+');
        // Counters on it (Llanowar Reborn's graft counter, charge counters): a stack of its own, so they show.
        const counters = Object.entries(c.counters ?? {}).filter(([, n]) => n > 0).sort(([a], [b]) => a.localeCompare(b));
        const key = `${c.tapped ? 't' : 'u'}|${c.name ?? '?'}|${c.transformed || c.flipped ? 1 : 0}|${names}|${counters.map(([k, n]) => `${k}=${n}`).join(',')}`;
        if (!groups.has(key)) groups.set(key, { key, tapped: c.tapped, name: c.name ?? t('card.faceDownTitle'), cards: [], attached: [], counters });
        groups.get(key).cards.push(c);
        groups.get(key).attached.push(...attached);
    }
    const order = g => `${COLOR_ORDER(g.cards[0].produces)}|${g.name}`;
    return [...groups.values()].sort((a, b) => order(a).localeCompare(order(b)));
}

/** A mana bar stack's counters (each card of it has them), as a tag across its foot. */
export function manaCountersHtml(g) {
    if (!g.counters?.length) return '';
    const text = g.counters.map(([k, v]) => k === '+1/+1' ? `+${v}/+${v}` : k === '-1/-1' ? `-${v}/-${v}` : `${k} ${v}`).join(' · ');
    return `<span class="mcounters" title="${esc(text)}">${esc(text)}</span>`;
}

const COLOR_ORDER = produces => produces === '*' ? '6' : produces ? String('WUBRGC'.indexOf(produces[0])) + produces : '9';

/** Mana made by the tapped docked cards: { total, colors: { W: 2, G: 1, '*': 1, multi: 1 } }. */
export function tappedMana(cards) {
    const colors = {};
    let total = 0;
    for (const c of cards) {
        if (!c.tapped || !c.produces) continue;
        // Exact units when one tap makes more than one mana (Sol Ring "CC", Karoo "RG"); a dual land makes one of
        // its colors: one block with both ("WB").
        // "GC,G": a block that can be G or C, then a G (a two-color land with Wild Growth).
        let units = c.manaUnits ? (c.manaUnits.includes(',') ? c.manaUnits.split(',') : [...c.manaUnits]) : [c.produces];
        // Tapped by hand for one of its colors: that color.
        if (c.tappedFor && units.length && units[0].length > 1 || c.tappedFor && units[0] === '*') units = [c.tappedFor, ...units.slice(1)];
        for (const k of units) {
            colors[k] = (colors[k] ?? 0) + 1;
            total++;
        }
    }
    return { total, colors };
}

/** Mana symbols: "3 {G}{G}{U}"-style pips. */
export function manaPipsHtml({ total, colors }) {
    if (!total) return `<span class="mb-pips muted">${th('mana.none')}</span>`;
    const order = k => k === '*' ? 9 : k.length > 1 ? 10 + 'WUBRGC'.indexOf(k[0]) : 'WUBRGC'.indexOf(k);
    return `<span class="mb-pips"><b>${total}</b> ` + Object.keys(colors).sort((a, b) => order(a) - order(b) || a.localeCompare(b))
        .map(k => pipHtml(k).repeat(colors[k])).join('') + '</span>';
}

const PIP_HEX = { W: '#f8f2d4', U: '#a6d3f0', B: '#a99f9b', R: '#f2a189', G: '#9bd3ae', C: '#d6d0cb' };

/** Background for a block of mana that can be any one of `colors` ("WB"): split diagonally into each color. */
export function splitStyle(colors) {
    const cs = [...colors].filter(c => PIP_HEX[c]);
    if (cs.length < 2) return '';
    const step = 100 / cs.length;
    return `background: linear-gradient(135deg, ${cs.map((c, i) => `${PIP_HEX[c]} ${i * step}% ${(i + 1) * step}%`).join(', ')});`;
}

/** Letters on a mana block: colorless is Magic's diamond ◇ ("C" reads like a color); "*" (any color) is "any". */
export function pipText(colors) {
    return colors === '*' ? t('mana.anyShort') : [...colors].map(c => c === 'C' ? '◇' : c).join('');
}

/** One block of mana: a color (W U B R G C), "*" any color, or several colors it can be one of ("WB"). */
export function pipHtml(k) {
    if (k === '*') return `<span class="pip pip-any" title="${th('mana.any')}">${esc(pipText(k))}</span>`;
    if (k.length > 1) return `<span class="pip pip-split" style="${splitStyle(k)}" title="${th('mana.oneOf', { colors: [...k].join('/') })}">${esc(pipText(k))}</span>`;
    return `<span class="pip pip-${k}" title="${th(k === 'C' ? 'mana.colorless' : 'mana.color', { color: k })}">${esc(pipText(k))}</span>`;
}

// ---- Action lists ----
// Each entry: { id, label, run(seat) }. `seat` is who is doing it (the seat whose area / phone it was done from).

/** What can be done with `card`, which is in `zone`. `owner` is the seat whose zone/battlefield it is in. */
export function cardActions(card, zone) {
    const id = card.cardId;
    const move = (to, extra = {}) => seat => act(seat, { kind: 'move', cardId: id, to, ...extra });
    const list = [];

    if (zone === 'Battlefield') {
        if (card.prepare?.prepared) list.push(preparedAction(card));
        card.faceUp?.forEach((_, i) => list.push(faceUpAction(card, i)));
        list.push(
            { id: 'tap', label: t(card.tapped ? 'action.untap' : 'action.tap'), run: seat => act(seat, { kind: 'tap', cardId: id }) },
            // A land or rock that makes one of several colors: tap it for the one wanted, so the mana bar adds it up right.
            ...(!card.tapped ? manaColors(card).map(c => ({ id: `tapFor${c}`, label: t('action.tapFor', { mana: pipText(c) }), mana: c,
                run: seat => act(seat, { kind: 'tap', cardId: id, tapped: true, mana: c }) })) : []),
            // Open panels (the page handles `ui` actions itself).
            { id: 'counters', label: t('action.counters'), ui: 'counters', cardId: id },
            { id: 'attach', label: t(card.attachedTo ? 'action.attachAnother' : 'action.attach'), ui: 'attach', cardId: id },
        );
        if (card.attachedTo) list.push({ id: 'detach', label: t('action.detach'), run: seat => act(seat, { kind: 'attach', cardId: id, targetCardId: null }) });
        list.push(card.docked
            ? { id: 'undock', label: t('action.undock'), run: seat => act(seat, { kind: 'place', cardId: id, x: 0.5, y: 0.66, auto: true }) }
            : { id: 'dock', label: t('action.dock'), run: seat => act(seat, { kind: 'place', cardId: id, x: card.x, y: card.y, docked: true }) });
        if (card.prepare) list.push({ id: 'prepare', label: t(card.prepare.prepared ? 'action.unprepare' : 'action.prepare'), run: seat => act(seat, { kind: 'prepare', cardId: id }) });
        if (card.flipCard) list.push({ id: 'transform', label: t(card.flipped ? 'action.unflip' : 'action.flip'), run: seat => act(seat, { kind: 'transform', cardId: id }) });
        else if (card.doubleFaced) list.push({ id: 'transform', label: t('action.transform'), run: seat => act(seat, { kind: 'transform', cardId: id }) });
        list.push(
            { id: 'faceDown', label: t(card.faceDown ? 'action.faceUp' : 'action.faceDown'), run: seat => act(seat, { kind: 'faceDown', cardId: id }) },
            { id: 'copy', label: t('action.copy'), run: seat => act(seat, { kind: 'copy', cardId: id }) },
        );
    } else {
        // Split cards (Find // Finality): a cast for each half; aftermath's second half from the graveyard only.
        if (zone !== 'Sideboard' && !card.token && card.split) {
            if (!card.aftermath || zone !== 'Graveyard') list.push(castAction(card, { half: 0 }));
            if (!card.aftermath || zone === 'Graveyard') list.push(castAction(card, { half: 1 }));
            if (card.fuse) list.push(castAction(card, { half: 2 }));
        } else if (zone !== 'Sideboard' && !card.token) list.push(castAction(card));
        // Darksteel Monolith would make it free: paying instead keeps the free cast for another spell this turn.
        if (zone !== 'Sideboard' && !card.token && card.freeBy) list.push(castAction(card, { payCost: true }));
        // A card with a mana cost and suspend: suspending it is the other choice.
        if (zone === 'Hand' && card.manaCost && card.suspend != null) list.push(suspendAction(card));
        if (card.evoke) list.push(evokeAction(card));
        if (card.morph) list.push(morphAction(card));
        if (card.foretell) list.push(foretellAction(card));
        list.push(
            { id: 'play', label: t('action.play'), run: move('Battlefield') },
            { id: 'playTapped', label: t('action.playTapped'), run: move('Battlefield', { tapped: true }) },
        );
        if (zone === 'Hand' || zone === 'Library')
            list.push({ id: 'playFaceDown', label: t('action.playFaceDown'), run: move('Battlefield', { faceDown: true }) });
    }

    list.push({ id: 'reveal', label: t('action.reveal'), run: seat => act(seat, { kind: 'reveal', cardId: id }) });

    if (card.commander) {
        list.push({ id: 'taxUp', label: t('action.taxUp', { tax: card.commanderTax + 2 }), run: seat => act(seat, { kind: 'commanderTax', cardId: id, delta: 1 }) });
        if (card.commanderTax > 0)
            list.push({ id: 'taxDown', label: t('action.taxDown'), run: seat => act(seat, { kind: 'commanderTax', cardId: id, delta: -1 }) });
    }

    if (card.token) {
        if (zone === 'Battlefield') list.push({ id: 'remove', label: t('action.removeToken'), run: move('Graveyard') });
        return list;
    }

    for (const to of ['Hand', 'Graveyard', 'Exile', 'Command'])
        if (to !== zone) list.push({ id: `to${to}`, label: t(zone === 'Hand' && to === 'Graveyard' ? 'action.discard' : `action.to${to}`), run: move(to) });
    // Commander games send a commander going to the graveyard or exile on to the command zone; this keeps it there.
    if (card.commander)
        for (const to of ['Graveyard', 'Exile'])
            if (to !== zone) list.push({ id: `to${to}Keep`, label: t(`action.to${to}Keep`), run: move(to, { keepCommander: true }) });
    list.push(
        { id: 'toLibraryTop', label: t('action.libraryTop'), run: move('Library') },
        { id: 'toLibraryBottom', label: t('action.libraryBottom'), run: move('Library', { bottom: true }) },
    );
    return list;
}

/** The colors a card on the battlefield can be tapped for, when it is a choice: ['W', 'U'] for a dual land, all five for
 * "any color"; [] when it makes one kind (or none). */
export function manaColors(card) {
    const p = card.tapsFor ?? card.produces ?? ''; // mana that costs mana (Golgari Signet) or tapping a creature (Holdout Settlement) is an ability
    if (card.manaUnits && !card.manaUnits.includes(',') ) return [];
    const colors = p === '*' ? ['W', 'U', 'B', 'R', 'G'] : [...p];
    return colors.length > 1 ? colors : [];
}

const isLand = card => /\bLand\b/.test((card.type ?? '').split(' // ')[0]) && !/\b(Instant|Sorcery)\b/.test(card.type ?? '');

/**
 * Cast with automatic mana (the "cast" action): the server taps the lands that pay for it, or says why it can't
 * (no mana, not your turn, already played a land). Lands are played as the turn's land. Asks for X when the cost has one.
 */
/** Suspend a card from the hand: pay its suspend cost, exile it with time counters. */
export function suspendAction(card) {
    return {
        id: 'suspend',
        label: `${t('action.suspend')} ${card.suspend}`,
        run: seat => act(seat, { kind: 'cast', cardId: card.cardId, suspend: true }),
    };
}

/** Cast a card for its evoke cost: it is sacrificed when it enters. */
export function evokeAction(card) {
    const { cost, mana, payWith } = card.evoke;
    return {
        ...castAction({ ...card, manaCost: mana, payWith: mana || card.commanderTax ? payWith : null, freeBy: null, maxKicks: null, suspend: null }, { evoke: true }),
        id: 'evoke', label: t('action.evoke', { cost }),
    };
}

/** Cast a card with morph face down, as a 2/2 creature. */
export function morphAction(card) {
    const { cost, payWith } = card.morph;
    return {
        ...castAction({ ...card, type: 'Creature', manaCost: cost, payWith, freeBy: null, kicker: null, kickerExtra: null, suspend: null }, { faceDown: true }),
        id: 'castFaceDown', label: t('action.castFaceDown', { cost }),
    };
}

/** Foretell a card from the hand: pay {2}, exile it face down to cast on a later turn. */
export function foretellAction(card) {
    const { cost, payWith } = card.foretell;
    return {
        id: 'foretell',
        label: t('action.foretell', { cost }),
        run: async seat => {
            const sources = payWith?.length ? await pickMana(t('foretell.payTitle', { card: card.name }), cost, payWith) : undefined;
            if (sources === null) return;
            return act(seat, { kind: 'foretell', cardId: card.cardId, ...(sources ? { sources } : {}) });
        },
    };
}

/** The prepare spell of a creature on the battlefield, as the card casting a copy of it is about. */
export const preparedSpell = card => ({ cardId: card.cardId, name: card.prepare.name, manaCost: card.prepare.cost, type: 'Sorcery',
    payWith: card.prepare.payWith, maxX: card.prepare.maxX });

/** Cast a copy of a prepared creature's spell (which unprepares it). */
export function preparedAction(card) {
    const spell = preparedSpell(card);
    return { ...castAction(spell, { half: 1 }), id: 'castPrepared', label: `${t('action.castPrepared', { spell: spell.name })}${spell.manaCost ? ` ${spell.manaCost}` : ''}` };
}

/** Turn a face-down card face up, paying its morph cost or (manifested) its mana cost: `option` of card.faceUp, by
    default the first that can be paid now. */
export function faceUpAction(card, option = Math.max(0, card.faceUp.findIndex(f => !f.blocked))) {
    return {
        id: option ? `turnFaceUp${option}` : 'turnFaceUp',
        label: t('action.turnFaceUp', { cost: card.faceUp[option].cost }),
        run: seat => act(seat, { kind: 'turnFaceUp', cardId: card.cardId, option }),
    };
}

/** The halves of a split card: [{ half: 0, name: 'Find', cost }, { half: 1, name: 'Finality', cost }],
    and both together for a card in hand with fuse. */
function halvesOf(card) {
    const names = (card.name ?? '').split(' // ');
    return [
        { half: 0, name: names[0], cost: card.manaCost },
        { half: 1, name: names[1] ?? names[0], cost: card.splitCost },
        ...(card.fuse ? [{ half: 2, name: card.name, label: t('action.castFused'), cost: card.fuse.cost }] : []),
    ];
}

/** Ask to pick one of `labels` in a small dialog. Resolves to its index, or null if cancelled. */
// ---- Ability choices (Game/Rules/Engine.cs ChoiceView) ----

/** Whether a choice is asked now: a mode's targets only once that mode is picked (for a Confluence, picked more
 * than `copy` times). */
export function choiceShown(ch, allPicks) {
    const m = ch.forMode;
    return !m || (allPicks[m.slot] ?? []).filter(id => id === m.mode).length > m.copy;
}

/** The picks of choice `ch` after tapping the button for options `ids` (the same label: tap again for the next copy;
 * all picked, tap again to drop them). One that can be picked again (a Confluence's mode, a card with counters to
 * remove) is added each tap, up to its `times`. */
export function tapPick(ch, picks, ids) {
    if (ch.repeat) {
        const kept = picks.length >= ch.max ? picks.slice(1) : picks;
        const again = ids.find(id => kept.filter(p => p === id).length < (ch.options.find(o => o.id === id)?.times ?? Infinity));
        return again == null ? picks : [...kept, again];
    }
    const next = ids.find(id => !picks.includes(id));
    if (ch.max === 1) return picks.includes(ids[0]) && ids.length === 1 ? [] : [next ?? ids[0]];
    if (next == null) return picks.filter(id => !ids.includes(id));
    return picks.length >= ch.max ? [...picks.slice(1), next] : [...picks, next];
}

export function chooseOption(title, labels) {
    return new Promise(resolve => {
        const dlg = document.createElement('dialog');
        dlg.className = 'number-dialog';
        dlg.innerHTML = `<form method="dialog"><h3>${esc(title)}</h3>
            <div class="options">${labels.map((l, i) => `<button value="${i}" class="primary">${esc(l)}</button>`).join('')}
            <button value="cancel">${th('button.cancel')}</button></div></form>`;
        document.body.append(dlg);
        dlg.addEventListener('close', () => {
            resolve(dlg.returnValue !== '' && dlg.returnValue !== 'cancel' ? +dlg.returnValue : null);
            dlg.remove();
        });
        dlg.showModal();
    });
}

/** An activated ability costing {X} (Steel Hellkite): asks for X. Resolves to { x } (empty when there's no X), or null if cancelled. */
export async function askAbilityX(ab, card) {
    if (!ab?.mana?.includes('{X}')) return {};
    const x = await chooseNumber(t('cast.askX', { card }), 20);
    return x === null ? null : { x };
}

/**
 * Ask for a number from 0 to `max` in a small dialog with a dropdown (the biggest preselected): X for a spell, the
 * most the untapped mana pays for. Resolves to the number, or null if cancelled.
 */
/** Asks for a number up to `max`, starting at `start`. help: the text key saying where `max` comes from. */
export function chooseNumber(title, max, { start = max, help = 'cast.xMax' } = {}) {
    return new Promise(resolve => {
        const dlg = document.createElement('dialog');
        dlg.className = 'number-dialog';
        const top = Math.max(0, max), first = Math.min(top, Math.max(0, start));
        dlg.innerHTML = `<form method="dialog"><h3>${esc(title)}</h3>
            <select name="n">${Array.from({ length: top + 1 }, (_, i) => `<option value="${i}"${i === first ? ' selected' : ''}>${i}</option>`).join('')}</select>
            <div class="muted small">${th(help, { max: top })}</div>
            <div class="options"><button value="cancel">${th('button.cancel')}</button><button value="ok" class="primary">${th('button.ok')}</button></div></form>`;
        document.body.append(dlg);
        dlg.addEventListener('close', () => {
            resolve(dlg.returnValue === 'ok' ? +dlg.querySelector('select').value : null);
            dlg.remove();
        });
        dlg.showModal();
    });
}

// ---- Picking the mana to pay with ----
// The page that can (the phone) hands over its untapped mana sources; casting and abilities then ask which to tap
// whenever there is a choice, starting from what the game would pick (`payWith`).

let manaSources = null; // () => [ManaView], the player's mana (Game/TableGame.cs ManaView)

export function setManaSources(fn) { manaSources = fn; }

/**
 * Ask which mana sources pay `cost`. Resolves to the card ids picked, `undefined` to let the game choose (no choice to
 * make, or the player said so), or null if cancelled.
 */
export function pickMana(title, cost, payWith) {
    if (!manaSources || !payWith) return Promise.resolve(undefined);
    const ready = manaSources().filter(m => !m.tapped && !m.sick);
    // One row per card (Sol Ring's two {C} are one button).
    const byCard = new Map();
    for (const m of ready) {
        if (!byCard.has(m.cardId)) byCard.set(m.cardId, { cardId: m.cardId, name: m.name, units: [] });
        byCard.get(m.cardId).units.push(m.unit === 'multi' ? m.colors : m.unit);
    }
    if (byCard.size <= payWith.length) return Promise.resolve(undefined); // nothing left over to choose
    const picked = new Set(payWith);
    return new Promise(resolve => {
        const dlg = document.createElement('dialog');
        dlg.className = 'number-dialog mana-dialog';
        const draw = () => {
            const n = [...byCard.values()].filter(s => picked.has(s.cardId)).reduce((k, s) => k + s.units.length, 0);
            dlg.innerHTML = `<form method="dialog"><h3>${esc(title)}</h3>
                <div class="muted small">${th('pay.help', { cost: esc(cost ?? '') })}</div>
                <div class="mana-pick">${[...byCard.values()].map(s => `<button type="button" class="${picked.has(s.cardId) ? 'on' : ''}" data-src="${s.cardId}">
                    ${s.units.map(pipHtml).join('')} <span>${esc(s.name)}</span></button>`).join('')}</div>
                <div class="muted small">${th('pay.count', { n })}</div>
                <div class="options"><button value="cancel">${th('button.cancel')}</button>
                    <button value="auto">${th('pay.auto')}</button>
                    <button value="ok" class="primary"${picked.size ? '' : ' disabled'}>${th('pay.go')}</button></div></form>`;
        };
        dlg.addEventListener('click', e => {
            const b = e.target.closest('[data-src]');
            if (!b) return;
            const id = +b.dataset.src;
            if (!picked.delete(id)) picked.add(id);
            draw();
        });
        dlg.addEventListener('close', () => {
            resolve(dlg.returnValue === 'ok' ? [...picked] : dlg.returnValue === 'auto' ? undefined : null);
            dlg.remove();
        });
        draw();
        document.body.append(dlg);
        dlg.showModal();
    });
}

export function castAction(card, { payCost = false, half, evoke = false, faceDown = false } = {}) {
    // A split card with no half picked yet (the hand's "cast" hint): ask which.
    if (card.split && half == null) return {
        id: 'cast', label: t('action.cast'),
        run: async seat => {
            const halves = halvesOf(card);
            const i = await chooseOption(t('cast.askHalf', { card: card.name }), halves.map(h => `${h.label ?? h.name}${h.cost ? ` ${h.cost}` : ''}`));
            if (i === null) return;
            return castAction(card, { payCost, half: halves[i].half }).run(seat);
        },
    };
    if (card.split) {
        const h = halvesOf(card)[half];
        card = { ...card, name: h.name, manaCost: h.cost, payWith: half === 2 ? card.fuse.payWith : card.payWith, maxX: half ? null : card.maxX, payLife: half ? null : card.payLife, kicker: half ? null : card.kicker };
    }
    // In a graveyard: cast for its flashback cost.
    const flashback = card.flashback?.cost;
    if (flashback) card = { ...card, manaCost: card.flashback.mana, suspend: null };
    const land = isLand(card);
    // No mana cost but suspend (Mox Tantalite): casting it from the hand is suspending it.
    if (!land && !card.manaCost && card.suspend != null) return suspendAction(card);
    // Darksteel Monolith: free unless the player picks paying for it.
    const free = !land && card.freeBy && !payCost;
    return {
        id: (payCost ? 'castPaying' : 'cast') + (half === 2 ? 'Fused' : half ? 'Half' : ''),
        label: card.split ? `${half === 2 ? t('action.castFused') : t('action.castHalf', { half: card.name })}${card.manaCost ? ` ${card.manaCost}` : ''}`
            : land ? t('action.playLand')
            : free ? t('action.castFree', { source: card.freeBy })
            : flashback ? t('action.flashback', { cost: flashback })
            : payCost ? t('action.castPaying', { cost: card.manaCost ?? '' })
            : `${t('action.cast')}${card.manaCost ? ` ${card.manaCost}` : ''}`,
        run: async seat => {
            let x = 0;
            // "Pay X life" (Toxic Deluge) starts at 0: paying all of it would lose the game.
            const lifeX = card.payLife === 'X' && !faceDown;
            if (lifeX || card.manaCost?.includes('{X}')) {
                const answer = lifeX
                    ? await chooseNumber(t('cast.askXLife', { card: card.name }), card.maxX ?? 10, { start: 0, help: 'cast.xMaxLife' })
                    : await chooseNumber(t('cast.askX', { card: card.name }), card.maxX ?? 10);
                if (answer === null) return;
                x = answer;
            }
            // Kicker, buyback: yes/no; multikicker / replicate: how many times (up to what the untapped mana pays for).
            let kicks = 0;
            if ((card.kicker || card.kickerExtra) && !land && (card.maxKicks ?? 1) > 0) {
                const kickCost = [card.kicker, card.kickerExtra].filter(Boolean).join(', ');
                const answer = await chooseNumber(t(card.replicate ? 'cast.askReplicate' : card.squad ? 'cast.askSquad' : card.multikicker ? 'cast.askKicks' : card.gift ? 'cast.askGift' : card.buyback ? 'cast.askBuyback' : 'cast.askKick', { card: card.name, cost: kickCost }),
                    card.multikicker ? card.maxKicks ?? 5 : 1);
                if (answer === null) return;
                kicks = answer;
            }
            // Which mana pays for it (not for lands, or a free cast).
            let sources;
            if (!land && !free) {
                const cost = (card.manaCost ?? '').replace('{X}', x ? `{${x}}` : '') + (kicks ? card.kicker.repeat(kicks) : '') + (card.commanderTax ? `{${card.commanderTax}}` : '');
                // card.payWith is for X = 0 and no kicks: ask the game what it would tap for this many (replicate).
                let payWith = card.payWith;
                if (payWith && (x || kicks)) {
                    const q = new URLSearchParams({ cardId: card.cardId, x, kicks, ...(half ? { half } : {}), ...(payCost ? { payCost: true } : {}), ...(evoke ? { evoke: true } : {}) });
                    const r = await fetch(`/api/V1/game/seat/${seat}/pay?${q}`).then(r => r.ok ? r.json() : null).catch(() => null);
                    payWith = r?.payWith ?? null; // can't pay: let the cast report why
                }
                sources = await pickMana(t('pay.title', { card: card.name }), cost, payWith);
                if (sources === null) return;
            }
            return act(seat, { kind: 'cast', cardId: card.cardId, x, kicks, ...(payCost ? { payCost: true } : {}), ...(half ? { half } : {}), ...(evoke ? { evoke: true } : {}), ...(faceDown ? { faceDown: true } : {}), ...(sources ? { sources } : {}) });
        },
    };
}

/**
 * What can be done to several battlefield cards at once (rectangle selection on the table). Each runs as one
 * "batch" action: one undo step, one log line. `bar` marks the few shown on the selection bar itself.
 */
export function bulkActions(cards) {
    // label: a batch.* key, the log text for when there are too many cards to list.
    const batch = (label, each) => seat => {
        const actions = cards.map(each).filter(Boolean);
        return actions.length ? act(seat, { kind: 'batch', label: t(label), actions }) : Promise.resolve();
    };
    const move = (to, extra = {}) => c => ({ kind: 'move', cardId: c.cardId, to, ...extra });
    const tap = cards.some(c => !c.tapped);
    const faceDown = cards.some(c => !c.faceDown);
    const list = [
        { id: 'tap', bar: true, label: t(tap ? 'action.tap' : 'action.untap'),
            run: batch(tap ? 'batch.tapped' : 'batch.untapped', c => c.tapped !== tap && { kind: 'tap', cardId: c.cardId, tapped: tap }) },
        { id: 'plus1', label: t('action.plus1'), run: batch('batch.plus1', c => ({ kind: 'counter', cardId: c.cardId, counter: '+1/+1', delta: 1 })) },
        { id: 'minus1', label: t('action.minus1'), run: batch('batch.minus1', c => ({ kind: 'counter', cardId: c.cardId, counter: '-1/-1', delta: 1 })) },
        { id: 'faceDown', label: t(faceDown ? 'action.faceDown' : 'action.faceUp'),
            run: batch(faceDown ? 'batch.faceDown' : 'batch.faceUp', c => c.faceDown !== faceDown && { kind: 'faceDown', cardId: c.cardId }) },
        { id: 'copy', label: t('action.copies'), run: batch('batch.copied', c => ({ kind: 'copy', cardId: c.cardId })) },
        { id: 'toGraveyard', bar: true, label: t('action.toGraveyard'), run: batch('batch.toGraveyard', move('Graveyard')) },
        { id: 'toExile', bar: true, label: t('action.exile'), run: batch('batch.exiled', move('Exile')) },
        { id: 'toHand', label: t('action.toHand'), run: batch('batch.toHand', move('Hand')) },
        { id: 'toLibraryTop', label: t('action.libraryTop'), run: batch('batch.libraryTop', move('Library')) },
        { id: 'toLibraryBottom', label: t('action.libraryBottom'), run: batch('batch.libraryBottom', move('Library', { bottom: true })) },
        { id: 'toCommand', label: t('action.toCommand'), run: batch('batch.toCommand', move('Command')) },
    ];
    return list;
}

export const libraryActions = [
    { id: 'draw', label: t('action.draw'), run: seat => act(seat, { kind: 'draw', count: 1 }) },
    { id: 'shuffle', label: t('action.shuffle'), run: seat => act(seat, { kind: 'shuffle' }) },
    { id: 'mill', label: t('action.mill'), run: seat => act(seat, { kind: 'mill', count: 1 }) },
    { id: 'openingHand', label: t('action.openingHand'), run: seat => act(seat, { kind: 'mulligan', count: 7 }) },
];

/** One-tap tokens at the top of the token menu (tokenpicker.js). The server finds each one's art by name. */
export const tokenPresets = ['1/1 Soldier', '2/2 Zombie', '1/1 Spirit', '3/3 Beast', 'Treasure', 'Clue', 'Food', 'Blood'];

export const playerActions = [
    { id: 'untapAll', label: t('action.untapAll'), run: seat => act(seat, { kind: 'untapAll' }) },
    { id: 'discardHand', label: t('action.discardHand'), run: seat => confirm(t('action.discardHandConfirm')) ? act(seat, { kind: 'discardHand' }) : Promise.resolve() },
    { id: 'nextTurn', label: t('game.nextTurn'), run: seat => act(seat, { kind: 'nextTurn' }) },
    { id: 'poisonUp', label: t('action.poisonUp'), run: seat => act(seat, { kind: 'playerCounter', counter: 'poison', delta: 1 }) },
    { id: 'poisonDown', label: t('action.poisonDown'), run: seat => act(seat, { kind: 'playerCounter', counter: 'poison', delta: -1 }) },
    { id: 'lose', label: t('action.lose'), run: seat => confirm(t('action.loseConfirm')) ? act(seat, { kind: 'lose' }) : Promise.resolve() },
    { id: 'concede', label: t('action.concede'), run: seat => confirm(t('action.concedeConfirm')) ? act(seat, { kind: 'lose', concede: true }) : Promise.resolve() },
];

/** Is `p` (a PlayerView) dead by the numbers: no life, 10 poison, or 21 damage from one commander? Not out yet. */
export function looksDead(p) {
    if (p.lost) return null;
    if (p.life <= 0 && !p.safeAtZeroLife) return t('dead.life', { life: p.life });
    if ((p.counters?.poison ?? 0) >= 10) return t('dead.poison');
    if (Object.values(p.commanderDamage ?? {}).some(d => d >= LETHAL_COMMANDER_DAMAGE)) return t('dead.commander');
    return null;
}

// ---- Turn phases ----

/** Game/GameState.cs TurnPhase, in turn order. */
export const PHASES = ['Upkeep', 'Draw', 'Main1', 'Combat', 'Main2', 'End'];

/** The turn's phases in a row, the current one lit. canMove: the later ones are buttons (data-phase) moving the turn on. */
export function phaseStrip(game, canMove) {
    const at = PHASES.indexOf(game.turnPhase);
    return `<div class="phases">${PHASES.map((p, i) => {
        const name = th(`phase.${p}`);
        return canMove && i > at
            ? `<button class="phase" data-phase="${p}" title="${th('game.goToPhase', { phase: name })}">${name}</button>`
            : `<span class="phase${i < at ? ' past' : i === at ? ' now' : ''}">${name}</span>`;
    }).join('')}</div>`;
}

/** Move the active player's turn on to that phase. */
export const goToPhase = (game, phase) => act(game.activeSeat, { kind: 'phase', phase });

export const actionButtons = (actions, attr = 'data-action') =>
    actions.map(a => `<button ${attr}="${esc(a.id)}">${esc(a.label)}</button>`).join('');

// ---- Commander damage ----
// Tracked on the player taking it, per commander. A commander is any card that has been put in a command zone.

export const LETHAL_COMMANDER_DAMAGE = 21;

/** Rows of "damage `player` has taken from each opposing commander", with −/+ buttons (data-cmd-dmg / data-delta). */
export function commanderDamageHtml(game, player) {
    const commanders = (game.commanders ?? []).filter(c => c.owner !== player.seat);
    if (!commanders.length)
        return `<div class="muted small">${th('commander.damageEmpty')}</div>`;
    const ownerName = seat => game.players.find(p => p.seat === seat)?.name ?? t('seat.default', { seat });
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
    return `<span class="counter${dmg >= LETHAL_COMMANDER_DAMAGE ? ' lethal' : ''}" title="${th('commander.damageTitle')}">⚔ ${esc(c?.name.split(/[ ,]/)[0] ?? '?')} ${dmg}</span>`;
}).join('');

export const commanderDamage = (seat, target, button) =>
    act(seat, { kind: 'commanderDamage', commanderCardId: +button.dataset.cmdDmg, delta: +button.dataset.delta, target });

// ---- Commander tax ----
// Counted per commander, by hand: +2 each time it is cast from the command zone.

/** Rows for `seat`'s own commanders: the tax to cast each again, with −/+ buttons (data-cmd-tax / data-delta). */
export function commanderTaxHtml(game, seat) {
    const commanders = (game.commanders ?? []).filter(c => c.owner === seat);
    if (!commanders.length) return `<div class="muted small">${th('commander.taxEmpty')}</div>`;
    return `<div class="cmd-dmg">${commanders.map(c => `<div class="cmd-row">
            ${c.artUuid ? `<img src="${cardArt.thumb(c.artUuid)}" alt="">` : ''}
            <span class="cmd-name">${esc(c.name)}<small class="muted">${c.tax ? th('commander.castCount', { times: c.tax / 2, tax: c.tax }) : th('commander.notCast')}</small></span>
            <span class="stepper" data-stepper="tax:${c.cardId}">
            <button data-cmd-tax="${c.cardId}" data-delta="-1" data-step="-2"${c.tax ? '' : ' disabled'}>−2</button>
            <b>+${c.tax}</b>
            <button data-cmd-tax="${c.cardId}" data-delta="1" data-step="2">+2</button></span>
        </div>`).join('')}</div>`;
}

/** Short badges for `seat`'s commanders with tax, e.g. "Tax Atraxa +4", for showing next to a player's name. */
export const commanderTaxBadges = (game, seat) => (game.commanders ?? []).filter(c => c.owner === seat && c.tax).map(c =>
    `<span class="counter tax" title="${th('commander.taxBadgeTitle', { name: esc(c.name) })}">${th('commander.taxBadge', { name: esc(c.name.split(/[ ,]/)[0]), tax: c.tax })}</span>`).join('');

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

// ---- Game stats and table records (Game/GameStats.cs, Game/TableRecords.cs): the table's stats screen and the
// phone's Stats sheet draw them the same way. ----

export const AWARD_ICONS = { winner: '👑', cardsPlayed: '🃏', spellsCast: '✨', landsPlayed: '⛰️', cardsDrawn: '📚', damage: '⚔️',
    biggestHit: '💥', attackers: '🐗', tokens: '🏭', lifeGained: '💚', creaturesLost: '🪦',
    lifeLost: '🩹', commanderDamage: '🎖️', mulligans: '🔄', topRolls: '🎲', longestTurn: '🐢', firstTurnMana: '⚡', mostActions: '🐝', undos: '🤔' };

const recordDate = at => new Date(at).toLocaleDateString(undefined, { year: 'numeric', month: 'short', day: 'numeric' });

/** The table's records (RecordsView): the best at each stat, ones set in this game marked new, and everyone's wins. */
export function recordsHtml(r) {
    if (!r?.records.length) return `<span class="muted">${th('records.none')}</span>`;
    return `<div class="muted small">${th('records.games', { n: r.games })}</div>
        <ul class="records">${r.records.map(x => `<li class="${x.thisGame ? 'new' : ''}">
            <span class="award-icon">${AWARD_ICONS[x.key] ?? '🏅'}</span>
            <div><div>${esc(x.label)} <b>${x.value}</b>${x.thisGame ? ` <span class="new-tag">${th('records.newTag')}</span>` : ''}</div>
            <div class="muted small">${esc(x.name)}${x.deck ? ` · ${esc(x.deck)}` : ''} · ${esc(recordDate(x.at))}</div></div></li>`).join('')}</ul>
        <ul class="tallies">${r.players.map(p => `<li><span>${esc(p.name)}</span><span class="muted">${th('records.tally', { wins: p.wins, games: p.games })}</span></li>`).join('')}</ul>`;
}

/** The game's awards (GameStatsView), the winner first. */
export function awardsHtml(d) {
    const nameOf = seat => d.players.find(p => p.seat === seat)?.name ?? '';
    return d.awards.map(a => `<div class="award${a.key === 'winner' ? ' winner' : ''}">
        <span class="award-icon">${AWARD_ICONS[a.key] ?? '🏅'}</span>
        <div><div><b>${esc(a.title)}</b> · ${esc(a.seats.map(nameOf).join(', '))}</div><div class="muted small">${esc(a.description)}</div></div></div>`).join('')
        || `<span class="muted">${th('choice.none')}</span>`;
}

/** Everyone's numbers: a row per stat, a column per player, the best in each row marked. `me`: that player's column
 * is marked too (the phone's own). */
export function statsGridHtml(d, me = null) {
    const keys = d.players[0]?.lines.map(l => [l.key, l.label]) ?? [];
    const best = Object.fromEntries(keys.map(([k]) => [k, Math.max(...d.players.map(p => p.lines.find(l => l.key === k).value))]));
    const mine = p => p.seat === me ? ' mine' : '';
    return `<table class="stats-grid"><thead><tr><th></th>${d.players.map(p =>
            `<th class="${mine(p)}">${esc(p.name)}<div class="muted small">${p.lost ? th('stats.lost') : th('stats.life', { n: p.life })}</div></th>`).join('')}</tr></thead>
        <tbody>${keys.map(([k, label]) => `<tr><td>${esc(label)}</td>${d.players.map(p => {
            const v = p.lines.find(l => l.key === k).value;
            return `<td class="${v > 0 && v === best[k] && d.players.length > 1 ? 'best' : ''}${mine(p)}">${v}</td>`;
        }).join('')}</tr>`).join('')}</tbody></table>`;
}
