// A plain text box with line numbers. The text stays in the browser until it is saved, because a big file is too much
// to send for every key.
const lines = text => text.split('\n').length;

export async function open(area, numbers, page, stream) {
    area.value = await new Response(await stream.stream()).text();
    let saved = area.value, changed = false, count = 0;

    const draw = () => {
        const now = lines(area.value);
        if (now !== count) {
            count = now;
            numbers.textContent = Array.from({ length: now }, (_, i) => i + 1).join('\n');
        }
        numbers.scrollTop = area.scrollTop;
    };
    const check = () => {
        const now = area.value !== saved;
        if (now !== changed) {
            changed = now;
            page.invokeMethodAsync('OnChanged', now);
        }
    };

    area.addEventListener('input', () => { draw(); check(); });
    area.addEventListener('scroll', () => { numbers.scrollTop = area.scrollTop; });
    area.addEventListener('keydown', e => {
        if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === 's') {
            e.preventDefault();
            if (!e.repeat) page.invokeMethodAsync('OnSaveKey');
        }
    });
    area.markSaved = text => { saved = text; check(); };
    draw();
    area.scrollTop = 0;
}

export const read = area => new Blob([area.sent = area.value]);

// What was typed while the text was being saved still counts as a change.
export const markSaved = area => area.markSaved(area.sent);

export function goTo(area, line) {
    const all = area.value.split('\n');
    const start = all.slice(0, line - 1).reduce((sum, l) => sum + l.length + 1, 0);
    area.focus();
    area.setSelectionRange(start, start + (all[line - 1] ?? '').length);
    area.scrollTop = Math.max(0, (line - 5) * parseFloat(getComputedStyle(area).lineHeight));
}
