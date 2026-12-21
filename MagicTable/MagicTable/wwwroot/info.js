// The info screen (/info): for a spare tablet next to the table. Shows large what was just cast (or exiled to play),
// a card shown to everyone, combat, every player's life and the whole game log. Nothing is done from here.

import { esc, getJson, seatName, setHtml, t, th, watchLobby } from '/common.js';
import { cardHtml, commanderDamageBadges, phaseStrip, watchGame } from '/game.js';

const $ = id => document.getElementById(id);
let snap = null, game = null;
let logFor = -1; // the game version the log was fetched for

function render() {
    if (!game) {
        $('info-turn').textContent = t('info.waiting');
        for (const id of ['info-phases', 'info-played', 'info-reveal', 'info-combat', 'info-players', 'info-log']) setHtml($(id), '');
        return;
    }
    const name = seat => esc(game.players.find(p => p.seat === seat)?.name ?? (snap ? seatName(snap, seat) : t('seat.default', { seat })));
    $('info-turn').textContent = t('game.turnLine', { turn: game.turn, name: game.players.find(p => p.seat === game.activeSeat)?.name ?? '' });
    setHtml($('info-phases'), phaseStrip(game, false));

    const pl = game.played;
    setHtml($('info-played'), pl
        ? `<h2>${th(`played.${pl.kind}`, { name: name(pl.seat), cards: pl.cards.map(c => `<b>${esc(c.name ?? '')}</b>`).join(t('list.comma')) })}</h2>
           <div class="info-card-row">${pl.cards.map(c => `<div class="card">${cardHtml(c, { large: true })}</div>`).join('')}</div>`
        : `<h2 class="muted">${th('info.nothingPlayed')}</h2>`);

    const r = game.reveal;
    setHtml($('info-reveal'), r
        ? `<h2>${th('reveal.phone', { name: name(r.seat), card: `<b>${esc(r.card.name ?? '')}</b>` })}</h2>
           <div class="info-card-row"><div class="card">${cardHtml(r.card, { large: true })}</div></div>`
        : '');

    const cb = game.combat;
    const cardName = id => esc(game.players.flatMap(p => p.battlefield).find(c => c.cardId === id)?.name ?? '?');
    setHtml($('info-combat'), cb ? `<div class="panel combat-panel"><h2>⚔ ${th('combat.heading')}</h2>
        ${cb.attacks.map(a => `<div>${a.blockers.length
            ? th('combat.blockedBy', { name: cardName(a.attacker), blockers: a.blockers.map(cardName).join(t('list.comma')) })
            : th('combat.unblocked', { name: cardName(a.attacker), target: a.target ? name(a.target) : '?' })}</div>`).join('')}
        <div class="combat-results">${[
            ...Object.entries(cb.playerDamage).map(([s, n]) => th('combat.toPlayer', { player: name(+s), n })),
            ...Object.entries(cb.playerPoison ?? {}).map(([s, n]) => th('combat.toPlayerPoison', { player: name(+s), n })),
            ...Object.entries(cb.lifeGain).map(([s, n]) => th('combat.gain', { player: name(+s), n })),
            ...(cb.dies.length ? [`💀 ${cb.dies.map(cardName).join(t('list.comma'))}`] : []),
        ].map(x => `<div>${x}</div>`).join('')}</div></div>` : '');

    setHtml($('info-players'), game.players.map(p => `<div class="info-player${p.seat === game.activeSeat ? ' active' : ''}${p.lost ? ' lost' : ''}">
        <span class="info-name">${esc(p.name)}${p.lost ? ` <span class="muted small">${th('dead.out')}</span>` : ''}</span>
        <b class="info-life">${p.life}</b>
        <span class="small">${Object.entries(p.counters).map(([k, v]) => `<span class="counter">${esc(k)} ${v}</span>`).join('')}${commanderDamageBadges(game, p)}</span>
        <span class="muted small">${th('bf.counts', { hand: p.handCount, library: p.libraryCount })}</span></div>`).join(''));

    if (logFor !== game.version) loadLog();
}

async function loadLog() {
    const version = game.version;
    logFor = version;
    const log = await getJson('/api/V1/game/log').catch(() => []);
    if (game?.version !== version) return; // a newer one is on its way
    setHtml($('info-log'), log.slice().reverse().map(l => `<li>${esc(l.text)}</li>`).join(''));
}

watchGame(null, g => {
    game = g;
    render();
});
watchLobby(s => {
    snap = s;
    render();
});
