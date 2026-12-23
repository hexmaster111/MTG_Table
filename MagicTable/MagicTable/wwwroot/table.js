import { art, deleteJson, esc, getJson, installSteppers, onRequestError, pasteDeck, postJson, seatName, setHtml, t, th, uploadMany, watchLobby } from '/common.js';
import { loadDraft, openDeckBuilder } from '/deckbuilder.js';
import { openTokenPicker } from '/tokenpicker.js';
import { attachKeyboard } from '/keyboard.js';
import { DICE_TRAY_SELECTOR, diceShown, diceTrayClick, diceTrayHtml, putAwayDice, throwDice } from '/dice.js';
import { act, actionButtons, AWARD_ICONS, awardsHtml, recordsHtml, statsGridHtml, askAbilityX, boostText, bulkActions, cardActions, cardArt, changeCounter, COUNTER_PRESETS, counterName, recentCounters, cardHtml, choiceShown, closeReveal, commanderDamage, commanderDamageBadges, commanderDamageHtml, commanderTax, commanderTaxBadges, commanderTaxHtml, goToPhase, groupByType, libraryActions, looksDead, manaColors, phaseStrip, pipHtml, pipText, manaGroups, manaCountersHtml, manaPipsHtml, playerActions, ptOf, quickCountersHtml, redo, tapPick, tappedMana, undo, watchGame } from '/game.js';

const $ = id => document.getElementById(id);
const config = $('config');
const defaultLife = { Commander: 40, Standard: 20 };

let info = { phoneBaseUrl: location.origin };
let snap = null;
let game = null; // GameSnapshot while playing (see Game/TableGame.cs)
let lastPhase = null;
let animating = false;

// Long-press is our "hold for menu" gesture; don't let Chrome pop its own context menu on top of it.
document.addEventListener('contextmenu', e => e.preventDefault());

// ---- Menu at the head of the table: decks & images, screen settings, New Game ----
const menuList = $('menu-list');
function setMenu(open) {
    menuList.hidden = !open;
    $('menu-open').setAttribute('aria-expanded', open);
}
$('menu-open').onclick = () => setMenu(menuList.hidden);
// Picking anything closes it; so does tapping anywhere else.
menuList.addEventListener('click', e => { if (e.target.closest('button')) setMenu(false); });
document.addEventListener('pointerdown', e => { if (!menuList.hidden && !e.target.closest('#menu')) setMenu(false); });

// ---- Screen size: TV (default) or tablet, which scales the whole table down (app.css html.tablet) ----
// Remembered on this device; until it is set, screens smaller than a TV start in tablet mode.
const screenMode = $('screen-mode');
function setScreenMode(tablet, save) {
    document.documentElement.classList.toggle('tablet', tablet);
    screenMode.textContent = t(tablet ? 'table.screenTablet' : 'table.screenTv');
    if (save) localStorage.setItem('tableScreen', tablet ? 'tablet' : 'tv');
}
// Tablet mosaic (/mosaic, mosaic.js): this page runs in a frame as big as the whole grid of tablets. It is always
// sized like one tablet (app.css html.mosaic), and the menu opens the mosaic's setup instead of the screen size.
const mosaic = window.parent !== window && new URLSearchParams(location.search).has('mosaic');
document.documentElement.classList.toggle('mosaic', mosaic);
// Player tablet (/tablet/{SeatIndex}): a tablet in front of one player. Laid out to face that player (the head is a
// strip along the top, nothing is upside down) and shows one player's area at a time, starting with its own; the tabs
// under the head switch to another player's area, or to the whole table (app.css html.viewer).
const tabletSeat = +(location.pathname.match(/^\/tablet\/(\d+)/)?.[1] ?? 0);
// Couch mode (/couch): a TV everyone watches from the couch while they play on their phones. Laid out like the player
// tablet (upright, the head along the top), larger to read from across the room, without the buttons only a hand on
// the screen would use. Always follows the turn: the active player's area, the whole table while they attack.
const couch = location.pathname === '/couch';
const viewer = tabletSeat > 0 || couch; // laid out to face one way (app.css html.viewer)
let viewSeat = tabletSeat; // the seat shown; 0 = the whole table
document.documentElement.classList.toggle('viewer', viewer);
document.documentElement.classList.toggle('couch', couch);
const savedScreen = localStorage.getItem('tableScreen');
setScreenMode(mosaic || viewer || (savedScreen ? savedScreen === 'tablet' : Math.max(innerWidth, innerHeight) < 1600), false);
screenMode.onclick = () => setScreenMode(!document.documentElement.classList.contains('tablet'), true);
screenMode.hidden = mosaic || viewer;
const mosaicBtn = $('mosaic');
mosaicBtn.hidden = viewer;
mosaicBtn.textContent = t(mosaic ? 'mosaic.setup' : 'mosaic.open');
mosaicBtn.onclick = () => {
    if (mosaic) window.parent.postMessage({ mosaic: 'setup' }, location.origin);
    else location.href = '/mosaic';
};
// Switch this screen between the table and couch mode (not on a player tablet or a mosaic tile).
const couchBtn = $('couch');
couchBtn.hidden = tabletSeat > 0 || mosaic;
couchBtn.textContent = t(couch ? 'couch.leave' : 'couch.open');
couchBtn.onclick = () => location.href = couch ? '/table' : '/couch';

// Tablet: the far row of seats normally faces the players on the other side; "upright" turns it to face the same
// way as the near row (a tablet propped up, or held by one person). "Follow the turn" turns every seat to face
// whoever's turn it is: the near side on a near-row player's turn, the far side on a far-row player's (html.face-top,
// set by followTurn on each render). Cycles off -> upright -> follow. Remembered on this device.
const uprightBtn = $('upright');
const UPRIGHT_MODES = ['', '1', 'follow'];
let uprightMode = '';
function setUpright(mode) {
    uprightMode = UPRIGHT_MODES.includes(mode) ? mode : '';
    document.documentElement.classList.toggle('upright', uprightMode !== '');
    uprightBtn.textContent = t({ '': 'table.uprightOff', '1': 'table.uprightOn', follow: 'table.uprightFollow' }[uprightMode]);
    localStorage.setItem('tableUpright', uprightMode);
    followTurn();
}
// Follow mode: the whole table faces the far side while a far-row player has the turn.
function followTurn() {
    const top = uprightMode === 'follow' && !viewer && snap?.phase === 'Playing' && game
        && snap.seats.slice(0, Math.ceil(snap.seats.length / 2)).some(s => s.seatIndex === game.activeSeat);
    document.documentElement.classList.toggle('face-top', !!top);
}
setUpright(localStorage.getItem('tableUpright') ?? '');
uprightBtn.onclick = () => setUpright(UPRIGHT_MODES[(UPRIGHT_MODES.indexOf(uprightMode) + 1) % UPRIGHT_MODES.length]);
// Keyword rings and badges around the cards in play: on by default, can be turned off (app.css html.no-keywords).
// The held card's big view keeps them either way. Remembered on this device.
const keywordsBtn = $('keywords');
function setKeywords(on) {
    document.documentElement.classList.toggle('no-keywords', !on);
    keywordsBtn.textContent = t(on ? 'table.keywordsOn' : 'table.keywordsOff');
    localStorage.setItem('tableKeywords', on ? '' : 'off');
}
setKeywords(localStorage.getItem('tableKeywords') !== 'off');
keywordsBtn.onclick = () => setKeywords(document.documentElement.classList.contains('no-keywords'));
// Whether a seat's box is drawn upside down: the far row, unless the table is upright; every row while an upright
// table follows a far-row player's turn.
function flipped(el) {
    const html = document.documentElement;
    if (html.matches('.viewer')) return false;
    if (!html.matches('.tablet.upright')) return !!el?.closest('.seat-row.top');
    return !!el?.closest('.seat-row') && html.classList.contains('face-top');
}

// ---- Config ----

config.addEventListener('change', e => {
    const f = config.elements;
    if (e.target.name === 'format') f.startingLife.value = defaultLife[f.format.value];
    postJson('/api/V1/lobby/config', {
        format: f.format.value,
        startingLife: +f.startingLife.value,
        gameMinutes: +f.gameMinutes.value,
        seatCount: +f.seatCount.value,
    }).catch(() => render());
});

function renderConfig() {
    config.hidden = snap.phase !== 'Lobby';
    for (const [name, value] of Object.entries(snap.config)) {
        const input = config.elements[name];
        if (input && input !== document.activeElement) input.value = value;
    }
}

// ---- Seats ----

// Seat elements are kept between renders (only their .seat-body is redrawn) so an open deck builder survives.
const seatEls = new Map(); // SeatIndex -> .seat element
const building = new Set(); // SeatIndex with the deck builder open

// Seats split across the two long edges of the TV: first half on the far side (rotated), rest on the near side.
function renderSeats() {
    const half = Math.ceil(snap.seats.length / 2);
    for (const [seatIndex, el] of seatEls) {
        if (snap.seats.some(s => s.seatIndex === seatIndex)) continue;
        el.remove();
        seatEls.delete(seatIndex);
        building.delete(seatIndex);
    }
    if (viewSeat) {
        // Player tablet looking at one player: every seat in one row, all but that one hidden (app.css html.focus).
        syncRow($('bottom'), snap.seats);
        for (const [seatIndex, el] of seatEls) el.classList.toggle('viewing', seatIndex === viewSeat);
        return;
    }
    syncRow($('top'), snap.seats.slice(0, half));
    syncRow($('bottom'), snap.seats.slice(half));
}

// ---- Player tablet: tabs to switch whose area it shows (/tablet/{SeatIndex}) ----
// "Follow the turn" (the last tab, remembered on this device): when the turn passes, show the new active player's
// area. Only on a change of turn, so another tab can still be picked in between. When the active player opens the
// Attack sheet on their phone, it switches to the whole table (attackers and blockers are on both sides).
let tabFollow = localStorage.getItem('tabletFollow') === '1';
let followedSeat = null; // the active seat last switched to
let followedAttack = false; // the active player's phone had its Attack sheet open at the last render

// Couch mode always follows, and goes a step further: the whole table from the moment the active player opens the
// Attack sheet (or the turn reaches combat) until combat is over, then back to the active player. A tab tapped in
// between stays until the next of those changes.
function couchFollow(playing) {
    const turnChanged = playing && game.activeSeat !== followedSeat;
    const fighting = !!(playing && (game.attackSheet?.includes(game.activeSeat) || game.turnPhase === 'Combat'));
    if (turnChanged || (followedAttack && !fighting)) viewSeat = playing ? game.activeSeat : 0;
    if (fighting && (!followedAttack || turnChanged)) viewSeat = 0;
    if (!playing) viewSeat = 0;
    followedSeat = playing ? game.activeSeat : null;
    followedAttack = fighting;
}

function renderTabs() {
    const tabs = $('seat-tabs');
    tabs.hidden = !viewer;
    if (!viewer) return;
    const playing = snap.phase === 'Playing' && game;
    if (couch) couchFollow(playing);
    else {
        if (tabFollow && playing && game.activeSeat !== followedSeat) viewSeat = game.activeSeat;
        followedSeat = playing ? game.activeSeat : null;
        const attacking = !!(playing && game.attackSheet?.includes(game.activeSeat));
        if (tabFollow && attacking && !followedAttack) viewSeat = 0;
        followedAttack = attacking;
    }
    if (viewSeat && !snap.seats.some(s => s.seatIndex === viewSeat)) viewSeat = 0; // the seat went away
    document.documentElement.classList.toggle('focus', viewSeat > 0);
    setHtml(tabs, snap.seats.map(s => {
        const p = playing ? game.players.find(p => p.seat === s.seatIndex) : null;
        const cls = [s.seatIndex === viewSeat && 'on', s.seatIndex === tabletSeat && 'mine',
            playing && game.activeSeat === s.seatIndex && 'turn', p?.lost && 'lost'].filter(Boolean).join(' ');
        return `<button class="${cls}" data-view="${s.seatIndex}"><span class="tab-name">${esc(seatName(snap, s.seatIndex))}</span>${
            p ? ` <b class="tab-life">${p.life}</b>` : ''}</button>`;
    }).join('') + `<button class="${viewSeat ? '' : 'on'}" data-view="0">${th('tablet.wholeTable')}</button>`
        + (couch ? '' : `<button class="follow${tabFollow ? ' on' : ''}" data-follow aria-pressed="${tabFollow}">${th('tablet.followTurn')}</button>`));
}

$('seat-tabs').onclick = e => {
    if (e.target.closest('[data-follow]')) {
        tabFollow = !tabFollow;
        localStorage.setItem('tabletFollow', tabFollow ? '1' : '');
        followedSeat = null; // turning it on jumps to the active player now
        render();
        return;
    }
    const view = e.target.closest('[data-view]')?.dataset.view;
    if (view == null || +view === viewSeat) return;
    viewSeat = +view;
    render();
};

function syncRow(row, seats) {
    seats.forEach((s, i) => {
        let el = seatEls.get(s.seatIndex);
        if (!el) {
            el = document.createElement('div');
            el.dataset.seat = s.seatIndex;
            el.innerHTML = `<div class="seat-body"></div><div class="seat-builder builder-host" hidden></div>
                <div class="play" hidden><div class="field" data-drop="Battlefield"><div class="frontline"></div></div>
                <div class="manabar" data-drop="ManaBar"></div><div class="zones"></div>
                <div class="overlay" hidden></div></div>`;
            seatEls.set(s.seatIndex, el);
        }
        if (row.children[i] !== el) row.insertBefore(el, row.children[i] ?? null);

        el.classList.add('seat');
        el.classList.toggle('ready', snap.phase === 'Lobby' && s.ready);
        el.classList.toggle('highlight', snap.phase === 'WhoStarts' && s.seatIndex === snap.chosenSeat);
        el.classList.toggle('building', building.has(s.seatIndex));
        el.style.backgroundImage = s.playFieldArtUuid ? `url('${art.playField(s.playFieldArtUuid)}')` : '';
        applyArtTone(el, s.playFieldArtUuid);
        const player = snap.phase === 'Playing' ? game?.players.find(p => p.seat === s.seatIndex) : null;
        el.classList.toggle('playing', !!player);
        // Out of the game: the seat folds down to a strip, and the others get its room.
        el.classList.toggle('lost', !!player?.lost);
        el.querySelector('.play').hidden = !player;
        el.querySelector('.seat-body').hidden = !!player;
        if (player) {
            try {
                renderPlay(el, player);
            } catch (err) {
                console.error(err); // keep the other seats drawing
            }
        }
        else el.querySelector('.seat-body').innerHTML = seatBodyHtml(s);
    });
}

function seatBodyHtml(s) {

    let body;
    if (!s.joined) {
        body = `<h3>${th('seat.default', { seat: s.seatIndex })}</h3>
                <img class="qr" src="/api/V1/qr/seat/${s.seatIndex}" alt="${th('table.qrAlt', { seat: s.seatIndex })}">
                <div class="muted">${th('table.scan')}</div>
                <div class="url">${esc(info.phoneBaseUrl)}/seat/${s.seatIndex}</div>`;
    } else if (snap.phase === 'Playing') {
        body = `<div class="name">${esc(s.name)}</div><div class="muted">${th('table.settingUp')}</div>`;
    } else {
        body = `<div class="name">${esc(s.name)}${snap.phase === 'Lobby' && s.ready ? ' <span class="ready-check" aria-hidden="true">✓</span>' : ''}</div>
                <div>${s.deckName ? esc(s.deckName) : `<span class="muted">${th('table.pickingDeck')}</span>`}</div>
                ${s.sleeveUuid ? `<img class="sleeve" src="${art.sleeve(s.sleeveUuid)}" alt="">` : ''}
                ${s.ready ? `<span class="badge">${th('badge.ready')}</span>` : ''}
                ${snap.phase === 'Lobby' ? `
                    <div class="options">
                        <button data-build="new">${th('deck.build')}</button>
                        ${s.deckUuid ? `<button data-build="edit">${th('deck.edit')}</button>` : ''}
                    </div>
                    <button class="kick" data-kick="${s.seatIndex}">${th('table.kick')}</button>` : ''}`;
    }
    return body;
}

// The deck builder opens over the seat, facing that player, with its own on-screen keyboard.
function openBuilder(seatIndex, deckUuid) {
    const el = seatEls.get(seatIndex);
    building.add(seatIndex);
    el.classList.add('building');
    openDeckBuilder(el.querySelector('.seat-builder'), {
        deckUuid,
        format: snap.config.format,
        keyboard: true,
        draftKey: `table-seat-${seatIndex}`,
        onClose: () => {
            building.delete(seatIndex);
            el.classList.remove('building');
        },
        onSaved: info => {
            const seat = snap.seats.find(s => s.seatIndex === seatIndex);
            if (snap.phase === 'Lobby' && seat?.joined && seat.deckUuid !== info.deckUuid)
                postJson(`/api/V1/seat/${seatIndex}/deck`, { deckUuid: info.deckUuid });
        },
    });
}

// ---- Playing: each seat is that player's playfield ----
//
// .field is the battlefield (cards placed by x/y, 0..1 as the player sees it; y = 1 is their edge). Its far edge is
// the front line: cards touching it are in combat. It is split into a lane per opponent (which player an attack goes
// at), and each lane shows that opponent's cards in combat ("ghosts"), so attackers and blockers can be lined up. .manabar holds the
// player's lands, stacked by name, untapped on one side and tapped on the other. .zones is the strip along the
// player's edge (library, hand, graveyard, exile, command zone, inspect, tokens, life), .overlay is a menu that
// opens over the seat. All of it lives inside the seat, so it turns with it and faces that player.

const FRONT = 0.3; // dropped above this (as the player sees their field) = onto the front line
const FRONT_Y = 0.16; // where a card on the front line sits
const COMBAT_LINE = 0.18; // at or above this a card is in combat (GameState.CombatLine)

const sleeveOf = seatIndex => snap.seats.find(s => s.seatIndex === seatIndex)?.sleeveUuid;
const overlays = new Map(); // SeatIndex -> { type: 'card' | 'zone' | 'library' | 'player' | 'bulk' | 'counters' | 'tokens' | 'inspect' | 'attach' | 'give', ... }
const zoneSort = new Map(); // SeatIndex -> 'type' when its graveyard / exile list is grouped by card type
// Seats that want bigger cards on their front line (player menu; off by default, remembered on this TV).
const bigFront = new Set(JSON.parse(localStorage.getItem('bigFrontSeats') ?? '[]'));

// Cards picked with the rectangle selection, per seat. Only cards on that seat's own battlefield; that seat does the bulk actions.
const selections = new Map(); // SeatIndex -> Set(cardId)
const selectedIn = seat => selections.get(seat) ?? new Set();

function setSelection(seat, ids) {
    if (ids.size) selections.set(seat, ids);
    else {
        selections.delete(seat);
        if (overlays.get(seat)?.type === 'bulk') overlays.delete(seat);
    }
    render();
}

function findCard(cardId) {
    for (const p of game?.players ?? [])
        for (const zone of ['battlefield', 'graveyard', 'exile', 'command'])
            for (const card of p[zone])
                if (card.cardId === cardId) return { card, zone: zone[0].toUpperCase() + zone.slice(1), player: p };
    return null;
}

const playerName = seat => game.players.find(p => p.seat === seat)?.name ?? t('seat.default', { seat });

// What a player's phone is busy with, as a tag on their seat: the kind of thing (searching, choosing, deciding on a
// card), never which card. Their library glows too while they look through it. A player responding to the spell on
// the stack holds it up: their seat glows until they let it resolve.
const LIBRARY_KINDS = new Set(['search', 'top', 'scry']);

function renderSignals(el, p) {
    const busy = game.browsing?.[p.seat];
    const holding = (game.stack ?? []).some(s => s.top && s.responding.includes(p.seat));
    const signal = holding ? t('table.holding') : busy ? `${busy}…` : '';
    if (signal) el.dataset.signal = signal;
    else delete el.dataset.signal;
    el.classList.toggle('phone-busy', !!busy && !holding);
    el.classList.toggle('holding', holding);
}

function renderPlay(el, p) {
    el.classList.toggle('active', game.activeSeat === p.seat);
    renderSignals(el, p);
    el.classList.toggle('big-front', bigFront.has(p.seat));
    // Cards that left the battlefield (or were undone away) drop out of the selection.
    const sel = selectedIn(p.seat);
    const onField = p.battlefield.filter(c => sel.has(c.cardId) && !c.docked);
    if (onField.length !== sel.size) {
        if (onField.length) selections.set(p.seat, new Set(onField.map(c => c.cardId)));
        else selections.delete(p.seat);
    }
    syncField(el.querySelector('.field'), p);
    renderFrontLine(el.querySelector('.frontline'), p);
    renderManaBar(el.querySelector('.manabar'), p);
    renderPrompt(el, p);
    renderStart(el, p);
    renderReminders(el, p);
    renderDead(el, p);

    const top = cards => cards.at(-1);
    const pile = (zone, cards) => {
        const c = top(cards);
        return `<div class="zone" data-drop="${zone}" data-open="${zone}">
            <div class="mini">${c ? cardHtml(c, { sleeveUuid: sleeveOf(c.owner) }) : ''}</div>
            <span>${th(`strip.${zone}`)} <b>${cards.length}</b></span></div>`;
    };
    const counters = Object.entries(p.counters).map(([k, v]) => `<span class="counter">${esc(k)} ${v}</span>`).join('');
    setHtml(el.querySelector('.zones'), `
        <div class="zone${LIBRARY_KINDS.has(game.browsingKind?.[p.seat]) ? ' browsing' : ''}" data-drop="Library" data-open="library">
            <div class="mini">${p.libraryCount ? cardHtml({ faceDown: true, cardBackUuid: null }, { sleeveUuid: sleeveOf(p.seat) }) : ''}</div>
            <span>${th('strip.Library')} <b>${p.libraryCount}</b></span></div>
        <div class="zone" data-drop="Hand"><div class="mini hand-count">${p.handCount}</div><span>${th('strip.Hand')}</span></div>
        ${pile('Graveyard', p.graveyard)}
        ${pile('Exile', p.exile)}
        ${pile('Command', p.command)}
        <div class="zone" data-drop="Inspect" data-open="inspect"><div class="mini inspect-zone">🔍</div><span>${th('strip.Inspect')}</span></div>
        <div class="zone" data-open="tokens"><div class="mini token-zone">+</div><span>${th('strip.Tokens')}</span></div>
        ${onField.length ? bulkBarHtml(p, onField) : `<div class="who" data-open="player">
            <div class="name">${esc(p.name)}${game.activeSeat === p.seat ? ` <span class="badge">${th('badge.turn')}</span>` : ''}</div>
            <div>${counters}${commanderTaxBadges(game, p.seat)}${commanderDamageBadges(game, p)}</div>
        </div>`}
        <div class="life-box stepper" data-stepper="life:${p.seat}">
            <button data-life="-1" data-step="-1">−</button><b class="life">${p.life}</b><button data-life="1" data-step="1">+</button>
        </div>`);

    renderOverlay(el, p);
}

// Small tag on a card in combat: who it attacks, or that it blocks.
function combatTag(c, p) {
    if (!c.inCombat) return '';
    if (p.seat !== game.activeSeat) {
        const att = c.blocking != null ? findCard(c.blocking)?.card : null;
        return `<span class="combat-tag blocking">${att ? th('combat.blocks', { name: esc(att.name) }) : th('combat.blocking')}</span>`;
    }
    return `<span class="combat-tag attacking">⚔ ${attackedName(c) ?? th('combat.attacking')}</span>`;
}

// Whom a card attacks, for its tags: the planeswalker's name when it attacks one, else the player's (escaped; null: no one picked).
function attackedName(c) {
    if (c.attackWalker != null) return esc(findCard(c.attackWalker)?.card.name ?? '?');
    return c.attackTarget ? esc(playerName(c.attackTarget)) : null;
}

const isWalker = c => !c.faceDown && /\bPlaneswalker\b/.test(c.type ?? '');

// Moved along its own front line, still attacking the same player: it keeps attacking their planeswalker.
const keptWalker = (c, target) => c.attackWalker != null && target === c.attackTarget ? c.attackWalker : undefined;

// Cards keep their element between renders so a card being dragged (or its image) isn't thrown away.
function syncField(field, p) {
    // The camera over this field (GameState.Frame): cards are drawn this many times the usual size (app.css --zoom).
    field.style.setProperty('--zoom', p.zoom ?? 1);
    const seen = new Set();
    let rank = 0; // the battlefield comes sorted by Z, which grows all game: its rank keeps z-index small (under .frontline's labels)
    for (const c of p.battlefield) {
        if (c.docked) continue; // in the mana bar
        rank++;
        seen.add(String(c.cardId));
        let ce = field.querySelector(`:scope > [data-card="${c.cardId}"]`);
        if (!ce) {
            ce = document.createElement('div');
            ce.className = 'card';
            ce.dataset.card = c.cardId;
            field.append(ce);
        }
        if (!ce.classList.contains('dragging')) {
            ce.style.left = `${c.x * 100}%`;
            ce.style.top = `${c.y * 100}%`;
        }
        ce.style.zIndex = rank;
        ce.classList.toggle('tapped', c.tapped);
        ce.classList.toggle('selected', selectedIn(p.seat).has(c.cardId));
        ce.classList.toggle('attached', c.attachedTo != null);
        ce.classList.toggle('combat', c.inCombat);
        ce.classList.toggle('attacking', c.inCombat && p.seat === game.activeSeat);
        ce.classList.toggle('blocking', c.inCombat && p.seat !== game.activeSeat);
        ce.classList.toggle('dies', !!game.combat?.dies.includes(c.cardId));
        setHtml(ce, cardHtml(c, { sleeveUuid: sleeveOf(c.owner), stats: true }) + combatTag(c, p));
    }
    for (const ce of field.querySelectorAll(':scope > .card')) if (!seen.has(ce.dataset.card) && !ce.matches('.floating, .dragging')) ce.remove();
}

// The front line is split into one lane per opponent, in the order they sit as this player sees the table (the
// one on their left gets the left lane). Dropping a card in a lane on your turn attacks that player. Each lane also
// shows what that opponent has in combat ("ghosts"), so attackers and blockers can be lined up against each other;
// tap one to look at it closely. Cards attacking this player are marked.
function opponentsOf(seat) {
    const centre = s => {
        const r = seatEls.get(s)?.getBoundingClientRect();
        return r ? r.left + r.width / 2 : s;
    };
    // Players in the top row face the other way, so their left is the screen's right.
    const flip = flipped(seatEls.get(seat)) ? -1 : 1;
    return game.players.filter(o => o.seat !== seat && !o.lost).sort((a, b) => flip * (centre(a.seat) - centre(b.seat)) || a.seat - b.seat);
}

function laneAt(seat, x) {
    const opps = opponentsOf(seat);
    return opps.length ? opps[Math.min(opps.length - 1, Math.max(0, Math.floor(x * opps.length)))].seat : null;
}

// Who a card of `seat` placed at x on its own front line attacks: the lane's player, on that seat's turn only.
const attackTargetAt = (seat, x) => game.activeSeat === seat ? laneAt(seat, x) ?? undefined : undefined;

// The place action for a card of `seat` put at x, y on its own field: on the front line it attacks the lane's player
// (or still their planeswalker, if it was attacking one).
function placeOwn(seat, c, x, y) {
    if (y > FRONT) return { kind: 'place', cardId: c.cardId, x, y };
    const attackTarget = attackTargetAt(seat, x);
    return { kind: 'place', cardId: c.cardId, x, y: Math.min(y, FRONT_Y), attackTarget, attackWalker: keptWalker(c, attackTarget) };
}

// Attacking taps the creature, unless it has vigilance (as the phone's Attack does): a place that sends an untapped
// creature of the active player onto the front line from elsewhere is followed by a tap. Blocking doesn't tap.
const hasVigilance = c => (c.keywords ?? []).includes('vigilance');
const canAttackCard = c => c.faceDown || ptOf(c) != null || /\b(Creature|Vehicle)\b/.test(c.type ?? '');
const attackTaps = (seat, c, place) => place.kind === 'place' && !place.docked && place.blocks == null && place.y <= COMBAT_LINE
    && seat === game.activeSeat && !c.inCombat && !c.tapped && !hasVigilance(c) && canAttackCard(c);
/** The place actions, each followed by its card's tap when it attacks (see attackTaps). */
const withAttackTaps = (seat, cards, places) => places.flatMap((p, i) =>
    attackTaps(seat, cards[i], p) ? [p, { kind: 'tap', cardId: cards[i].cardId, tapped: true }] : [p]);
/** One card placed: the place itself, or a batch "attacked <whom> with" that also taps it. */
function attackPlace(seat, c, place) {
    if (!attackTaps(seat, c, place)) return place;
    const name = place.attackWalker != null ? findCard(place.attackWalker)?.card.name ?? ''
        : place.attackTarget != null ? seatName(snap, place.attackTarget) : '';
    return { kind: 'batch', label: name ? t('batch.attacked', { name }) : t('batch.moved'), actions: withAttackTaps(seat, [c], [place]) };
}

// How bright the playmat is where the front line sits (its top strip), so the line can pick colors that show on it.
// 'light' or 'dark' once measured; no playmat leaves the felt, which is dark.
const artTones = new Map();
function artTone(uuid) {
    if (artTones.has(uuid)) return artTones.get(uuid);
    const tone = new Promise(resolve => {
        const img = new Image();
        img.onload = () => {
            try {
                const c = document.createElement('canvas');
                c.width = 32; c.height = 10;
                const g = c.getContext('2d', { willReadFrequently: true });
                g.drawImage(img, 0, 0, img.naturalWidth, img.naturalHeight * .3, 0, 0, c.width, c.height);
                const d = g.getImageData(0, 0, c.width, c.height).data;
                let sum = 0;
                for (let i = 0; i < d.length; i += 4) sum += .2126 * d[i] + .7152 * d[i + 1] + .0722 * d[i + 2];
                resolve(sum / (d.length / 4) > 140 ? 'light' : 'dark');
            } catch { resolve('dark'); }
        };
        img.onerror = () => resolve('dark');
        img.src = art.playField(uuid);
    });
    artTones.set(uuid, tone);
    return tone;
}

function applyArtTone(el, uuid) {
    el.dataset.artUuid = uuid ?? '';
    if (!uuid) { el.dataset.artTone = 'dark'; return; }
    artTone(uuid).then(tone => { if (el.dataset.artUuid === uuid) el.dataset.artTone = tone; });
}

// One lane's cards in combat. Identical unblocked attackers (a swarm of tokens) are one stack with a count, so two dozen
// still fit; the more there are, the smaller they get, wrapping onto a second row.
function laneGhostsHtml(o, ghost, extra) {
    const inCombat = o.battlefield.filter(c => c.inCombat).sort((a, b) => a.x - b.x);
    const blocked = new Set(game.players.flatMap(q => q.battlefield).filter(c => c.blocking != null).map(c => c.blocking));
    const dies = new Set(game.combat?.dies ?? []);
    const groups = [];
    const byKey = new Map();
    for (const c of inCombat) {
        const pt = ptOf(c);
        const key = o.seat === game.activeSeat && !blocked.has(c.cardId) && !c.commander
            ? [c.name, c.artUuid, c.faceDown, c.attackTarget, c.attackWalker, c.tapped, pt?.power, pt?.toughness, JSON.stringify(c.counters ?? {}), (c.keywords ?? []).join(), dies.has(c.cardId)].join('|')
            : `#${c.cardId}`;
        const g = byKey.get(key);
        if (g) g.n++;
        else { const ng = { c, n: 1 }; byKey.set(key, ng); groups.push(ng); }
    }
    const count = groups.length + extra.length;
    return `<div class="ghosts${count > 6 ? ' crowded' : ''}" style="--count:${Math.max(1, count)}">${groups.map(g => ghost(g.c, o, g.n)).join('')}${extra.join('')}</div>`;
}

function renderFrontLine(box, p) {
    const opps = opponentsOf(p.seat);
    box.classList.toggle('has-ghosts', opps.some(o => o.battlefield.some(c => c.inCombat)));
    const ghost = (c, o, n = 1) => {
        const attacking = o.seat === game.activeSeat;
        const atMe = attacking && c.attackTarget === p.seat;
        const dies = game.combat?.dies.includes(c.cardId);
        return `<div class="card ghost ${attacking ? 'attacking' : 'blocking'}${atMe ? ' at-me' : ''}${c.tapped ? ' tapped' : ''}${dies ? ' dies' : ''}${n > 1 ? ' stacked' : ''}" data-inspect="${c.cardId}"${attacking ? ` data-attacker="${c.cardId}"` : ''}>
            ${cardHtml(c, { sleeveUuid: sleeveOf(c.owner), stats: true })}${n > 1 ? `<span class="mcount">×${n}</span>` : ''}
            <span class="ghost-tag" title="${esc(o.name)}${c.attackTarget ? ` → ${attackedName(c)}` : ''}">${attacking ? `⚔ ${atMe && c.attackWalker == null ? th('combat.you') : attackedName(c) ?? esc(o.name)}` : '🛡'}</span></div>`;
    };
    // On my turn each lane also shows that opponent's planeswalkers: drop an attacker on one to attack it.
    const walkerGhost = c => `<div class="card ghost walker${game.combat?.dies.includes(c.cardId) ? ' dies' : ''}" data-inspect="${c.cardId}" data-walker="${c.cardId}" title="${th('combat.dropOnWalker', { name: esc(c.name ?? '') })}">
            ${cardHtml(c, { sleeveUuid: sleeveOf(c.owner), stats: true })}
            <span class="ghost-tag">◆ ${c.counters?.loyalty ?? 0}</span></div>`;
    const myTurn = game.activeSeat === p.seat;
    const attackingLane = o => p.battlefield.some(c => c.inCombat && c.attackTarget === o.seat);
    setHtml(box, opps.length ? opps.map(o => `<div class="lane${myTurn && attackingLane(o) ? ' attacked' : ''}" data-lane="${o.seat}">
        <span class="frontline-label">${myTurn ? th('frontline.attack', { name: esc(o.name) }) : esc(o.name)}</span>
        ${laneGhostsHtml(o, ghost, myTurn ? o.battlefield.filter(c => isWalker(c) && !c.inCombat).map(walkerGhost) : [])}</div>`).join('')
        : `<div class="lane"><span class="frontline-label">${th('frontline.label')}</span></div>`);
}

// ---- Mana bar ----

function renderManaBar(bar, p) {
    const docked = p.battlefield.filter(c => c.docked);
    const groups = manaGroups(docked);
    const groupHtml = g => {
        const shown = g.cards.slice(0, 4);
        return `<div class="mgroup${g.tapped ? ' tapped' : ''}" data-mgroup="${esc(g.key)}" data-ids="${g.cards.map(c => c.cardId).join(' ')}" style="--n:${shown.length}">
            ${shown.map((c, i) => `<div class="card" style="--i:${i}">${cardHtml(c, { sleeveUuid: sleeveOf(c.owner) })}</div>`).join('')}
            ${g.cards.length > 1 ? `<span class="mcount">×${g.cards.length}</span>` : ''}${attachedTagHtml(g)}${manaCountersHtml(g)}</div>`;
    };
    const untapped = groups.filter(g => !g.tapped), tapped = groups.filter(g => g.tapped);
    setHtml(bar, docked.length ? `
        <div class="mb-side mb-untapped">${untapped.map(groupHtml).join('') || `<span class="muted small">${th('mana.allTapped')}</span>`}</div>
        <div class="mb-side mb-tapped">
            <div class="mb-sum"><div><span class="muted">${th('mana.tapped')}</span>
                ${tapped.length ? `<button data-untap-mana title="${th('mana.untapAllTitle')}">↺</button>` : ''}</div>${manaPipsHtml(tappedMana(docked))}</div>
            ${tapped.map(groupHtml).join('')}</div>`
        : `<span class="muted small mb-empty">${th('mana.emptyHint')}</span>`);
}

// What is attached to the lands of a mana bar stack (Wild Growth): named on a tag across the top.
function attachedTagHtml(g) {
    if (!g.attached.length) return '';
    const names = [...new Set(g.attached.map(a => a.name ?? t('card.faceDownTitle')))];
    return `<span class="mattached" title="${esc(names.join(', '))}">🔗 ${esc(names.join(', '))}</span>`;
}

// Tap a stack to tap one card of it (or untap one, on the tapped side). Hold for that card's menu. Drag to take
// one card out (onto the field, a zone, ...).
function onManaPointerDown(e) {
    const g = e.target.closest('.mgroup');
    if (!g) return;
    e.preventDefault();
    const seatEl = g.closest('.seat');
    const seat = +seatEl.dataset.seat;
    const p = game.players.find(p => p.seat === seat);
    const group = manaGroups(p.battlefield.filter(c => c.docked)).find(x => x.key === g.dataset.mgroup);
    if (!group) return;
    const card = group.cards[0];
    const start = { x: e.clientX, y: e.clientY };
    const field = seatEl.querySelector('.field');
    const hover = dropHover(seat);
    let floating = null, held = false;
    const hold = setTimeout(() => {
        held = true;
        openOverlay(seat, { type: 'card', cardId: card.cardId, zone: 'Battlefield' });
    }, HOLD_MS);

    // The capture is on the mana bar, not the stack: the stack is redrawn whenever a land of that seat changes.
    follow(g.closest('.manabar'), e, {
        move: ev => {
            if (!floating && Math.hypot(ev.clientX - start.x, ev.clientY - start.y) < DRAG_PX) return;
            if (held) return;
            clearTimeout(hold);
            if (!floating) {
                floating = document.createElement('div');
                floating.className = 'card dragging floating';
                floating.innerHTML = cardHtml(card, { sleeveUuid: sleeveOf(card.owner) });
                field.append(floating);
                dragStarted(seatEl);
            }
            const raw = rawPoint(field, ev);
            floating.style.left = `${raw.x * 100}%`;
            floating.style.top = `${raw.y * 100}%`;
            hover.update(ev, floating);
        },
        end: (ev, cancelled) => {
            clearTimeout(hold);
            hover.clear();
            if (floating) {
                const done = () => { floating.remove(); dragEnded(seatEl); render(); };
                if (cancelled) return done();
                dropCard(seat, card, ev, floating).finally(done);
            } else if (!held && !cancelled) tapCard(seat, card);
        },
    });
}

// Tap (or untap) a card; one that makes one of several colors asks which, in the seat's area.
function tapCard(seat, card) {
    if (!card.tapped && manaColors(card).length) return openOverlay(seat, { type: 'manaColor', cardId: card.cardId });
    return act(seat, { kind: 'tap', cardId: card.cardId, tapped: !card.tapped });
}

// ---- Gestures ----
// Several players use the table at once, often with more than one finger down. Each gesture follows only the finger
// that started it: a second finger on the same card, stack or field starts nothing and can't take the first one's
// gesture over. It listens on the window, so it still ends cleanly when what it started on was redrawn or removed
// by someone else's action.

const HOLD_MS = 450; // held this long without moving: the menu
const DRAG_PX = 12; // moved this far: a drag, not a tap
const EDGE_SLACK = 28; // px just outside a player's own seat that still count as their own battlefield

const busy = new WeakSet(); // elements with a finger's gesture running on them

function follow(el, e, { move, end }) {
    const id = e.pointerId;
    busy.add(el);
    try { el.setPointerCapture(id); } catch { /* already gone */ }
    const onMove = ev => { if (ev.pointerId === id) move?.(ev); };
    const onEnd = ev => {
        if (ev.pointerId !== id) return;
        removeEventListener('pointermove', onMove);
        removeEventListener('pointerup', onEnd);
        removeEventListener('pointercancel', onEnd);
        busy.delete(el);
        end(ev, ev.type !== 'pointerup');
    };
    addEventListener('pointermove', onMove);
    addEventListener('pointerup', onEnd);
    addEventListener('pointercancel', onEnd);
}

// A seat with a card being dragged out of it is drawn over the others (app.css .drag-src), until its last drag ends.
function dragStarted(seatEl) {
    seatEl.dataset.drags = (+seatEl.dataset.drags || 0) + 1;
    seatEl.classList.add('drag-src');
}

function dragEnded(seatEl) {
    const n = Math.max(0, (+seatEl.dataset.drags || 0) - 1);
    seatEl.dataset.drags = n;
    if (!n) seatEl.classList.remove('drag-src');
}

// Pointer position as 0..1 inside `box`, from the point of view of the player sitting at it (the top row is upside down).
function localPoint(box, e) {
    const { x, y } = rawPoint(box, e);
    return { x: Math.min(1, Math.max(0, x)), y: Math.min(1, Math.max(0, y)) };
}

// Same, but not clamped: outside 0..1 means the pointer is off the box.
function rawPoint(box, e) {
    const r = box.getBoundingClientRect();
    let x = (e.clientX - r.left) / r.width, y = (e.clientY - r.top) / r.height;
    if (flipped(box)) [x, y] = [1 - x, 1 - y];
    return { x, y };
}

// ---- Dropping cards ----

/**
 * What a card dragged out of `seat` would land on at e: a zone, a mana bar or a battlefield (data-drop), skipping the
 * dragged cards themselves. Nothing under another player's open menu: it is in the way. Just outside the dragging
 * player's own seat (the gap to the next one, the screen edge) is still their own battlefield, so a card dropped a
 * little too far is neither asked about nor handed to the neighbour.
 */
function dropTarget(e, ignore, seat) {
    for (const el of document.elementsFromPoint(e.clientX, e.clientY)) {
        if (el.classList.contains('overlay')) return null;
        if (el.dataset?.drop && !ignore?.contains(el) && !el.closest('.card.dragging')) return el;
    }
    const own = seat != null ? seatEls.get(seat) : null;
    if (!own) return null;
    const r = own.getBoundingClientRect();
    const near = e.clientX > r.left - EDGE_SLACK && e.clientX < r.right + EDGE_SLACK && e.clientY > r.top - EDGE_SLACK && e.clientY < r.bottom + EDGE_SLACK;
    const inside = e.clientX >= r.left && e.clientX <= r.right && e.clientY >= r.top && e.clientY <= r.bottom;
    return near && !inside ? own.querySelector('.field') : null;
}

// The attacker (on a defender's own front line) a card dropped at e would be stacked on, to block it.
// On the active player's own front line: the planeswalker ghost (in a lane) under the finger, to attack it.
function walkerAt(e, field, seat) {
    if (game.activeSeat !== seat || +field.closest('.seat').dataset.seat !== seat) return null;
    return document.elementsFromPoint(e.clientX, e.clientY).find(el => el.dataset?.walker && field.contains(el)) ?? null;
}

function attackerAt(e, field, seat) {
    if (game.activeSeat === seat || +field.closest('.seat').dataset.seat !== seat) return null;
    return document.elementsFromPoint(e.clientX, e.clientY).find(el => el.dataset?.attacker && field.contains(el)) ?? null;
}

// While dragging out of `seat`: light up what the card would land on (a zone, a mana bar, a battlefield or its front
// line, the lane it would attack, the attacker it would block). One per drag, lighting only its own marks, so
// several players can drag at once without clearing each other's.
function dropHover(seat) {
    let lit = [];
    const light = (el, cls) => { if (el) { el.classList.add(cls); lit.push([el, cls]); } };
    const clear = () => {
        for (const [el, cls] of lit) el.classList.remove(cls);
        lit = [];
    };
    return {
        clear,
        update(e, ignore) {
            clear();
            const t = dropTarget(e, ignore, seat);
            if (!t) return;
            light(t, 'drop-hover');
            const own = +t.closest('.seat').dataset.seat === seat;
            if (t.dataset.drop !== 'Battlefield') {
                if (t.dataset.drop === 'ManaBar' && !own) light(t, 'give-hover');
                return;
            }
            const pt = localPoint(t, e);
            if (pt.y > FRONT) {
                if (!own) light(t, 'give-hover');
                return;
            }
            // On the player's own front line only the lane (the player) it would attack lights up.
            if (!own) return light(t, 'front-hover');
            const lane = laneAt(seat, pt.x);
            if (lane != null) light(t.querySelector(`.lane[data-lane="${lane}"]`), 'hover');
            light(attackerAt(e, t, seat), 'block-hover');
            light(walkerAt(e, t, seat), 'block-hover');
        },
    };
}

/**
 * A card from `seat`'s battlefield dropped at e. Onto a zone: it goes there. Its own field: moved (snapping to the
 * front line near the far edge, attacking the player of that lane; stacked on an attacker, blocking it). Another
 * player's front line: it attacks them. Elsewhere on another player's field or mana bar: asks first, then they get
 * control of it. Off the board: ask where it should go.
 */
function dropCard(seat, card, e, ignore) {
    const target = dropTarget(e, ignore, seat);
    const cardId = card.cardId;
    if (!target) {
        openOverlay(seat, { type: 'card', cardId, zone: 'Battlefield', movesOnly: true });
        return Promise.resolve();
    }
    const toSeat = +target.closest('.seat').dataset.seat;
    const to = target.dataset.drop;
    if (to === 'Inspect') {
        openOverlay(toSeat, { type: 'inspect', cardId });
        return Promise.resolve();
    }
    if (to === 'ManaBar') {
        if (toSeat !== seat) return askGive(seat, [card], toSeat, [{ kind: 'move', cardId, to: 'Battlefield', toSeat, docked: true }]);
        return card.docked ? Promise.resolve() : act(seat, { kind: 'place', cardId, x: card.x, y: card.y, docked: true });
    }
    if (to === 'Battlefield') {
        const { x, y } = localPoint(target, e);
        const attacker = attackerAt(e, target, seat);
        if (attacker) return act(seat, { kind: 'place', cardId, x, y: FRONT_Y, blocks: +attacker.dataset.attacker });
        const walker = walkerAt(e, target, seat);
        if (walker) return act(seat, attackPlace(seat, card, { kind: 'place', cardId, x, y: FRONT_Y, attackWalker: +walker.dataset.walker }));
        if (toSeat === seat) return act(seat, attackPlace(seat, card, placeOwn(seat, card, x, y)));
        if (y <= FRONT) return act(seat, attackPlace(seat, card, { kind: 'place', cardId, x: card.docked ? 0.5 : card.x, y: FRONT_Y, attackTarget: toSeat }));
        return askGive(seat, [card], toSeat, [{ kind: 'move', cardId, to, toSeat, x, y }]);
    }
    return act(seat, { kind: 'move', cardId, to });
}

// Handing cards to another player is asked about first: with several players their seats sit side by side, and a
// card dragged a bit too far would otherwise change hands.
function askGive(seat, cards, toSeat, actions) {
    openOverlay(seat, { type: 'give', cardIds: cards.map(c => c.cardId), toSeat, actions });
    return Promise.resolve();
}

// Tap a card to tap/untap it, hold it for its menu, drag it around, onto a zone (graveyard, hand, ...), the mana
// bar, the front line, or another player's battlefield. Each finger drags its own card, so several players can
// move cards at once.
function onCardPointerDown(e) {
    if (e.button > 0) return; // right / middle mouse button
    if (e.target.closest('.mgroup')) return onManaPointerDown(e);
    if (e.target.classList.contains('field')) return onFieldPointerDown(e);
    const ce = e.target.closest('.field > .card');
    if (!ce || ce.classList.contains('floating')) return;
    e.preventDefault();
    if (busy.has(ce)) return; // another finger already has it
    const field = ce.parentElement;
    const seatEl = ce.closest('.seat');
    const seat = +seatEl.dataset.seat;
    const cardId = +ce.dataset.card;
    const start = { x: e.clientX, y: e.clientY };
    const sel = selectedIn(seat);
    // Dragging a selected card drags the whole selection.
    if (sel.has(cardId) && sel.size > 1) return dragGroup(e, ce, field, seat, cardId, sel);
    const hover = dropHover(seat);
    let dragging = false, held = false;
    const hold = setTimeout(() => {
        held = true;
        openOverlay(seat, { type: 'card', cardId, zone: 'Battlefield' });
    }, HOLD_MS);

    follow(ce, e, {
        move: ev => {
            if (!dragging && Math.hypot(ev.clientX - start.x, ev.clientY - start.y) < DRAG_PX) return;
            if (held) return;
            clearTimeout(hold);
            if (!dragging) dragStarted(seatEl);
            dragging = true;
            ce.classList.add('dragging');
            // The card follows the finger anywhere, even off its own field, so it can be dropped on a zone or another seat.
            const raw = rawPoint(field, ev);
            ce.style.left = `${raw.x * 100}%`;
            ce.style.top = `${raw.y * 100}%`;
            ce.classList.toggle('off-board', !dropTarget(ev, ce, seat));
            hover.update(ev, ce);
        },
        end: (ev, cancelled) => {
            clearTimeout(hold);
            hover.clear();
            const done = () => { ce.classList.remove('dragging', 'off-board'); dragEnded(seatEl); render(); };
            const card = findCard(cardId)?.card;
            if (dragging && (cancelled || !card)) done();
            else if (dragging) dropCard(seat, card, ev, ce).finally(done);
            else if (!held && !cancelled && card) {
                // While cards are selected, tapping one of this seat's cards adds it to (or takes it out of) the selection.
                const now = selectedIn(seat);
                if (now.size && !card.docked) {
                    const next = new Set(now);
                    if (!next.delete(cardId)) next.add(cardId);
                    setSelection(seat, next);
                } else tapCard(seat, card);
            }
        },
    });
}

// Drag on an empty part of a battlefield: draw a rectangle, and the cards whose middle is inside it are selected
// (just touching a corner doesn't count: on a crowded field that would pick up the neighbours too). A tap on empty
// battlefield clears the selection.
function onFieldPointerDown(e) {
    const field = e.target;
    const seatEl = field.closest('.seat');
    if (!seatEl.classList.contains('playing')) return;
    e.preventDefault();
    if (busy.has(field)) return; // one rectangle per field
    const seat = +seatEl.dataset.seat;
    const start = localPoint(field, e), startPx = { x: e.clientX, y: e.clientY };
    let box = null;
    const hits = () => [...field.querySelectorAll(':scope > .card:not(.dragging)')];

    follow(field, e, {
        move: ev => {
            if (!box && Math.hypot(ev.clientX - startPx.x, ev.clientY - startPx.y) < DRAG_PX) return;
            if (!box) {
                box = document.createElement('div');
                box.className = 'marquee';
                field.append(box);
            }
            const pt = localPoint(field, ev);
            box.style.left = `${Math.min(start.x, pt.x) * 100}%`;
            box.style.top = `${Math.min(start.y, pt.y) * 100}%`;
            box.style.width = `${Math.abs(pt.x - start.x) * 100}%`;
            box.style.height = `${Math.abs(pt.y - start.y) * 100}%`;
            const r = box.getBoundingClientRect();
            for (const ce of hits()) {
                const c = ce.getBoundingClientRect(), cx = (c.left + c.right) / 2, cy = (c.top + c.bottom) / 2;
                ce.classList.toggle('marquee-hit', cx >= r.left && cx <= r.right && cy >= r.top && cy <= r.bottom);
            }
        },
        end: (ev, cancelled) => {
            const picked = hits().filter(ce => ce.classList.contains('marquee-hit'));
            for (const ce of field.querySelectorAll(':scope > .card.marquee-hit')) ce.classList.remove('marquee-hit');
            box?.remove();
            if (cancelled) return;
            if (box) setSelection(seat, new Set(picked.map(ce => +ce.dataset.card)));
            else if (selections.has(seat)) setSelection(seat, new Set());
        },
    });
}

// Drag every selected card together, keeping their layout. Dropped on a zone they all go there; on another
// player's battlefield they all change control, once that is confirmed (or attack them, on their front line); off
// the board, the bulk menu asks where they go.
function dragGroup(e, target, field, seat, grabbedId, sel) {
    const p = game.players.find(p => p.seat === seat);
    const cards = p.battlefield.filter(c => sel.has(c.cardId));
    const grabbed = cards.find(c => c.cardId === grabbedId);
    const els = new Map(cards.map(c => [c.cardId, field.querySelector(`:scope > [data-card="${c.cardId}"]`)]));
    // Another finger is already moving one of these: leave them to it.
    if ([...els.values()].some(el => el && busy.has(el))) return;
    const startPt = rawPoint(field, e), startPx = { x: e.clientX, y: e.clientY };
    const seatEl = field.closest('.seat');
    const hover = dropHover(seat);
    let dragging = false, held = false, delta = { x: 0, y: 0 };
    const hold = setTimeout(() => {
        held = true;
        openOverlay(seat, { type: 'bulk' });
    }, HOLD_MS);
    for (const el of els.values()) if (el && el !== target) busy.add(el);

    follow(target, e, {
        move: ev => {
            if (!dragging && Math.hypot(ev.clientX - startPx.x, ev.clientY - startPx.y) < DRAG_PX) return;
            if (held) return;
            clearTimeout(hold);
            if (!dragging) {
                for (const el of els.values()) el?.classList.add('dragging');
                dragStarted(seatEl);
            }
            dragging = true;
            const raw = rawPoint(field, ev);
            delta = { x: raw.x - startPt.x, y: raw.y - startPt.y };
            const off = !dropTarget(ev, target, seat);
            for (const c of cards) {
                const el = els.get(c.cardId);
                if (!el) continue;
                el.style.left = `${(c.x + delta.x) * 100}%`;
                el.style.top = `${(c.y + delta.y) * 100}%`;
                el.classList.toggle('off-board', off);
            }
            hover.update(ev, target);
        },
        end: (ev, cancelled) => {
            clearTimeout(hold);
            hover.clear();
            for (const el of els.values()) if (el !== target) busy.delete(el);
            const done = () => {
                for (const el of els.values()) el?.classList.remove('dragging', 'off-board');
                if (dragging) dragEnded(seatEl);
                render();
            };
            if (cancelled || held) return done();
            if (!dragging) {
                // A tap on a selected card takes it out of the selection.
                const next = new Set(selectedIn(seat));
                next.delete(grabbedId);
                setSelection(seat, next);
                return done();
            }
            // Cards that left the battlefield meanwhile (someone else's action) stay out of it.
            const still = cards.filter(c => findCard(c.cardId)?.zone === 'Battlefield');
            if (!still.length) return done();
            dropGroup(seat, still, grabbed, delta, ev, target).finally(done);
        },
    });
}

function dropGroup(seat, cards, grabbed, delta, e, ignore) {
    const clamp = v => Math.min(1, Math.max(0, v));
    const target = dropTarget(e, ignore, seat);
    if (!target || target.dataset.drop === 'Inspect') {
        openOverlay(seat, { type: 'bulk', movesOnly: true });
        return Promise.resolve();
    }
    const toSeat = +target.closest('.seat').dataset.seat;
    const to = target.dataset.drop;
    let actions, label;
    if (to === 'ManaBar' && toSeat === seat) {
        label = t('batch.toManaBar');
        actions = cards.map(c => ({ kind: 'place', cardId: c.cardId, x: c.x, y: c.y, docked: true }));
    } else if (to === 'Battlefield' && toSeat === seat && walkerAt(e, target, seat)) {
        const walker = +walkerAt(e, target, seat).dataset.walker;
        label = t('batch.attacked', { name: findCard(walker)?.card.name ?? '' });
        actions = withAttackTaps(seat, cards, cards.map(c => ({ kind: 'place', cardId: c.cardId, x: clamp(c.x + delta.x), y: FRONT_Y, attackWalker: walker })));
    } else if (to === 'Battlefield' && toSeat === seat) {
        label = t('batch.moved');
        actions = cards.map(c => {
            const x = clamp(c.x + delta.x);
            const attackTarget = attackTargetAt(seat, x);
            return { kind: 'place', cardId: c.cardId, x, y: clamp(c.y + delta.y), attackTarget, attackWalker: keptWalker(c, attackTarget) };
        });
        actions = withAttackTaps(seat, cards, actions);
    } else if (to === 'Battlefield' && localPoint(target, e).y <= FRONT) {
        label = t('batch.attacked', { name: seatName(snap, toSeat) });
        actions = withAttackTaps(seat, cards, cards.map(c => ({ kind: 'place', cardId: c.cardId, x: c.x, y: FRONT_Y, attackTarget: toSeat })));
    } else if (to === 'Battlefield' || to === 'ManaBar') {
        // Same layout around the drop point, as the new controller sees their battlefield.
        const at = localPoint(target, e);
        return askGive(seat, cards, toSeat, cards.map(c => ({ kind: 'move', cardId: c.cardId, to: 'Battlefield', toSeat, docked: to === 'ManaBar',
            x: clamp(at.x + c.x - grabbed.x), y: clamp(at.y + c.y - grabbed.y) })));
    } else {
        label = t('batch.movedTo', { zone: t(`zone.${to}`) });
        actions = cards.map(c => ({ kind: 'move', cardId: c.cardId, to }));
    }
    return act(seat, { kind: 'batch', label, actions });
}

// While cards are selected, the zone strip shows the selection bar (count, common actions, More…, Clear) in place
// of the player's name, so it never covers the battlefield and the zones stay drop targets.
const bulkActionMaps = new Map(); // SeatIndex -> Map(actionId -> action), from the most recent render

function bulkBarHtml(p, cards) {
    const actions = bulkActions(cards);
    bulkActionMaps.set(p.seat, new Map(actions.map(a => [a.id, a])));
    return `<div class="bulk"><b>${th('bulk.selected', { count: cards.length })}</b>${actionButtons(actions.filter(a => a.bar), 'data-bulk')}
        <button data-bulk-more>${th('button.more')}</button><button data-bulk-clear title="${th('bulk.clear')}">✕</button></div>`;
}

// ---- Seat overlays: card menu, graveyard/exile/command list, library and player menus ----

function openOverlay(seat, what) {
    overlays.set(seat, what);
    render();
}

function closeOverlay(seat) {
    overlays.delete(seat);
    render();
}

// Overlay actions run from the most recent render, keyed by data-action.
const overlayActions = new Map(); // SeatIndex -> Map(actionId -> action)

const isPile = zone => ['Graveyard', 'Exile', 'Command'].includes(zone);

// The cards of a pile in the order its list shows them (top card first).
const pileOrder = (player, zone) => player[zone.toLowerCase()].slice().reverse();

// P/T line with boosts, for the big card views.
function statsHtml(c) {
    const pt = ptOf(c);
    if (!pt && !c.boosts?.length) return '';
    return `<div class="stats">${pt ? `<span class="pt big ${pt.change}">${esc(pt.power)}/${esc(pt.toughness)}</span>` : ''}
        ${pt && pt.change ? `<span class="muted small">${th('card.printed', { power: esc(c.power), toughness: esc(c.toughness) })}</span>` : ''}
        ${(c.boosts ?? []).map(b => `<div class="small boost-line">${esc(boostText(b))}</div>`).join('')}</div>`;
}

// Attached cards, and what a card is attached to.
function attachmentsHtml(c) {
    const host = c.attachedTo != null ? findCard(c.attachedTo)?.card : null;
    const on = game.players.flatMap(p => p.battlefield).filter(x => x.attachedTo === c.cardId);
    return (host ? `<div class="small muted">${th('card.attachedTo', { name: esc(host.name ?? t('card.aFaceDown')) })}</div>` : '')
        + (on.length ? `<div class="small muted">${th('card.with', { names: on.map(x => esc(x.name ?? t('card.aFaceDown'))).join(th('list.comma')) })}</div>` : '');
}

// Every card on the battlefield, by player, to pick one (attach to, boost source).
function pickCardsHtml(excludeId, attr) {
    return game.players.map(pl => {
        const cards = pl.battlefield.filter(c => c.cardId !== excludeId);
        if (!cards.length) return '';
        return `<h4>${esc(pl.name)}</h4><div class="overlay-cards pick-cards">${cards.map(c =>
            `<div class="card" ${attr}="${c.cardId}">${cardHtml(c, { sleeveUuid: sleeveOf(c.owner), stats: true })}</div>`).join('')}</div>`;
    }).join('');
}

function renderOverlay(el, p) {
    const box = el.querySelector('.overlay');
    const o = overlays.get(p.seat);
    if (o?.type === 'counters') return renderCounterPanel(box, p, o);
    if (o?.type === 'tokens') return renderTokenPanel(box, p);
    if (box.dataset.panel) {
        box.dataset.panel = '';
        box._html = null; // the panel wrote its own HTML
    }
    let html = null, actions = [], cardMenu = false;

    if (o?.type === 'card') {
        const found = findCard(o.cardId);
        if (found && found.zone === o.zone) {
            const c = found.card;
            cardMenu = true;
            actions = cardActions(c, o.zone);
            // Dragged off the board: just the places it can go, with the full menu one tap away.
            if (o.movesOnly) actions = actions.filter(a => /^(to[A-Z]|remove)/.test(a.id));
            // Graveyard, exile, command zone: step through the pile without going back to the list.
            let nav = '';
            if (isPile(o.zone)) {
                const list = pileOrder(found.player, o.zone);
                const i = list.findIndex(x => x.cardId === c.cardId);
                nav = `<div class="pile-nav"><button data-nav="-1"${i > 0 ? '' : ' disabled'}>◀</button>
                    <span class="muted">${th('pile.position', { i: i + 1, count: list.length })}</span>
                    <button data-nav="1"${i < list.length - 1 ? '' : ' disabled'}>▶</button>
                    <button data-open="${o.zone}">${th('pile.all')}</button></div>`;
            }
            const onField = o.zone === 'Battlefield';
            html = `<div class="overlay-card"><div class="card big-card">${cardHtml(c, { sleeveUuid: sleeveOf(c.owner), large: true, stats: onField })}</div>
                    <div class="overlay-side"><h3>${o.movesOnly ? th('overlay.moveTitle', { name: esc(c.name ?? t('card.faceDownLower')) }) : esc(c.name ?? t('card.faceDownLower'))}</h3>
                    ${nav}
                    ${c.type && !o.movesOnly ? `<div class="muted">${esc(c.type)}</div>` : ''}
                    ${c.chosen && !o.movesOnly ? `<div class="small">${th('card.chosenLine', { chosen: `<b>${esc(c.chosen)}</b>` })}</div>` : ''}
                    ${onField && !o.movesOnly ? statsHtml(c) + attachmentsHtml(c) + quickCountersHtml(c, `${p.seat}:`) : ''}
                    ${onField && !o.movesOnly ? abilityButtonsHtml(c) : ''}
                    ${onField && !o.movesOnly && !c.docked && found.player.seat === p.seat ? `<div class="options"><button data-select-card>${th(selectedIn(p.seat).has(c.cardId) ? 'select.remove' : 'select.add')}</button></div>` : ''}
                    <div class="options${o.movesOnly ? ' big-options' : ''}">${actionButtons(actions)}</div>
                    ${o.movesOnly ? `<button data-more>${th('overlay.allActions')}</button>` : ''}
                    <button class="overlay-close" data-close>${th(o.movesOnly ? 'button.cancel' : 'button.close')}</button></div></div>`;
        }
    } else if (o?.type === 'inspect') {
        // Dropped on Inspect, or a card on another front line tapped: as big as the seat allows.
        const found = o.cardId != null ? findCard(o.cardId) : null;
        if (found) {
            const c = found.card;
            const mine = found.zone === 'Battlefield' && found.player.seat === p.seat;
            cardMenu = true;
            html = `<div class="overlay-card inspect"><div class="card big-card" data-close>${cardHtml(c, { sleeveUuid: sleeveOf(c.owner), large: true, stats: found.zone === 'Battlefield' })}</div>
                <div class="overlay-side"><h3>${esc(c.name ?? t('card.faceDownLower'))}</h3>
                <div class="muted">${found.zone !== 'Battlefield' ? th('inspect.inZone', { player: esc(found.player.name), zone: th(`zone.${found.zone}`) }) : esc(found.player.name)}</div>
                ${c.type ? `<div class="muted">${esc(c.type)}</div>` : ''}
                ${found.zone === 'Battlefield' ? statsHtml(c) + attachmentsHtml(c) : ''}
                ${mine ? quickCountersHtml(c, `${p.seat}:`) + `<button data-more-card>${th('overlay.allActions')}</button>` : ''}
                <button class="overlay-close" data-close>${th('button.close')}</button></div></div>`;
        } else {
            html = `<h3>${th('inspect.title')}</h3><div class="muted">${th('inspect.help')}</div>`;
        }
    } else if (o?.type === 'ability') {
        const found = findCard(o.cardId);
        const ab = found?.zone === 'Battlefield' ? found.card.abilities?.find(a => a.index === o.index) : null;
        if (ab && ab.supported && !ab.blocked) html = abilityChooseHtml(found.card, ab, o);
    } else if (o?.type === 'manaColor') {
        const found = findCard(o.cardId);
        const colors = found?.zone === 'Battlefield' && !found.card.tapped ? manaColors(found.card) : [];
        if (colors.length)
            html = `<h3>${th('mana.whichColor', { card: esc(found.card.name ?? '') })}</h3>
                <div class="options big-options mana-colors">${colors.map(col => `<button data-tap-for="${col}">${pipHtml(col)}</button>`).join('')}</div>
                <div class="options"><button data-tap-plain>${th('mana.tapNoColor')}</button></div>`;
    } else if (o?.type === 'give') {
        // A card (or the selection) dropped on another player's battlefield or mana bar: hand it over?
        const cards = o.cardIds.map(id => findCard(id)).filter(f => f?.zone === 'Battlefield' && f.player.seat === p.seat).map(f => f.card);
        if (cards.length === o.cardIds.length && game.players.some(x => x.seat === o.toSeat && !x.lost)) {
            const name = esc(playerName(o.toSeat));
            const what = cards.length === 1 ? `<b>${esc(cards[0].name ?? t('card.faceDownLower'))}</b>` : th('give.cards', { count: cards.length });
            html = `<h3>${th('give.title', { name, what })}</h3>
                <div class="overlay-cards bulk-cards">${cards.map(c => `<div class="card">${cardHtml(c, { sleeveUuid: sleeveOf(c.owner) })}</div>`).join('')}</div>
                <div class="options big-options"><button class="primary" data-give>${th('give.confirm', { name })}</button></div>`;
        }
    } else if (o?.type === 'attach') {
        const found = findCard(o.cardId);
        if (found?.zone === 'Battlefield') {
            html = `<h3>${th('attach.title', { name: esc(found.card.name ?? t('card.faceDownLower')) })}</h3>
                <div class="muted small">${th('attach.help')}</div>${pickCardsHtml(o.cardId, 'data-attach-to')}`;
        }
    } else if (o?.type === 'bulk') {
        const sel = selectedIn(p.seat);
        const cards = p.battlefield.filter(c => sel.has(c.cardId));
        if (cards.length) {
            let list = bulkActions(cards);
            if (o.movesOnly) list = list.filter(a => /^to[A-Z]/.test(a.id));
            html = `<h3>${th(o.movesOnly ? 'bulk.moveTitle' : 'bulk.title', { count: cards.length })}</h3>
                <div class="overlay-cards bulk-cards">${cards.map(c =>
                    `<div class="card">${cardHtml(c, { sleeveUuid: sleeveOf(c.owner) })}</div>`).join('')}</div>
                <div class="options${o.movesOnly ? ' big-options' : ''}">${actionButtons(list, 'data-bulk')}</div>
                ${o.movesOnly ? `<button data-bulk-more>${th('overlay.allActions')}</button>` : ''}`;
        }
    } else if (o?.type === 'zone') {
        const cards = pileOrder(p, o.zone);
        const byType = zoneSort.get(p.seat) === 'type' && o.zone !== 'Command';
        const grid = list => `<div class="overlay-cards pile-cards">${list.map(c =>
            `<div class="card" data-pick="${c.cardId}">${cardHtml(c, { sleeveUuid: sleeveOf(c.owner) })}</div>`).join('')}</div>`;
        html = `<div class="row-between"><h3>${th('zone.withCount', { zone: th(`zoneTitle.${o.zone}`), count: cards.length })}</h3>
                ${o.zone !== 'Command' && cards.length > 1 ? `<div class="cols-picker">
                    <button data-sort="order" class="${byType ? '' : 'on'}">${th('sort.newest')}</button>
                    <button data-sort="type" class="${byType ? 'on' : ''}">${th('sort.byType')}</button></div>` : ''}</div>
                ${!cards.length ? `<span class="muted">${th('pile.emptyShort')}</span>`
                    : byType ? groupByType(cards).map(([t, list]) => `<h4>${t} <span class="muted">${list.length}</span></h4>${grid(list)}`).join('')
                    : grid(cards)}`;
    } else if (o?.type === 'commander') {
        html = `<h3>${th('commander.find')}</h3>
            ${o.cards.length ? `<div class="commander-picks">${o.cards.map(x => `<div class="commander-pick">
                <div class="card">${cardHtml(x.card, { large: true })}</div>
                <button class="primary" data-commander-pick="${x.card.cardId}" data-commander-seat="${p.seat}">${th('commander.toCommandZone')}</button></div>`).join('')}</div>`
                : `<div class="muted">${th('commander.noLegendsTable')}</div>`}`;
    } else if (o?.type === 'library') {
        actions = libraryActions;
        html = `<h3>${th('library.titleCount', { count: p.libraryCount })}</h3><div class="options">${actionButtons(actions)}</div>
                <div class="muted">${th('library.phoneHint')}</div>`;
    } else if (o?.type === 'player') {
        actions = [
            { id: 'life-5', label: t('action.lifeMinus5'), run: seat => act(seat, { kind: 'life', delta: -5 }) },
            { id: 'life+5', label: t('action.lifePlus5'), run: seat => act(seat, { kind: 'life', delta: 5 }) },
            ...playerActions,
        ];
        html = `<h3>${esc(p.name)}</h3><div class="options">${actionButtons(actions)}</div>
                <h3>${th('dice.heading')}</h3>${diceTrayHtml()}
                <div class="options"><button data-big-front class="${bigFront.has(p.seat) ? 'on' : ''}">${th('player.bigFront', { state: th(bigFront.has(p.seat) ? 'common.on' : 'common.off') })}</button></div>
                <h3>${th('commander.taxHeading')}</h3>${commanderTaxHtml(game, p.seat)}
                <h3>${th('commander.damageHeading')}</h3>${commanderDamageHtml(game, p)}`;
    }

    if (html == null) {
        if (o) overlays.delete(p.seat);
        box.hidden = true;
        setHtml(box, '');
        return;
    }
    overlayActions.set(p.seat, new Map(actions.map(a => [a.id, a])));
    box.hidden = false;
    // The card menu fills the player's field: card as tall as the field, Close with the buttons beside it.
    box.classList.toggle('card-menu', cardMenu);
    setHtml(box, cardMenu ? html : `<div class="overlay-inner">${html}</div><button class="overlay-close" data-close>${th('button.close')}</button>`);
}

// Activated abilities on a card's menu: tap one to use it (picking targets first, when it has any); greyed out with
// the reason when it can't be used now. Mana is paid automatically here (the phone lets the player pick).
function abilityButtonsHtml(c) {
    const list = (c.abilities ?? []).filter(a => !a.fromHand);
    if (!list.length) return '';
    return `<div class="muted small">${th('ability.heading')}</div><div class="options ability-buttons">${list.map(a => a.supported
        ? `<button class="primary" data-ability="${a.index}"${a.blocked ? ` disabled title="${esc(a.blocked)}"` : ''}>${esc(a.text)}</button>${a.blocked ? `<div class="small muted">${esc(a.blocked)}</div>` : ''}`
        : `<div class="small muted">${esc(a.text)} ${th('ability.byHand')}</div>`).join('')}</div>`;
}

// The targets / cards an ability needs, one block per choice; options with the same label are one button (tap again
// for the next copy). Like the phone's choose sheet.
function abilityChooseHtml(card, ab, o) {
    o.picks ??= ab.choices.map(() => []);
    const powerOf = (ch, picks) => picks.reduce((n, id) => n + (ch.options.find(x => x.id === id)?.power ?? 0), 0);
    const blocks = ab.choices.map((ch, i) => {
        if (!choiceShown(ch, o.picks)) return '';
        const picks = o.picks[i];
        const groups = new Map();
        const artOf = new Map(); // label -> the card's art (cards only)
        for (const opt of ch.options) {
            groups.set(opt.label, [...groups.get(opt.label) ?? [], opt.id]);
            if (opt.artUuid && !artOf.has(opt.label)) artOf.set(opt.label, opt.artUuid);
        }
        const help = ch.crewPower ? th('choice.crewPower', { n: ch.crewPower, power: powerOf(ch, picks) })
            : ch.min === ch.max ? th('choice.pickExactly', { n: ch.max }) : th('choice.pickUpTo', { n: ch.max });
        return `<h4>${esc(ch.prompt)} <small class="muted">${help}</small></h4><div class="options">${[...groups].map(([label, ids]) => {
            const n = picks.filter(id => ids.includes(id)).length;
            const caption = `${esc(label)}${ids.length > 1 ? ` ×${ids.length}` : ''}${n && (ids.length > 1 || ch.repeat) ? ` · ${n}` : ''}`;
            const artUuid = artOf.get(label);
            return artUuid
                ? `<button class="choice-card${n ? ' primary' : ''}" data-ab-choose="${i}" data-label="${esc(label)}"><img src="${cardArt.thumb(artUuid)}" alt="" draggable="false" loading="lazy"><span>${caption}</span></button>`
                : `<button class="${n ? 'primary' : ''}" data-ab-choose="${i}" data-label="${esc(label)}">${caption}</button>`;
        }).join('') || `<span class="muted">${th('choice.none')}</span>`}${ch.repeat && picks.length ? `<button class="small" data-ab-clear="${i}">${th('choice.clear')}</button>` : ''}</div>`;
    }).join('');
    const ready = ab.choices.every((ch, i) => !choiceShown(ch, o.picks) || o.picks[i].length >= Math.min(ch.min, ch.options.length) && (!ch.crewPower || powerOf(ch, o.picks[i]) >= ch.crewPower));
    // Text cut short ("…"): More shows the card itself to read it all.
    const more = ab.text.endsWith('…') ? ` <button class="small${o.showCard ? ' on' : ''}" data-ab-card>${th('ability.more')}</button>` : '';
    const big = o.showCard ? `<div class="card big-card ability-card" data-ab-card>${cardHtml(card, { sleeveUuid: sleeveOf(card.owner), large: true, stats: true })}</div>` : '';
    return `<h3>${th('choice.title', { card: esc(card.name ?? '') })}</h3><div class="muted">${esc(ab.text)}${more}</div>${big}${blocks}
        <div class="options"><button data-ab-back>${th('button.back')}</button><button class="primary" data-ab-go${ready ? '' : ' disabled'}>${th('choice.go')}</button></div>`;
}

function onAbilityChoose(seat, o, el) {
    const found = findCard(o.cardId);
    const ab = found?.card.abilities?.find(a => a.index === o.index);
    if (!ab) return closeOverlay(seat);
    if (el.dataset.abBack !== undefined) return openOverlay(seat, { type: 'card', cardId: o.cardId, zone: 'Battlefield' });
    if (el.dataset.abCard !== undefined) {
        o.showCard = !o.showCard;
        return render();
    }
    if (el.dataset.abGo !== undefined)
        return askAbilityX(ab, findCard(o.cardId)?.card?.name ?? '').then(xs => xs && act(seat, { kind: 'activate', cardId: o.cardId, ability: o.index, choices: o.picks.map((p, i) => choiceShown(ab.choices[i], o.picks) ? p : []), ...xs })
            .then(() => closeOverlay(seat)));
    if (el.dataset.abClear !== undefined) {
        o.picks[+el.dataset.abClear] = [];
        return render();
    }
    const i = +el.dataset.abChoose, ch = ab.choices[i];
    o.picks[i] = tapPick(ch, o.picks[i], ch.options.filter(x => x.label === el.dataset.label).map(x => x.id));
    render();
}

// ---- Counter panel: the counters on one card with − / +, adding any counter (pick a name or type one), and
// temporary boosts (+P/+T until end of turn, or while some card is on the battlefield).
// The panel is built once per card and then only its lists are redrawn, so typing a name isn't interrupted
// by other players' changes.

function renderCounterPanel(box, p, o) {
    const found = findCard(o.cardId);
    if (!found || found.zone !== 'Battlefield') {
        overlays.delete(p.seat);
        box.hidden = true;
        box.innerHTML = box.dataset.panel = '';
        box._html = null;
        return;
    }
    const c = found.card;
    box.hidden = false;
    box.classList.add('card-menu');
    o.draft ??= { power: 1, toughness: 1, source: null, picking: false };

    const key = `counters:${c.cardId}`;
    if (box.dataset.panel !== key) {
        box.dataset.panel = key;
        box._html = null;
        box.innerHTML = `<div class="counter-panel">
            <div class="card big-card cp-card"></div>
            <div class="overlay-side">
                <h3>${esc(c.name ?? t('card.faceDownLower'))}</h3>
                <div class="cp-stats"></div>
                <form class="cp-custom">
                    <input name="counter" placeholder="${th('counters.placeholder')}" maxlength="20" autocomplete="off" inputmode="none">
                    <button class="primary">${th('counters.add')}</button>
                </form>
                <div class="cp-current"></div>
                <div class="muted small">${th('counters.addHeading')}</div>
                <div class="options cp-presets"></div>
                <h3>${th('boost.heading')}</h3>
                <div class="cp-boost"></div>
                <button class="overlay-close" data-close>${th('button.done')}</button>
            </div>
            <div class="cp-kb" hidden></div>
            <div class="cp-sources" hidden></div>
        </div>`;
        const panel = box.querySelector('.counter-panel');
        const input = panel.querySelector('input');
        attachKeyboard(panel, panel.querySelector('.cp-kb'), { isTarget: el => el === input, symbols: ['+', '/'] });
        // The on-screen keyboard's Done adds the typed counter too.
        input.addEventListener('change', () => input.value.trim() && panel.querySelector('form').requestSubmit());
        panel.querySelector('form').onsubmit = e => {
            e.preventDefault();
            const name = counterName(input.value);
            if (!name) return;
            input.value = '';
            input.blur();
            changeCounter(p.seat, c.cardId, name, 1);
        };
    }

    setHtml(box.querySelector('.cp-card'), cardHtml(c, { sleeveUuid: sleeveOf(c.owner), large: true, stats: true }));
    setHtml(box.querySelector('.cp-stats'), statsHtml(c));

    setHtml(box.querySelector('.cp-current'), quickCountersHtml(c, `${p.seat}:`));

    const names = [...new Set([...recentCounters(), ...COUNTER_PRESETS])].filter(n => !(n in (c.counters ?? {})));
    setHtml(box.querySelector('.cp-presets'), names.map(n =>
        `<button data-counter="${esc(n)}" data-delta="1">${esc(n)}</button>`).join(''));

    const d = o.draft;
    const source = d.source != null ? findCard(d.source) : null;
    if (d.source != null && source?.zone !== 'Battlefield') d.source = null;
    const signed = n => n >= 0 ? `+${n}` : `${n}`;
    setHtml(box.querySelector('.cp-boost'), `
        ${(c.boosts ?? []).map((b, i) => `<div class="cmd-row"><span class="cmd-name">${esc(boostText(b))}</span>
            ${b.static ? '' : `<button data-boost-remove="${i}" title="${th('boost.endNow')}">✕</button>`}</div>`).join('')}
        <div class="boost-form">
            <span class="stepper" data-stepper="${p.seat}:bp" data-stepper-quiet>
                <button data-boost-step="power" data-step="-1">−</button><b>${signed(d.power)}</b><button data-boost-step="power" data-step="1">+</button></span>
            <b>/</b>
            <span class="stepper" data-stepper="${p.seat}:bt" data-stepper-quiet>
                <button data-boost-step="toughness" data-step="-1">−</button><b>${signed(d.toughness)}</b><button data-boost-step="toughness" data-step="1">+</button></span>
        </div>
        <div class="options">
            <button data-boost-source="eot" class="${d.source == null ? 'on' : ''}">${th('boost.untilEot')}</button>
            <button data-boost-source="pick" class="${d.source != null ? 'on' : ''}">${source ? th('boost.whileOut', { name: esc(source.card.name ?? t('card.faceDownLower')) }) : th('boost.whileAny')}</button>
            <button class="primary" data-boost-apply${d.power || d.toughness ? '' : ' disabled'}>${th('boost.apply', { pt: `${signed(d.power)}/${signed(d.toughness)}` })}</button>
        </div>`);

    const sources = box.querySelector('.cp-sources');
    sources.hidden = !d.picking;
    setHtml(sources, d.picking ? `<h3>${th('boost.whichCard')}</h3>
        <div class="muted small">${th('boost.endsWhen')}</div>
        ${pickCardsHtml(null, 'data-boost-pick')}
        <button class="overlay-close" data-boost-source="cancel">${th('button.cancel')}</button>` : '');
}

// ---- Token picker (tokenpicker.js) in the seat's overlay. Built once, like the counter panel, so searching isn't
// interrupted by other players' changes; it closes itself after making a token.

function renderTokenPanel(box, p) {
    box.hidden = false;
    box.classList.add('card-menu');
    if (box.dataset.panel === 'tokens') return;
    box.dataset.panel = 'tokens';
    box._html = null;
    box.innerHTML = '<div class="token-picker"></div>';
    openTokenPicker(box.firstChild, { seat: p.seat, keyboard: true, onClose: () => closeOverlay(p.seat) });
}

// Actions that are usually done several times in a row keep the card menu open.
const repeatable = /^(plus1|minus1|unplus1|unminus1|loyalty|charge|counter|life|poison|draw|mill)/;

function onPlayClick(e) {
    const seatEl = e.target.closest('.seat');
    if (!seatEl || !game) return;
    const seat = +seatEl.dataset.seat;
    if (e.target.classList.contains('overlay')) return closeOverlay(seat); // tapped outside the menu
    const el = e.target.closest('[data-ability],[data-ab-choose],[data-ab-clear],[data-ab-go],[data-ab-back],[data-ab-card],[data-tap-for],[data-tap-plain],[data-dead-out],[data-dead-not],[data-back-in],[data-life],[data-open],[data-action],[data-pick],[data-close],[data-cmd-dmg],[data-cmd-tax],[data-more],[data-more-card],[data-counter],[data-bulk],[data-bulk-more],[data-bulk-clear],[data-inspect],[data-nav],[data-sort],[data-attach-to],[data-boost-step],[data-boost-source],[data-boost-pick],[data-boost-apply],[data-boost-remove],[data-untap-mana],[data-big-front],[data-give],[data-select-card],' + DICE_TRAY_SELECTOR);
    if (!el) return;
    const o = overlays.get(seat);

    if (el.dataset.backIn !== undefined) return act(seat, { kind: 'lose', lost: false });
    if (el.dataset.deadOut !== undefined) return act(seat, { kind: 'lose' });
    if (el.dataset.deadNot !== undefined) {
        deadDismissed.set(seat, el.dataset.deadNot);
        return render();
    }
    if (o?.type === 'ability' && (el.dataset.abChoose !== undefined || el.dataset.abClear !== undefined || el.dataset.abGo !== undefined || el.dataset.abBack !== undefined || el.dataset.abCard !== undefined)) return onAbilityChoose(seat, o, el);
    if (el.dataset.ability !== undefined && o?.cardId != null) {
        const c = findCard(o.cardId)?.card;
        const ab = c?.abilities?.find(a => a.index === +el.dataset.ability);
        if (!ab || ab.blocked) return;
        if (!ab.choices.length) return askAbilityX(ab, c.name).then(xs => xs && act(seat, { kind: 'activate', cardId: c.cardId, ability: ab.index, choices: [], ...xs }).then(() => closeOverlay(seat)));
        return openOverlay(seat, { type: 'ability', cardId: c.cardId, index: ab.index });
    }
    if (el.dataset.tapFor) return act(seat, { kind: 'tap', cardId: o.cardId, tapped: true, mana: el.dataset.tapFor }).then(() => closeOverlay(seat));
    if (el.dataset.tapPlain !== undefined) return act(seat, { kind: 'tap', cardId: o.cardId, tapped: true }).then(() => closeOverlay(seat));

    if (el.dataset.give !== undefined && o?.type === 'give') {
        const label = t('batch.gaveControl', { name: seatName(snap, o.toSeat) });
        closeOverlay(seat);
        return act(seat, o.actions.length === 1 ? o.actions[0] : { kind: 'batch', label, actions: o.actions });
    }
    // Card menu: start a selection with this card (or add it / take it out); then tap more cards to add them.
    if (el.dataset.selectCard !== undefined && o?.cardId != null) {
        const next = new Set(selectedIn(seat));
        if (!next.delete(o.cardId)) next.add(o.cardId);
        overlays.delete(seat);
        return setSelection(seat, next);
    }
    if (el.dataset.bulkClear !== undefined) return setSelection(seat, new Set());
    if (el.dataset.bulkMore !== undefined) return openOverlay(seat, { type: 'bulk' });
    if (el.dataset.bulk) {
        const a = bulkActionMaps.get(seat)?.get(el.dataset.bulk);
        if (!a) return;
        a.run(seat).then(() => { if (overlays.get(seat)?.type === 'bulk' && !repeatable.test(a.id)) closeOverlay(seat); });
        return;
    }

    if (el.dataset.untapMana !== undefined) {
        const p = game.players.find(p => p.seat === seat);
        const tapped = p.battlefield.filter(c => c.docked && c.tapped);
        if (tapped.length) act(seat, { kind: 'batch', label: t('batch.untapped'), actions: tapped.map(c => ({ kind: 'tap', cardId: c.cardId, tapped: false })) });
        return;
    }
    if (el.dataset.inspect) return openOverlay(seat, { type: 'inspect', cardId: +el.dataset.inspect });
    if (el.dataset.moreCard !== undefined) return openOverlay(seat, { type: 'card', cardId: o.cardId, zone: 'Battlefield' });
    if (el.dataset.nav) {
        const found = findCard(o.cardId);
        if (!found) return;
        const list = pileOrder(found.player, o.zone);
        const next = list[list.findIndex(c => c.cardId === o.cardId) + +el.dataset.nav];
        if (next) openOverlay(seat, { ...o, cardId: next.cardId });
        return;
    }
    if (el.dataset.sort) {
        zoneSort.set(seat, el.dataset.sort);
        return render();
    }
    if (el.dataset.bigFront !== undefined) {
        if (!bigFront.delete(seat)) bigFront.add(seat);
        localStorage.setItem('bigFrontSeats', JSON.stringify([...bigFront]));
        return render();
    }
    if (el.dataset.attachTo) return act(seat, { kind: 'attach', cardId: o.cardId, targetCardId: +el.dataset.attachTo }).then(() => closeOverlay(seat));

    if (o?.type === 'counters') {
        const d = o.draft;
        if (el.dataset.boostStep) {
            d[el.dataset.boostStep] = Math.max(-20, Math.min(20, d[el.dataset.boostStep] + +el.dataset.step));
            return render();
        }
        if (el.dataset.boostSource) {
            if (el.dataset.boostSource === 'eot') d.source = null;
            d.picking = el.dataset.boostSource === 'pick';
            return render();
        }
        if (el.dataset.boostPick) {
            d.source = +el.dataset.boostPick;
            d.picking = false;
            return render();
        }
        if (el.dataset.boostApply !== undefined)
            return act(seat, { kind: 'boost', cardId: o.cardId, power: d.power, toughness: d.toughness, sourceCardId: d.source });
        if (el.dataset.boostRemove) return act(seat, { kind: 'removeBoost', cardId: o.cardId, index: +el.dataset.boostRemove });
    }

    if (el.dataset.more !== undefined) return openOverlay(seat, { ...o, movesOnly: false });
    if (el.dataset.cmdDmg) return commanderDamage(seat, seat, el);
    if (el.dataset.cmdTax) return commanderTax(seat, el);
    if (el.dataset.life) return act(seat, { kind: 'life', delta: +el.dataset.life });
    if (el.dataset.open) {
        const what = el.dataset.open;
        return openOverlay(seat, ['library', 'player', 'tokens', 'inspect'].includes(what) ? { type: what } : { type: 'zone', zone: what });
    }
    if (el.dataset.pick) return openOverlay(seat, { type: 'card', cardId: +el.dataset.pick, zone: o.zone });
    if (el.dataset.counter) return changeCounter(seat, o.cardId, el.dataset.counter, +el.dataset.delta);
    if (el.dataset.action) {
        const a = overlayActions.get(seat)?.get(el.dataset.action);
        if (!a) return;
        if (a.ui) return openOverlay(seat, { type: a.ui, cardId: a.cardId });
        a.run(seat).then(() => { if (!repeatable.test(a.id)) closeOverlay(seat); });
        return;
    }
    if (el.matches(DICE_TRAY_SELECTOR)) {
        const roll = diceTrayClick(el);
        // The menu closes, so the dice land on the table and not on top of it.
        return roll && act(seat, { kind: 'roll', ...roll }).then(() => closeOverlay(seat));
    }
    if (el.dataset.close !== undefined) closeOverlay(seat);
}

for (const row of [$('top'), $('bottom')]) {
    row.addEventListener('pointerdown', noteDiceSpot);
    row.addEventListener('pointerdown', onCardPointerDown);
    row.addEventListener('click', onPlayClick);
}
installSteppers();

// ---- Head of the table while playing: turn, undo/redo ----
// The log is on the phones.

function renderGameHead() {
    const playing = snap.phase === 'Playing' && game;
    $('game-head').hidden = !playing;
    if (!playing) return;
    $('turn').textContent = t('game.turnLine', { turn: game.turn, name: seatName(snap, game.activeSeat) });
    // The table moves the phase on for whoever's turn it is.
    setHtml($('phases'), phaseStrip(game, true));
    $('undo').disabled = !game.canUndo;
    $('redo').disabled = !game.canRedo;
}

// ---- Card shown to everyone ----

function renderReveal() {
    const r = snap.phase === 'Playing' ? game?.reveal : null;
    const box = $('reveal');
    box.hidden = !r;
    if (!r) {
        box.innerHTML = '';
        box.dataset.key = '';
        return;
    }
    const key = JSON.stringify(r);
    if (box.dataset.key === key) return; // don't reload the big image on unrelated changes
    box.dataset.key = key;
    // It goes away on its own, so it never sits over the game for long (the phones keep it until the next one).
    clearTimeout(revealTimer);
    revealTimer = setTimeout(() => game?.reveal && JSON.stringify(game.reveal) === key && closeReveal(), 12000);
    const one = cls => `<figure class="${cls}">
        <div class="card">${cardHtml(r.card, { large: true })}</div>
        <figcaption>${th('reveal.caption', { name: esc(seatName(snap, r.seat)), card: `<b>${esc(r.card.name)}</b>` })}</figcaption></figure>`;
    box.innerHTML = one('far') + one('near');
}

let revealTimer = null;
$('reveal').onclick = () => closeReveal();

// ---- Start of the game: draw the opening hand, find the commander (Commander), as buttons in the player's area
// until done. Same as the phone's buttons. ----

function renderStart(el, p) {
    const buttons = [];
    if (game.turn === 1 && p.handCount === 0 && p.libraryCount > 0)
        buttons.push(`<button class="primary" data-start-hand="${p.seat}">${th('hand.openingHand')}</button>`);
    if (snap.config.format === 'Commander' && game.turn === 1 && p.command.length === 0
        && !p.battlefield.some(c => c.commander))
        buttons.push(`<button class="primary" data-start-commander="${p.seat}">${th('commander.find')}</button>`);
    let box = el.querySelector('.seat-start');
    if (!buttons.length) { box?.remove(); return; }
    if (!box) {
        box = document.createElement('div');
        box.className = 'seat-start';
        el.querySelector('.play').append(box);
    }
    setHtml(box, buttons.join(''));
}

// The start of the active player's turn not done yet (untap, draw): big pulsing buttons in their area, so it isn't
// missed. The same reminders are on their phone.
function renderReminders(el, p) {
    const rs = p.reminders ?? [];
    let box = el.querySelector('.seat-reminder');
    if (!rs.length) { box?.remove(); return; }
    if (!box) {
        box = document.createElement('div');
        box.className = 'seat-reminder';
        el.querySelector('.play').append(box);
    }
    setHtml(box, rs.map(r => `<button class="primary reminder" data-reminder="${r}" data-reminder-seat="${p.seat}">${th(`reminder.${r}`)}</button>`).join(''));
}

document.addEventListener('click', e => {
    const b = e.target.closest('[data-reminder]');
    if (!b) return;
    e.stopPropagation();
    act(+b.dataset.reminderSeat, { kind: b.dataset.reminder === 'untap' ? 'untapAll' : 'draw' });
}, true);

// Out of the game: a strip with the name and "Back in". Looking dead (no life, poison, commander damage): ask in
// their area whether they're out; "Not yet" hides it until the reason changes.
const deadDismissed = new Map(); // SeatIndex -> reason dismissed

function renderDead(el, p) {
    const reason = looksDead(p);
    let box = el.querySelector('.seat-dead');
    const html = p.lost
        ? `<div class="name">${esc(p.name)}</div><div class="muted">${th('dead.out')}</div><button data-back-in>${th('dead.backIn')}</button>`
        : reason && deadDismissed.get(p.seat) !== reason
            ? `<div>${th('dead.ask', { name: esc(p.name), reason: esc(reason) })}</div>
               <div class="options"><button class="danger" data-dead-out>${th('dead.goOutTable')}</button><button data-dead-not="${esc(reason)}">${th('dead.notYet')}</button></div>`
            : null;
    if (!html) { box?.remove(); return; }
    if (!box) {
        box = document.createElement('div');
        el.querySelector('.play').append(box);
    }
    box.className = `seat-dead${p.lost ? ' out' : ''}`;
    setHtml(box, html);
}

// The commander picker: legendary creatures in that player's sideboard and library, tap one to put it in the
// command zone. Only legends are listed: the table is seen by everyone.
async function openCommanderPicker(seat) {
    const cards = await getJson(`/api/V1/game/seat/${seat}/commanders`);
    openOverlay(seat, { type: 'commander', cards });
}

document.addEventListener('click', e => {
    const b = e.target.closest('[data-start-hand],[data-start-commander],[data-commander-pick]');
    if (!b) return;
    e.stopPropagation();
    if (b.dataset.startHand) return act(+b.dataset.startHand, { kind: 'mulligan', count: 7 });
    if (b.dataset.startCommander) return openCommanderPicker(+b.dataset.startCommander);
    const seat = +b.dataset.commanderSeat;
    act(seat, { kind: 'move', cardId: +b.dataset.commanderPick, to: 'Command' }).then(() => closeOverlay(seat));
}, true);

// ---- A choice this player makes for someone else's card ("each player sacrifices a creature"), in their area.
// Also asked on their phone; either one answers it. ----

function renderPrompt(el, p) {
    const prompts = (game.prompts ?? []).filter(x => x.seat === p.seat);
    let box = el.querySelector('.seat-prompt');
    if (!prompts.length) { box?.remove(); return; }
    if (!box) {
        box = document.createElement('div');
        box.className = 'seat-prompt';
        el.querySelector('.play').append(box);
    }
    setHtml(box, prompts.map(x => `<div class="prompt-one"><b>${esc(x.card)}:</b> ${esc(x.text)}
        ${x.choices.map(ch => `<div class="prompt-options">${ch.options.length
            ? ch.options.map(o => `<button class="primary" data-prompt="${x.pendingId}" data-prompt-seat="${x.seat}" data-pick="${o.id}">${esc(o.label)}</button>`).join('')
            : `<span class="muted">${th('choice.none')}</span> <button data-prompt="${x.pendingId}" data-prompt-seat="${x.seat}" data-pick="">${th('button.done')}</button>`}</div>`).join('')}</div>`).join(''));
}

document.addEventListener('click', e => {
    const b = e.target.closest('[data-prompt]');
    if (!b) return;
    e.stopPropagation();
    const pick = b.dataset.pick;
    act(+b.dataset.promptSeat, pick === '' ? { kind: 'resolve', pendingId: +b.dataset.prompt, skip: true }
        : { kind: 'resolve', pendingId: +b.dataset.prompt, choices: [[+pick]] });
}, true);

// ---- Cards just played: small at the side of the table, one copy facing each side, until the active player does
// something else. Tap to see them large (only here; tap again to close). ----

let playedZoom = null; // Seq of the played cards shown large

function renderPlayed() {
    const pl = snap.phase === 'Playing' ? game?.played : null;
    const box = $('played'), zoom = $('played-zoom');
    if (!pl) {
        box.hidden = zoom.hidden = true;
        box.dataset.key = zoom.dataset.key = '';
        playedZoom = null;
        return;
    }
    const caption = th(`played.${pl.kind}`, { name: esc(seatName(snap, pl.seat)), cards: pl.cards.map(c => `<b>${esc(c.name)}</b>`).join(t('list.comma')) });
    const key = JSON.stringify(pl);
    box.hidden = false;
    if (box.dataset.key !== key) {
        box.dataset.key = key;
        const one = cls => `<figure class="${cls}"><div class="played-cards">${pl.cards.map(c => `<div class="card">${cardHtml(c)}</div>`).join('')}</div>
            <figcaption>${caption}</figcaption></figure>`;
        box.innerHTML = one('far') + one('near');
    }
    zoom.hidden = playedZoom !== pl.seq;
    if (!zoom.hidden && zoom.dataset.key !== key) {
        zoom.dataset.key = key;
        const one = cls => `<figure class="${cls}"><div class="played-cards">${pl.cards.map(c => `<div class="card">${cardHtml(c, { large: true })}</div>`).join('')}</div>
            <figcaption>${caption}</figcaption></figure>`;
        zoom.innerHTML = one('far') + one('near');
    }
}

$('played').onclick = () => { playedZoom = game?.played?.seq ?? null; renderPlayed(); };
$('played-zoom').onclick = () => { playedZoom = null; renderPlayed(); };

// ---- Combat: who attacks whom, who blocks, what dies and what players take, and the button to deal it. At the
// left edge, facing both ways like the played cards. ----

// ---- The stack: spells waiting to resolve, top first. Facing both sides like the combat box. Its caster resolves it
// on their phone, a few seconds after it went on top unless someone wants to respond: everyone plays at this table,
// so each other player has a button here to say so (✋), and to let it resolve again once they've responded. ----

let stackSeen = null, stackDeadline = 0, stackTimer = 0;

function renderStack() {
    const st = snap.phase === 'Playing' ? game?.stack ?? [] : [];
    const box = $('stack');
    box.hidden = !st.length;
    clearTimeout(stackTimer);
    if (!st.length) return;
    // The grace time left, counted down here from when this snapshot came (the server sends no tick).
    if (game.stack !== stackSeen) { stackSeen = game.stack; stackDeadline = Date.now() + (st[0].waitMs ?? 0); }
    const left = Math.max(0, stackDeadline - Date.now()), secs = Math.ceil(left / 1000);
    if (left > 0) stackTimer = setTimeout(renderStack, Math.min(1000, left % 1000 || 1000));
    const names = seats => seats.map(x => esc(playerName(x))).join(t('list.comma'));
    const status = s => s.responding.length ? `<div class="small gold">${th('stack.respondingNames', { names: names(s.responding) })}</div>`
        : s.waiting.length && left > 0 ? `<div class="small">${th('stack.respondWindow', { s: secs })}</div>`
        : `<div class="small">${th(s.waiting.length ? 'stack.noResponse' : 'stack.allPassed')}</div>`;
    // One button per other player: ✋ to respond; once responding, ✓ to let it resolve.
    const buttons = s => {
        const seats = [...s.waiting, ...s.passed, ...s.responding].sort((a, b) => a - b);
        return `<div class="stack-players">${seats.map(x => s.responding.includes(x)
            ? `<button class="small primary" data-stack-seat="${x}" data-stack-pass="${s.pendingId}">${th('stack.tableAllow', { name: esc(playerName(x)) })}</button>`
            : `<button class="small" data-stack-seat="${x}" data-stack-respond="${s.pendingId}">${th('stack.tableRespond', { name: esc(playerName(x)) })}</button>`).join('')}</div>
            <div class="muted small">${th('stack.tableHelp')}</div>`;
    };
    const one = cls => `<div class="stack-one ${cls}"><b>📚 ${th('stack.heading', { n: st.length })}</b>
        ${st.map(s => `<div class="stack-item${s.top ? ' top' : ''}">
            ${s.card ? `<div class="card">${cardHtml(s.card, { sleeveUuid: sleeveOf(s.card.owner) })}</div>` : ''}
            <div><b>${esc(s.name)}</b> <span class="muted">${th(s.ability ? 'stack.abilityBy' : 'stack.by', { name: esc(playerName(s.seat)) })}</span>${s.ability ? `<div class="small">${esc(s.text)}</div>` : ''}
            ${s.top ? status(s) + buttons(s) : ''}</div></div>`).join('')}</div>`;
    setHtml(box, one('far') + one('near'));
}

$('stack').onclick = e => {
    const el = e.target.closest('[data-stack-seat]');
    if (!el) return;
    const url = `/api/V1/game/seat/${el.dataset.stackSeat}/pass`;
    if (el.dataset.stackRespond) postJson(url, { pendingId: +el.dataset.stackRespond, passed: false, respond: true });
    else if (el.dataset.stackPass) postJson(url, { pendingId: +el.dataset.stackPass, passed: true });
};

/** The same line several times (twelve Plant tokens → Bob): once, with ×12. */
function groupedLines(lines) {
    const counts = new Map();
    for (const l of lines) counts.set(l, (counts.get(l) ?? 0) + 1);
    return [...counts].map(([l, n]) => n > 1 ? `${l} <span class="badge">×${n}</span>` : l);
}

function renderCombat() {
    const cb = snap.phase === 'Playing' ? game?.combat : null;
    const box = $('combat');
    box.hidden = !cb;
    if (!cb) return;
    const name = id => esc(findCard(id)?.card.name ?? '?');
    const target = a => a.walker ? name(a.walker) : a.target ? esc(playerName(a.target)) : '?';
    const lines = groupedLines(cb.attacks.map(a => a.blockers.length
        ? th('combat.blockedBy', { name: name(a.attacker), blockers: a.blockers.map(name).join(t('list.comma')) })
            // Ruxa: the attacking player picks where its damage goes.
            + (a.canUnblock ? `<button class="small" data-unblock="${a.attacker}" data-as="${!a.asUnblocked}">${th(a.asUnblocked ? 'combat.ruxaToPlayer' : 'combat.ruxaToBlockers', { name: name(a.attacker), target: target(a) })}</button>` : '')
        : a.walkerGone ? th('combat.walkerGone', { name: name(a.attacker) })
        : th('combat.unblocked', { name: name(a.attacker), target: target(a) })));
    const loyalty = id => findCard(id)?.card.counters?.loyalty ?? 0;
    const results = [
        ...Object.entries(cb.playerDamage).map(([s, n]) => th('combat.toPlayer', { player: esc(playerName(+s)), n })),
        ...Object.entries(cb.playerPoison ?? {}).map(([s, n]) => th('combat.toPlayerPoison', { player: esc(playerName(+s)), n })),
        ...Object.entries(cb.walkerDamage ?? {}).map(([id, n]) => th('combat.toWalker', { name: name(+id), n, left: Math.max(0, loyalty(+id) - n) })),
        ...Object.entries(cb.lifeGain).map(([s, n]) => th('combat.gain', { player: esc(playerName(+s)), n })),
        ...(cb.dies.length ? [`💀 ${cb.dies.map(name).join(t('list.comma'))}`] : []),
    ];
    // Who attacks whom and who blocks, the results and the button; "Less" (remembered on this table) shrinks it to the
    // results and the button, as it sits over the battlefields. Also on the phones.
    const one = cls => `<div class="combat-one ${cls}${combatOpen ? ' open' : ''}"><b data-combat-toggle>⚔ ${th('combat.heading')} <span class="muted small">${th(combatOpen ? 'combat.less' : 'combat.more')}</span></b>
        ${combatOpen ? lines.map(l => `<div class="small">${l}</div>`).join('') : ''}
        ${results.length ? `<div class="combat-results">${results.map(r => `<div>${r}</div>`).join('')}</div>` : ''}
        ${(cb.problems ?? []).map(p => `<div class="combat-problem">⚠ ${esc(p)}</div>`).join('')}
        ${combatOpen ? `<div class="muted small">${th('combat.stackHelp')}</div>` : ''}
        <button class="primary" data-combat-deal${cb.problems?.length ? ' disabled' : ''}>${th('combat.deal')}</button></div>`;
    setHtml(box, one('far') + one('near'));
}

let combatOpen = localStorage.getItem('combatDetails') !== 'off';

$('combat').addEventListener('click', e => {
    if (e.target.closest('[data-combat-toggle]')) {
        combatOpen = !combatOpen;
        localStorage.setItem('combatDetails', combatOpen ? 'on' : 'off');
        return renderCombat();
    }
    if (e.target.closest('[data-combat-deal]')) act(game.activeSeat, { kind: 'combatDamage' });
    const u = e.target.closest('[data-unblock]');
    if (u) act(game.activeSeat, { kind: 'unblockedDamage', cardId: +u.dataset.unblock, asUnblocked: u.dataset.as === 'true' });
});

// ---- A phone pointing out cards (its mana bar): they glow for a few seconds ----

let highlightSeen = 0, highlightTimer = null;

function renderHighlight() {
    const h = snap.phase === 'Playing' ? game?.highlight : null;
    if (!h || h.seq === highlightSeen) return;
    highlightSeen = h.seq;
    const ids = new Set(h.cardIds.map(String));
    document.querySelectorAll('.glow').forEach(el => el.classList.remove('glow'));
    for (const el of document.querySelectorAll('[data-card]')) if (ids.has(el.dataset.card)) el.classList.add('glow');
    for (const el of document.querySelectorAll('.mgroup[data-ids]')) if (el.dataset.ids.split(' ').some(id => ids.has(id))) el.classList.add('glow');
    clearTimeout(highlightTimer);
    highlightTimer = setTimeout(() => document.querySelectorAll('.glow').forEach(el => el.classList.remove('glow')), 4000);
}

$('next-turn').onclick = () => act(game.activeSeat, { kind: 'nextTurn' });
$('phases').onclick = e => {
    const b = e.target.closest('[data-phase]');
    if (b) goToPhase(game, b.dataset.phase);
};
$('undo').onclick = () => undo();
$('redo').onclick = () => redo();

// ---- Start: spin the highlight around the joined seats, slowing down, landing on chosenSeat ----

async function animateChoosing() {
    animating = true;
    const order = snap.seats.filter(s => s.joined).map(s => s.seatIndex);
    const end = order.indexOf(snap.chosenSeat);
    let steps = 20;
    while (steps % order.length !== end) steps++;

    for (let i = 0; i <= steps; i++) {
        document.querySelectorAll('.seat').forEach(el =>
            el.classList.toggle('highlight', +el.dataset.seat === order[i % order.length]));
        await new Promise(r => setTimeout(r, 40 + 300 * (i / steps) ** 2));
    }
    animating = false;
}

// ---- Center: status, start, who-starts prompt ----

function renderCenter() {
    const joined = snap.seats.filter(s => s.joined);
    const waitingOn = joined.filter(s => !s.ready);
    const start = $('start');
    start.hidden = snap.phase !== 'Lobby';
    start.disabled = joined.length === 0 || waitingOn.length > 0;

    const status = {
        Lobby: joined.length === 0 ? t('table.status.empty')
            : waitingOn.length ? t('table.status.waitingOn', { names: waitingOn.map(s => s.name).join(t('list.comma')) })
            : t('table.status.allReady'),
        Choosing: t('status.choosing'),
        WhoStarts: snap.settingUp ? t('status.settingUp') : t('table.status.whoStarts', { name: seatName(snap, snap.chosenSeat) }),
        Playing: game ? '' : t('status.settingUp'),
    }[snap.phase];
    $('status').textContent = status;

    // The chosen player can answer here (at the head of the table) or on their phone.
    const prompt = $('prompt');
    prompt.hidden = snap.phase !== 'WhoStarts' || snap.settingUp;
    if (!prompt.hidden) {
        $('prompt-title').textContent = t('table.promptTitle', { name: seatName(snap, snap.chosenSeat) });
        $('prompt-options').innerHTML = joined.map(s =>
            `<button data-seat="${s.seatIndex}">${esc(s.name)}</button>`).join('');
    }

    $('new-game').hidden = snap.phase !== 'Playing';
    // Everyone is connected once the game starts; give the head of the table back to the game.
    $('wifi').hidden = snap.phase !== 'Lobby';
}

// Kick: same as the player leaving from their phone (lobby only).
for (const row of [$('top'), $('bottom')]) row.onclick = e => {
    const seat = e.target.dataset?.kick;
    if (seat && confirm(t('table.kickConfirm', { name: seatName(snap, +seat) }))) postJson(`/api/V1/seat/${seat}/leave`);

    const build = e.target.dataset?.build;
    if (build) {
        const seatIndex = +e.target.closest('.seat').dataset.seat;
        const deckUuid = build === 'edit' ? snap.seats.find(s => s.seatIndex === seatIndex)?.deckUuid : null;
        openBuilder(seatIndex, deckUuid);
    }
};

$('start').onclick =() => postJson('/api/V1/lobby/start');
$('new-game').onclick = () => confirm(t('table.endConfirm')) && postJson('/api/V1/lobby/new-game');
$('prompt-options').onclick = e => {
    const seat = e.target.dataset?.seat;
    if (seat) postJson('/api/V1/lobby/who-starts', { seatIndex: +seat });
};

// ---- Game clock ----

setInterval(() => {
    if (snap?.phase !== 'Playing' || !snap.endsAt) return;
    const left = Math.max(0, Math.round((new Date(snap.endsAt) - Date.now()) / 1000));
    const mm = Math.floor(left / 60), ss = String(left % 60).padStart(2, '0');
    $('status').textContent = left ? t('clock.left', { mm, ss }) : t('clock.timeUp');
}, 1000);

// ---- Wiring ----

function render() {
    if (!snap) return;
    renderConfig();
    renderTabs();
    followTurn();
    renderSeats();
    renderCenter();
    renderGameHead();
    renderReveal();
    renderPlayed();
    renderHighlight();
    renderStack();
    renderCombat();
    $('library-open').hidden = snap.phase !== 'Lobby';
    $('info-url').hidden = snap.phase !== 'Lobby';
    $('info-url').textContent = t('info.url', { url: `${info.phoneBaseUrl}/info` });
    $('tablet-url').hidden = snap.phase !== 'Lobby' || viewer;
    $('tablet-url').textContent = t('tablet.url', { url: `${info.phoneBaseUrl}/tablet/1` });
    if (library.open) renderLibrary(); // "in use by" follows seats picking things
}

// ---- Game stats: everyone's numbers and the awards (Game/GameStats.cs). Opens by itself once one player is left. ----

const stats = { open: false, data: null, shownOver: false, loading: false };

// With no game going, just the table's records (/api/V1/records).
async function loadStats() {
    if (stats.loading) return;
    stats.loading = true;
    try {
        stats.data = game ? await fetch('/api/V1/game/stats').then(r => r.ok ? r.json() : null) : null;
        if (!stats.data) stats.data = { records: await getJson('/api/V1/records'), players: [], awards: [], recordsOnly: true };
    }
    catch { stats.data = null; }
    finally { stats.loading = false; }
    renderStats();
}

function renderStats() {
    const d = stats.data;
    $('stats').hidden = !stats.open || !d;
    if ($('stats').hidden) return;
    $('stats-inner').classList.toggle('records-only', !!d.recordsOnly);
    setHtml($('stats-records'), recordsHtml(d.records));
    if (d.recordsOnly) {
        $('stats-title').textContent = t('records.title');
        $('stats-turn').textContent = '';
        return;
    }
    $('stats-title').textContent = t(d.over ? 'stats.overTitle' : 'stats.title');
    $('stats-turn').textContent = t('stats.turnLine', { turn: d.turn });
    setHtml($('stats-awards'), awardsHtml(d));
    setHtml($('stats-table'), statsGridHtml(d));
}

// Follows the game: opens once when it is over, and keeps the numbers current while open.
function followStats() {
    if (!game) {
        if (!stats.data?.recordsOnly) { stats.open = false; stats.data = null; }
        stats.shownOver = false;
        renderStats();
        return;
    }
    const over = game.players.length > 1 && game.players.filter(p => !p.lost).length <= 1;
    if (over && !stats.shownOver) { stats.shownOver = true; stats.open = true; }
    if (!over) stats.shownOver = false; // undone: open again when it's over again
    if (stats.open) loadStats();
}

$('stats-open').onclick = () => { stats.open = true; loadStats(); };
$('stats-close').onclick = () => { stats.open = false; renderStats(); };
$('records-open').onclick = () => { stats.open = true; stats.data = null; loadStats(); };

// ---- Records broken: a table record (TableRecords.cs) beaten in this game gets a little celebration, facing both
// sides of the table, each time someone new takes it. Ones already beaten when the table (re)loads aren't shown. ----

const recordsSeen = { keys: null, queue: [], showing: false };

function followRecords() {
    const breaks = game?.records ?? [];
    if (!game) { recordsSeen.keys = null; recordsSeen.queue = []; return; }
    const keyOf = b => `${b.key}:${b.seats.join(',')}`;
    if (!recordsSeen.keys) { recordsSeen.keys = new Set(breaks.map(keyOf)); return; }
    for (const b of breaks) {
        if (recordsSeen.keys.has(keyOf(b))) continue;
        recordsSeen.keys.add(keyOf(b));
        recordsSeen.queue.push(b);
    }
    showNextRecord();
}

function showNextRecord() {
    if (recordsSeen.showing || !recordsSeen.queue.length) return;
    const b = recordsSeen.queue.shift();
    recordsSeen.showing = true;
    const names = esc(b.seats.map(s => seatName(snap, s)).join(t('list.comma')));
    const one = cls => `<figure class="${cls}"><div class="rb-burst">${AWARD_ICONS[b.key] ?? '🏅'}</div>
        <div class="rb-title">${th('records.broken')}</div>
        <div class="rb-text">${th('records.brokenText', { name: names, label: esc(b.label), value: b.value })}</div>
        <div class="muted small">${th('records.brokenWas', { value: b.previous, name: esc(b.previousName) })}</div></figure>`;
    const box = $('record-break');
    box.innerHTML = one('far') + one('near');
    box.hidden = false;
    const done = () => {
        if (box.hidden) return;
        box.hidden = true;
        recordsSeen.showing = false;
        showNextRecord();
    };
    box.onclick = done;
    box.getAnimations({ subtree: true }).forEach(a => a.cancel());
    box.classList.remove('play');
    void box.offsetWidth; // restart the CSS animation
    box.classList.add('play');
    setTimeout(done, 4200);
}

// ---- Library: saved decks, backgrounds and sleeves ----

const library = { open: false, decks: [], playFields: [], sleeves: [] };

async function loadLibrary() {
    [library.decks, library.playFields, library.sleeves] = await Promise.all([
        getJson('/api/V1/decks'), getJson('/api/V1/playfields'), getJson('/api/V1/sleeves')]);
    renderLibrary();
}

// Who has this deck/image picked (they can't be deleted while in use).
const usedBy = uuid => snap?.seats.find(s => s.joined && [s.deckUuid, s.playFieldArtUuid, s.sleeveUuid].includes(uuid))?.name;

function renderLibrary() {
    $('library').hidden = !library.open;
    if (!library.open) return;
    const del = (kind, id, label) => {
        const who = usedBy(id);
        return who ? `<span class="muted small">${esc(who)}</span>`
            : `<button class="danger" data-del="${kind}" data-id="${id}" data-label="${esc(label)}">${th('button.delete')}</button>`;
    };
    $('lib-deck-count').textContent = `(${library.decks.length})`;
    $('lib-decks').innerHTML = library.decks.map(d => `<li><span>${esc(d.name)} <span class="muted">${th('library.deckCards', { count: d.cardCount })}</span></span>
        ${del('decks', d.deckUuid, d.name)}</li>`).join('') || `<li class="muted">${th('library.noDecks')}</li>`;
    const images = (ids, kind, url, label) => ids.map(id => `<figure><img src="${url(id)}" alt="">${del(kind, id, label)}</figure>`).join('')
        || `<span class="muted">${th('library.noneYet')}</span>`;
    $('lib-playfield-count').textContent = `(${library.playFields.length})`;
    $('lib-playfields').innerHTML = images(library.playFields, 'playfields', art.playField, t('library.thisBackground'));
    $('lib-sleeve-count').textContent = `(${library.sleeves.length})`;
    $('lib-sleeves').innerHTML = images(library.sleeves, 'sleeves', art.sleeve, t('library.theseSleeves'));
}

$('library-open').onclick = () => {
    library.open = true;
    renderLibrary();
    loadLibrary();
};
$('library-close').onclick = () => {
    library.open = false;
    renderLibrary();
};

$('library').onclick = async e => {
    const b = e.target.closest('[data-del]');
    if (!b || !confirm(t('library.deleteConfirm', { what: b.dataset.label }))) return;
    await deleteJson(`/api/V1/${b.dataset.del}/${b.dataset.id}`).catch(() => {});
    loadLibrary();
};

for (const [input, url] of [['lib-deck-file', '/api/V1/decks'], ['lib-playfield-file', '/api/V1/playfields'], ['lib-sleeve-file', '/api/V1/sleeves']]) {
    $(input).onchange = async e => {
        const files = [...e.target.files];
        e.target.value = '';
        if (!files.length) return;
        await uploadMany(url, files, (f, i, n) => $('library-status').textContent = t('upload.progressMany', { i: i + 1, n, file: f.name }));
        $('library-status').textContent = '';
        loadLibrary();
    };
}

$('lib-deck-paste').onclick = async () => {
    if (await pasteDeck($('library-inner'))) loadLibrary();
};

// ---- Wi-Fi network phones join (QR at the head of the table) ----

const wifiForm = $('wifi-form');

function showNetwork(net) {
    const set = !!net.ssid;
    $('wifi-show').hidden = !set;
    wifiForm.hidden = set;
    $('wifi-cancel').hidden = !set;
    if (!set) return;
    $('wifi-qr').src = `/api/V1/qr/wifi?t=${Date.now()}`; // bust cache after edits
    $('wifi-ssid').textContent = net.ssid;
    $('wifi-password').textContent = net.password ? t('wifi.password', { password: net.password }) : t('wifi.open');
    wifiForm.elements.ssid.value = net.ssid;
    wifiForm.elements.password.value = net.password ?? '';
}

$('wifi-edit').onclick = () => { $('wifi-show').hidden = true; wifiForm.hidden = false; };
$('wifi-cancel').onclick = () => getJson('/api/V1/network').then(showNetwork);
wifiForm.onsubmit = e => {
    e.preventDefault();
    postJson('/api/V1/network', {
        ssid: wifiForm.elements.ssid.value,
        password: wifiForm.elements.password.value,
    }).then(showNetwork);
};

getJson('/api/V1/network').then(showNetwork);
getJson('/api/V1/table-info').then(i => {
    info = i;
    render();
});

watchGame(null, g => {
    game = g;
    if (!g) selections.clear(); // card ids start again from 1 in the next game
    if (!animating) render();
    followStats();
    followRecords();
    followRolls();
});

// ---- Dice: each new roll is thrown in from the roller's edge of the table (dice.js). ----
// The server keeps whether the latest roll is still out (RollView.open): a table opened (or reloaded) while a coin is
// on the table shows it too, and putting it away on one table puts it away on all of them. Undo can take the count
// back down; redoing a roll throws it again.
let lastRollSeq;
function followRolls() {
    const r = game?.roll, seq = r?.seq ?? 0;
    const isNew = r?.open && (lastRollSeq === undefined || seq > lastRollSeq);
    lastRollSeq = game ? seq : 0; // the next game counts from 0 again
    if (!r?.open) {
        if (diceShown()) putAwayDice();
        return;
    }
    const seatEl = isNew ? seatEls.get(r.seat) : null;
    if (!seatEl) return;
    const rect = seatEl.getBoundingClientRect();
    throwDice(r, rect.left + (diceSpots[r.seat] ?? 0.5) * rect.width, rect, flipped(seatEl), () => postJson('/api/V1/game/roll/close', {}));
}

// Where along their edge each player sits, as a fraction across their seat (screen left to right): the table learns
// it from where they touch their own seat, an average that follows them if they move. A roll from the table's dice
// tray comes from the Roll button they tapped. Remembered on this device: seats are places at the table.
const diceSpots = (() => { try { return JSON.parse(localStorage.getItem('diceSpots') ?? '{}'); } catch { return {}; } })();
function noteDiceSpot(e) {
    const seatEl = e.target.closest('.seat.playing');
    if (!seatEl) return;
    const r = seatEl.getBoundingClientRect();
    const f = Math.min(1, Math.max(0, (e.clientX - r.left) / r.width));
    const seat = seatEl.dataset.seat, old = diceSpots[seat];
    diceSpots[seat] = old == null || e.target.closest('[data-dice-roll]') ? f : old * 0.75 + f * 0.25;
    localStorage.setItem('diceSpots', JSON.stringify(diceSpots));
}

let draftsChecked = false;
watchLobby(s => {
    const libraryChanged = snap && s.libraryVersion !== snap.libraryVersion;
    snap = s;
    // A game starting on a tablet table: seats face whose turn it is (setUpright's follow mode), whatever it was set to
    // before. The menu can still change it during the game. Not on a reload mid-game (lastPhase is null then).
    if (s.phase === 'Playing' && lastPhase && lastPhase !== 'Playing' && !viewer
        && document.documentElement.classList.contains('tablet')) setUpright('follow');
    if (library.open && libraryChanged) loadLibrary(); // a phone uploaded or a deck was saved
    if (!animating) render();
    // The page was reloaded with deck builders open: open them again, with any unsaved changes.
    if (!draftsChecked && !animating) {
        draftsChecked = true;
        if (s.phase === 'Lobby')
            for (const seat of s.seats.filter(seat => seat.joined && !building.has(seat.seatIndex))) {
                const draft = loadDraft(`table-seat-${seat.seatIndex}`);
                if (draft?.open && seatEls.has(seat.seatIndex)) openBuilder(seat.seatIndex, draft.deckUuid ?? null);
            }
    }
    if (s.phase === 'Choosing' && lastPhase === 'Lobby') animateChoosing().then(render);
    lastPhase = s.phase;
});

// ---- Refused actions: a chip, not an alert ----
// An alert would stop the whole table for one player's mistake ("can't block that"). The chip shows in the area
// of the seat that did it (turned to face them), or in the middle when it isn't one seat's; it fades on its own.
function errorChip(text, url) {
    const seat = /\/seat\/(\d+)\//.exec(url ?? '')?.[1];
    const host = seat != null ? seatEls.get(+seat)?.querySelector('.play') : null;
    const chip = document.createElement('div');
    chip.className = `error-chip${host ? '' : ' global'}`;
    chip.setAttribute('role', 'alert');
    chip.innerHTML = `<span>⚠ ${esc(text)}</span><button aria-label="${esc(t('button.close'))}">✕</button>`;
    (host ?? document.body).append(chip);
    // One at a time per place: a new one replaces the old.
    for (const old of [...(host ?? document.body).querySelectorAll(':scope > .error-chip')]) if (old !== chip) old.remove();
    const close = () => { chip.classList.add('fading'); setTimeout(() => chip.remove(), 300); };
    chip.querySelector('button').onclick = close;
    setTimeout(close, Math.min(9000, 3500 + text.length * 40));
}
onRequestError(errorChip);
