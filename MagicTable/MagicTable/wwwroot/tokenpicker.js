// Token menu: every way to create a token. One-tap presets, the tokens this seat made recently and the ones its
// deck makes, then every token by search, picked by its art.
// Each token can be made with any of its printings' art (🎨 Art on its tile); the art picked is remembered per seat
// and used from then on wherever that token shows up. Typing a name nobody printed a token for still works:
// "Blank token" makes a named blank card.

import { esc, getJson, t as text, th } from '/common.js';
import { act, cardArt, tokenPresets } from '/game.js';
import { attachKeyboard } from '/keyboard.js';

/** "2/2 black Zombie" */
const label = t => (t.power != null && t.toughness != null ? `${t.power}/${t.toughness} ` : '') + t.name;
const describe = t => {
    const colors = t.colors ? [...t.colors].map(c => text(`color.${c}`)).join(' ') : text('color.none');
    return `${colors} · ${t.type.replace(/^Token /, '')}`;
};

const tile = (t, attrs) => `<div class="scry-card token-tile">
    <div class="card" ${attrs}><img src="${cardArt.thumb(t.artUuid, t.back)}" alt="${esc(label(t))}" loading="lazy" draggable="false"></div>
    <div class="token-caption"><b>${esc(label(t))}</b><small class="muted">${esc(describe(t))}</small>
    ${t.text ? `<small class="token-text">${esc(t.text)}</small>` : ''}</div>
    ${t.printingCount > 1 ? `<button class="art-badge" data-arts="${t.kindUuid ?? t.tokenUuid}" title="${th('token.pickArt')}">${th('token.artBadge', { count: t.printingCount })}</button>` : ''}
</div>`;

// The art picked for each kind of token, per seat: kind's default tokenUuid -> { tokenUuid, artUuid, back } of
// the printing to make instead.
const artKey = seat => `tokenArt:${seat}`;
function artPrefs(seat) {
    try { return JSON.parse(localStorage.getItem(artKey(seat))) ?? {}; } catch { return {}; }
}
function rememberArt(seat, kindUuid, printing) {
    localStorage.setItem(artKey(seat), JSON.stringify({ ...artPrefs(seat), [kindUuid]: printing }));
}
/** A token with this seat's chosen art. kindUuid keeps the kind's default uuid (recent tokens already have it). */
const withArt = (seat, t) => {
    const kindUuid = t.kindUuid ?? t.tokenUuid;
    const p = artPrefs(seat)[kindUuid];
    return { ...t, kindUuid, ...(p && { tokenUuid: p.tokenUuid, artUuid: p.artUuid, back: p.back }) };
};

// Recently made tokens, per seat (the table is one device for every seat), newest first.
const recentKey = seat => `recentTokens:${seat}`;
function recentTokens(seat) {
    try { return JSON.parse(localStorage.getItem(recentKey(seat))) ?? []; } catch { return []; }
}
function rememberToken(seat, token) {
    const kind = t => t.kindUuid ?? t.tokenUuid;
    const list = [token, ...recentTokens(seat).filter(t => kind(t) !== kind(token))].slice(0, 6);
    localStorage.setItem(recentKey(seat), JSON.stringify(list));
}

/**
 * Open the picker in `el` (a full-screen .sheet on the phone, a seat's overlay on the table). Creates the tokens
 * for `seat`; calls onClose when it is closed or a token was made.
 * keyboard: use the on-screen keyboard (the table, where the TV's keyboard doesn't face the player).
 */
export function openTokenPicker(el, { seat, onClose, keyboard = false }) {
    let q = '', count = 1, results = null, deckTokens = [], arts = null; // arts = { token, printings } when picking art
    const shown = list => list.map(t => withArt(seat, t));
    let searchSeq = 0;

    el.hidden = false;
    el.innerHTML = `
        <button class="sheet-close" data-close>${th('button.close')}</button>
        <h2>${th('token.title')}</h2>
        <div class="row token-search">
            <input type="search" placeholder="${th('token.searchPlaceholder')}" autocomplete="off" enterkeyhint="search"${keyboard ? ' inputmode="none"' : ''}>
        </div>
        <div class="row-between">
            <span class="muted small">${th('token.help')}</span>
            <div class="life-box token-count" aria-label="${th('token.howMany')}">
                <button data-count="-1">−</button><b></b><button data-count="1">+</button>
            </div>
        </div>
        <div class="token-results"></div>
        ${keyboard ? '<div class="cp-kb token-kb" hidden></div>' : ''}`;
    const input = el.querySelector('input');
    if (keyboard) attachKeyboard(el, el.querySelector('.token-kb'), { isTarget: t => t === input, symbols: ['/'] });
    const resultsEl = el.querySelector('.token-results');
    const countEl = el.querySelector('.token-count b');

    function render() {
        countEl.textContent = `×${count}`;
        if (arts) {
            const chosen = artPrefs(seat)[arts.token.kindUuid]?.tokenUuid ?? arts.printings[0]?.tokenUuid;
            resultsEl.innerHTML = `<h3>${esc(label(arts.token))} <small class="muted">${th('token.artHelp')}</small></h3>
                <div class="hand">${arts.printings.map((p, i) => `<div class="scry-card token-art${p.tokenUuid === chosen ? ' chosen' : ''}">
                    <div class="card" data-pick-art="${p.tokenUuid}"><img src="${cardArt.thumb(p.artUuid, p.back)}" alt="" loading="lazy" draggable="false"></div>
                    <small class="muted">${esc(p.setName)}${i === 0 ? th('token.default') : ''}${p.tokenUuid === chosen ? ' ✓' : ''}</small></div>`).join('')}</div>
                <div><button data-arts-back>${th('button.back')}</button></div>`;
            return;
        }
        const parts = [];
        if (!q) {
            parts.push(`<div class="options token-quick">${tokenPresets.map(name =>
                `<button data-quick="${esc(name)}">${esc(name)}</button>`).join('')}</div>`);
            const recent = recentTokens(seat);
            if (recent.length)
                parts.push(`<h3>${th('token.recent')}</h3><div class="hand">${shown(recent).map(t => tile(t, `data-make="${t.tokenUuid}"`)).join('')}</div>`);
        }
        if (!q && deckTokens.length)
            parts.push(`<h3>${th('token.fromDeck')}</h3><div class="hand">${shown(deckTokens).map(t => tile(t, `data-make="${t.tokenUuid}"`)).join('')}</div>`);
        if (q) parts.push(`<div><button data-blank>${th('token.blank', { name: esc(q) })}</button></div>`);
        if (results) {
            parts.push(`<h3>${q ? th('token.results', { count: results.total }) : th('token.all')}</h3>`);
            parts.push(results.tokens.length
                ? `<div class="hand">${shown(results.tokens).map(t => tile(t, `data-make="${t.tokenUuid}"`)).join('')}</div>`
                : `<div class="muted">${th('token.none')}</div>`);
            if (results.tokens.length < results.total) parts.push(`<div><button data-more>${th('button.showMore')}</button></div>`);
        } else parts.push(`<div class="muted">${th('common.loading')}</div>`);
        resultsEl.innerHTML = parts.join('');
    }

    async function search(append = false) {
        const seq = ++searchSeq;
        const offset = append ? results.tokens.length : 0;
        const found = await getJson(`/api/V1/tokens/search?q=${encodeURIComponent(q)}&offset=${offset}&limit=60`);
        if (seq !== searchSeq) return; // a newer search started while this one was out
        results = append ? { total: found.total, tokens: [...results.tokens, ...found.tokens] } : found;
        render();
    }

    function close() {
        searchSeq++;
        el.hidden = true;
        el.innerHTML = '';
        el.onclick = el.oninput = null;
        onClose?.();
    }

    // Every token summary on screen, to remember the one picked.
    // A printing picked under "Other art" is its token with that art, so Recent shows the art that was chosen.
    const known = uuid => {
        const all = shown([...deckTokens, ...(results?.tokens ?? []), ...recentTokens(seat)]);
        const t = all.find(t => t.tokenUuid === uuid) ?? all.find(t => t.kindUuid === uuid);
        if (t) return t;
        const p = arts?.printings.find(p => p.tokenUuid === uuid);
        return p && { ...arts.token, tokenUuid: p.tokenUuid, artUuid: p.artUuid, back: p.back };
    };
    const make = body => act(seat, { kind: 'token', count, ...body }).then(() => {
        const t = body.tokenUuid && known(body.tokenUuid);
        if (t) rememberToken(seat, t);
        close();
    });

    let typing = null;
    const typed = () => {
        clearTimeout(typing);
        q = input.value.trim().replace(/\s+/g, ' ');
        arts = null;
        return search();
    };
    el.oninput = e => {
        if (e.target !== input) return;
        clearTimeout(typing);
        typing = setTimeout(typed, 200);
    };
    input.onkeydown = async e => {
        // Enter: the top result, or a blank token if nothing matches.
        if (e.key !== 'Enter') return;
        e.preventDefault();
        await typed(); // don't act on results from before the last keystrokes
        const first = q && results?.tokens[0] && withArt(seat, results.tokens[0]);
        if (first) make({ tokenUuid: first.tokenUuid });
        else if (q) make({ name: q.slice(0, 40) });
    };

    el.onclick = async e => {
        const t = e.target.closest('[data-close],[data-count],[data-make],[data-pick-art],[data-quick],[data-arts],[data-arts-back],[data-blank],[data-more]');
        if (!t) return;
        if (t.dataset.close !== undefined) return close();
        if (t.dataset.count) {
            count = Math.min(30, Math.max(1, count + +t.dataset.count));
            return render();
        }
        if (t.dataset.make) return make({ tokenUuid: t.dataset.make });
        if (t.dataset.pickArt) {
            // Remember it for this kind of token, then make the token with it.
            const p = arts.printings.find(p => p.tokenUuid === t.dataset.pickArt);
            rememberArt(seat, arts.token.kindUuid, { tokenUuid: p.tokenUuid, artUuid: p.artUuid, back: p.back });
            return make({ tokenUuid: p.tokenUuid });
        }
        if (t.dataset.quick) return make({ name: t.dataset.quick });
        if (t.dataset.blank !== undefined) return make({ name: q.slice(0, 40) });
        if (t.dataset.more !== undefined) return search(true);
        if (t.dataset.artsBack !== undefined) {
            arts = null;
            return render();
        }
        if (t.dataset.arts) {
            const token = known(t.dataset.arts);
            arts = { token, printings: await getJson(`/api/V1/tokens/printings?tokenUuid=${t.dataset.arts}`) };
            render();
            el.scrollTop = 0;
        }
    };

    render();
    search();
    getJson(`/api/V1/game/seat/${seat}/tokens`).then(list => {
        deckTokens = list ?? [];
        render();
    }).catch(() => {});
}
