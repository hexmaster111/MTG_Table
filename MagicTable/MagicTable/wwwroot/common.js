// Shared helpers for the table and seat pages.

export const esc = s => String(s ?? '').replace(/[&<>"']/g, c => `&#${c.charCodeAt(0)};`);

// ---- Text ----
// Every piece of text the pages show comes from Strings.jsonc (served by /api/V1/strings), loaded before any page
// script runs. t('key', { name }) fills its {placeholders}; tn('key', n) picks key.one / key.other.
// th / thn are the same for building HTML: the text is escaped, the values are put in as they are (escape them first).
// In the pages' HTML, data-t="key" sets an element's text, data-t-placeholder / data-t-title / data-t-alt /
// data-t-aria-label set those attributes.

const STRINGS = await fetch('/api/V1/strings').then(r => r.json()).catch(() => ({}));

const fill = (text, vars) => text.replace(/\{(\w+)\}/g, (m, k) => k in vars ? String(vars[k]) : m);
const pluralKey = (key, n) => `${key}.${n === 1 ? 'one' : 'other'}`;

export const t = (key, vars = {}) => fill(STRINGS[key] ?? key, vars);
export const tn = (key, n, vars = {}) => t(pluralKey(key, n), { n, ...vars });
export const th = (key, vars = {}) => fill(esc(STRINGS[key] ?? key), vars);
export const thn = (key, n, vars = {}) => th(pluralKey(key, n), { n, ...vars });

export function applyStrings(root = document) {
    for (const el of root.querySelectorAll('[data-t]')) el.textContent = t(el.dataset.t);
    for (const attr of ['placeholder', 'title', 'alt', 'aria-label'])
        for (const el of root.querySelectorAll(`[data-t-${attr}]`)) el.setAttribute(attr, t(el.getAttribute(`data-t-${attr}`)));
}
applyStrings();

export const art = {
    playField: playFieldArtUuid => `/art/V1/playfield/${playFieldArtUuid}`,
    sleeve: sleeveUuid => `/art/V1/sleeve/${sleeveUuid}`,
};

/** How a refused request is told: an alert unless the page sets its own (the table shows a chip instead). */
let showError = (text, _url) => alert(text);
export function onRequestError(fn) { showError = fn; }

async function check(res) {
    if (res.ok) {
        // Game actions answer 200 with no body; that's success, not a JSON error.
        const body = await res.text();
        return body ? JSON.parse(body) : null;
    }
    const msg = await res.text();
    let text = msg;
    try { text = JSON.parse(msg); } catch { /* plain text */ }
    showError(text || res.statusText, res.url);
    throw new Error(text);
}

export const getJson = url => fetch(url).then(check);

const sendJson = (method, url, body) => fetch(url, {
    method,
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify(body ?? {}),
}).then(check);

export const postJson = (url, body) => sendJson('POST', url, body);
export const putJson = (url, body) => sendJson('PUT', url, body);

export function upload(url, file) {
    const form = new FormData();
    form.append('file', file);
    return fetch(url, { method: 'POST', body: form }).then(check);
}

// Upload several files one after another. Returns what the server answered for the ones that worked; failures
// are collected into a single alert at the end instead of one per file. onProgress(file, index, count) before each.
export async function uploadMany(url, files, onProgress) {
    files = [...files];
    const uploaded = [], failed = [];
    for (const [i, file] of files.entries()) {
        onProgress?.(file, i, files.length);
        const form = new FormData();
        form.append('file', file);
        try {
            const res = await fetch(url, { method: 'POST', body: form });
            const text = await res.text();
            if (res.ok) {
                uploaded.push(JSON.parse(text));
                continue;
            }
            let msg = text;
            try { msg = JSON.parse(text); } catch { /* plain text */ }
            failed.push(`${file.name}: ${msg || res.statusText}`);
        } catch (err) {
            failed.push(`${file.name}: ${err.message}`);
        }
    }
    if (failed.length) showError(t('upload.failed', { failed: failed.length, total: files.length, list: failed.join('\n') }), null);
    return uploaded;
}

export const deleteJson = url => fetch(url, { method: 'DELETE' }).then(check);

// Calls onSnapshot with the lobby state now and on every change. EventSource reconnects on its own.
// If the server restarted (possibly running newer code), reload the page so it matches; unless a deck is being
// built, which would lose unsaved changes.
export function watchLobby(onSnapshot) {
    const events = new EventSource('/api/V1/lobby/events');
    let serverId = null;
    events.onmessage = e => {
        const snap = JSON.parse(e.data);
        if (serverId && snap.serverId !== serverId && !document.body.classList.contains('building')) {
            location.reload();
            return;
        }
        serverId = snap.serverId;
        onSnapshot(snap);
    };
    return events;
}

export const seatName = (snap, seatIndex) =>
    snap.seats.find(s => s.seatIndex === seatIndex)?.name ?? t('seat.default', { seat: seatIndex });

// "Paste deck list": a box for a list copied from another deck app (Arena, MTGO, Moxfield, Archidekt, CSV...),
// filled from the clipboard when the browser allows it (secure pages only; otherwise paste by hand).
// Shown inside host (covering it), so it turns with a rotated panel. Resolves to the saved DeckInfo, or null.
export function pasteDeck(host) {
    return new Promise(resolve => {
        const box = document.createElement('form');
        box.className = 'paste-deck' + (host === document.body ? ' fixed' : '');
        box.innerHTML = `
            <h3>${th('pasteDeck.title')}</h3>
            <textarea name="text" placeholder="${th('pasteDeck.placeholder')}" spellcheck="false" autocomplete="off"></textarea>
            <input name="name" placeholder="${th('pasteDeck.name')}" maxlength="60" autocomplete="off">
            <div class="options">
                <button type="submit" class="primary">${th('pasteDeck.import')}</button>
                <button type="button" data-cancel>${th('button.cancel')}</button>
                <span class="muted" data-status></span>
            </div>`;
        host.append(box);
        const text = box.elements.text;
        const done = info => { box.remove(); resolve(info); };
        box.querySelector('[data-cancel]').onclick = () => done(null);
        box.onsubmit = async e => {
            e.preventDefault();
            const submit = box.querySelector('[type=submit]');
            submit.disabled = true;
            box.querySelector('[data-status]').textContent = t('pasteDeck.importing');
            try {
                done(await postJson('/api/V1/decks/text', { text: text.value, name: box.elements.name.value }));
            } catch {
                box.querySelector('[data-status]').textContent = ''; // postJson already alerted why
                submit.disabled = false;
            }
        };
        navigator.clipboard?.readText?.()
            .then(clip => { if (clip.trim() && !text.value) text.value = clip; })
            .catch(() => { /* not allowed: paste by hand */ })
            .finally(() => text.focus());
    });
}

/** Set innerHTML only when it changed, so images, scroll positions and hover states survive unrelated updates. */
export function setHtml(el, html) {
    if (!el || el._html === html) return false;
    el.innerHTML = html;
    el._html = html;
    return true;
}

// ---- Steppers: −/+ buttons ----
// A button with data-step="1" (or "-1", "2"...) inside an element with data-stepper="some key":
//   - holding it repeats it, faster the longer it is held;
//   - the stepper shows how far it has been changed ("+3", "−2") until it has been left alone for a moment.
// The page's own click handlers still do the actual change; this only repeats clicks and keeps the tally.
// data-stepper-quiet on the stepper repeats without the tally (for local pickers that show the value anyway).

const tallies = new Map(); // stepper key -> { sum, timer }
const TALLY_MS = 2500;

export function installSteppers(root = document) {
    let repeat = null, swallowClick = false;

    const stop = () => {
        if (!repeat) return;
        clearTimeout(repeat.timer);
        swallowClick = repeat.fired > 0; // the click that ends a hold is not one more step
        repeat = null;
    };

    root.addEventListener('pointerdown', e => {
        const b = e.target.closest?.('[data-step]');
        if (!b || b.disabled) return;
        stop();
        swallowClick = false;
        const key = b.closest('[data-stepper]')?.dataset.stepper;
        const step = b.dataset.step;
        // The button may be redrawn while held: find it again each time.
        const current = () => (key && root.querySelector?.(`[data-stepper="${CSS.escape(key)}"] [data-step="${CSS.escape(step)}"]`)) || (b.isConnected ? b : null);
        const r = repeat = { fired: 0, timer: 0 };
        const tick = () => {
            if (repeat !== r) return;
            const el = current();
            if (!el || el.disabled) return stop();
            r.fired++;
            el.click();
            // 300ms between steps at first, down to 50ms after a couple of seconds.
            r.timer = setTimeout(tick, Math.max(50, 300 - r.fired * 25));
        };
        r.timer = setTimeout(tick, 450);
    });
    for (const type of ['pointerup', 'pointercancel']) root.addEventListener(type, stop);
    root.addEventListener('pointerleave', stop);

    root.addEventListener('click', e => {
        const b = e.target.closest?.('[data-step]');
        if (!b) return;
        if (swallowClick && e.isTrusted) {
            swallowClick = false;
            e.stopImmediatePropagation();
            e.preventDefault();
            return;
        }
        const stepper = b.closest('[data-stepper]');
        if (!stepper || stepper.dataset.stepperQuiet !== undefined) return;
        const key = stepper.dataset.stepper;
        const t = tallies.get(key) ?? { sum: 0, timer: 0 };
        t.sum += +b.dataset.step || 0;
        clearTimeout(t.timer);
        t.timer = setTimeout(() => { tallies.delete(key); paintTallies(); }, TALLY_MS);
        tallies.set(key, t);
        paintTallies();
    }, true);

    // Pages redraw their steppers all the time; put the tallies back after each redraw.
    let queued = false;
    new MutationObserver(() => {
        if (queued) return;
        queued = true;
        requestAnimationFrame(() => { queued = false; paintTallies(); });
    }).observe(document.body, { childList: true, subtree: true });
}

function paintTallies() {
    for (const el of document.querySelectorAll('[data-stepper]')) {
        const sum = tallies.get(el.dataset.stepper)?.sum ?? 0;
        let badge = el.querySelector(':scope > .tally');
        if (!sum) {
            badge?.remove();
            continue;
        }
        const text = sum > 0 ? `+${sum}` : `−${-sum}`;
        if (!badge) {
            badge = document.createElement('span');
            el.append(badge);
        }
        const cls = `tally ${sum > 0 ? 'up' : 'down'}`;
        if (badge.className !== cls) badge.className = cls;
        if (badge.textContent !== text) badge.textContent = text;
        // Tucked right under the number (the stepper's non-button child), overlapping its bottom a little.
        const num = [...el.children].find(c => c.tagName !== 'BUTTON' && c !== badge);
        if (num) {
            const left = `${num.offsetLeft + num.offsetWidth / 2}px`, top = `${num.offsetTop + num.offsetHeight * 0.78}px`;
            if (badge.style.left !== left) badge.style.left = left;
            if (badge.style.top !== top) badge.style.top = top;
        }
    }
}
