// On-screen keyboard for the table. The TV's own keyboard (if any) doesn't rotate to face the far side of the
// table, so inputs there get this one instead: it lives inside the same (rotated) element as the input.
//
//   attachKeyboard(root, kbEl, { isTarget, symbols, autoShift })
//     root      - element containing the inputs; focusing a matching input shows the keyboard in kbEl
//     isTarget  - input => true if this input gets the keyboard
//     symbols   - extra keys on the bottom row
//     autoShift - input => true to start with shift on (e.g. an empty name)
//   Inputs should have inputmode="none" so a phone/OS keyboard doesn't pop up as well.
//   The keyboard stays up until its Done key is pressed; touching elsewhere (and losing focus) doesn't hide it.

import { esc, t } from '/common.js';

const KEY_ROWS = ['1234567890', 'qwertyuiop', 'asdfghjkl\'', 'zxcvbnm,-'];

export function attachKeyboard(root, kbEl, { isTarget, symbols = [], autoShift = () => false }) {
    let target = null, shift = false;
    kbEl.classList.add('kb');

    function render() {
        kbEl.hidden = !target;
        if (!target) return;
        const key = (k, label = k, cls = '') => `<button type="button" data-key="${esc(k)}" class="${cls}">${esc(label)}</button>`;
        const up = s => shift ? s.toUpperCase() : s;
        kbEl.innerHTML = KEY_ROWS.map(r => `<div>${[...r].map(k => key(up(k))).join('')}</div>`).join('') + `
            <div>
                ${key('shift', '⇧', `wide ${shift ? 'on' : ''}`)}
                ${symbols.map(k => key(k)).join('')}
                ${key(' ', t('kb.space'), 'space')}
                ${key('back', '⌫', 'wide')}
                ${key('clear', t('kb.clear'), 'wide')}
                ${key('done', t('button.done'), 'wide primary')}
            </div>`;
    }

    function press(k) {
        const input = target;
        if (!input) return;
        if (!input.isConnected) { // the input was re-rendered away under us
            target = null;
            render();
            return;
        }
        if (k === 'done') {
            input.blur();
            target = null;
            input.dispatchEvent(new Event('change', { bubbles: true }));
        } else if (k === 'shift') {
            shift = !shift;
        } else {
            const start = input.selectionStart ?? input.value.length, end = input.selectionEnd ?? start;
            if (k === 'clear') input.value = '';
            else if (k === 'back') input.setRangeText('', start === end ? Math.max(0, start - 1) : start, end, 'end');
            else {
                input.setRangeText(k, start, end, 'end');
                shift = false;
            }
            input.dispatchEvent(new Event('input', { bubbles: true }));
        }
        render();
    }

    const open = input => {
        if (target === input) return;
        target = input;
        shift = autoShift(target);
        render();
    };
    root.addEventListener('focusin', e => isTarget(e.target) && open(e.target));
    // Touching the input opens it too, in case the browser doesn't move focus (some touch screens).
    root.addEventListener('pointerdown', e => isTarget(e.target) && open(e.target));
    // pointerdown + preventDefault keeps focus (and the caret) in the input.
    kbEl.addEventListener('pointerdown', e => {
        const k = e.target.closest('[data-key]')?.dataset.key;
        if (!k) return;
        e.preventDefault();
        press(k);
    });
    render();
}
