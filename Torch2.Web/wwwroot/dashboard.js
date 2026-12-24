// Follows the pointer while somebody drags or resizes a widget. The website decides where everything goes, so this
// only tells it which cell the pointer is in.
const columns = 12;

export function enableDragging(area, dashboard) {
    let drag = null;

    function cellSize(grid) {
        const style = getComputedStyle(grid);
        const gap = parseFloat(style.columnGap);
        return { width: (grid.clientWidth + gap) / columns, height: parseFloat(style.gridAutoRows) + gap, gap };
    }

    function start(e) {
        const grid = area.querySelector('.dashboard-grid.editing');
        if (e.button !== 0 || drag || !grid || getComputedStyle(grid).gridTemplateColumns.split(' ').length !== columns)
            return;

        const added = e.target.closest('[data-new]');
        const widget = e.target.closest('.widget');
        const resize = !!e.target.closest('[data-resize]');
        const byTitle = e.target.closest('header') && !e.target.closest('button, a');
        if (!added && !(widget && (resize || byTitle)))
            return;

        const box = (added ?? widget).getBoundingClientRect();
        const origin = grid.getBoundingClientRect();
        drag = {
            grid, added, resize, source: added ?? widget, key: added ? added.dataset.new : widget.dataset.id,
            startX: e.clientX, startY: e.clientY, x: e.clientX, y: e.clientY,
            grabX: e.clientX - box.left, grabY: e.clientY - box.top, width: box.width, height: box.height,
            left: box.left - origin.left, top: box.top - origin.top, pointer: e.pointerId, sending: Promise.resolve()
        };
        if (!added)
            e.preventDefault();
        addEventListener('pointermove', move);
        addEventListener('pointerup', drop);
        addEventListener('pointercancel', cancel);
        addEventListener('keydown', escape, true);
    }

    function move(e) {
        if (e.pointerId !== drag.pointer)
            return;
        drag.x = e.clientX;
        drag.y = e.clientY;
        if (!drag.started) {
            if (Math.hypot(drag.x - drag.startX, drag.y - drag.startY) < 5)
                return;
            drag.started = true;
            document.body.style.userSelect = 'none';
            if (!drag.resize)
                showCopy();
            requestAnimationFrame(scroll);
        }
        follow();
    }

    function showCopy() {
        const copy = drag.source.cloneNode(true);
        copy.classList.add('drag-copy');
        copy.style.width = drag.width + 'px';
        copy.style.height = drag.height + 'px';
        copy.querySelectorAll('[id]').forEach(x => x.removeAttribute('id'));
        document.body.append(copy);
        drag.copy = copy;
    }

    function follow() {
        const origin = drag.grid.getBoundingClientRect();
        const cell = cellSize(drag.grid);
        if (drag.copy)
            drag.copy.style.translate = `${drag.x - drag.grabX}px ${drag.y - drag.grabY}px`;

        let x, y;
        if (drag.resize) {
            x = Math.round((drag.x - origin.left - drag.left + drag.width - drag.grabX + cell.gap) / cell.width);
            y = Math.round((drag.y - origin.top - drag.top + drag.height - drag.grabY + cell.gap) / cell.height);
        } else {
            x = Math.round((drag.x - drag.grabX - origin.left) / cell.width);
            y = Math.round((drag.y - drag.grabY - origin.top) / cell.height);
            // A new widget only appears once the pointer is over the grid.
            if (drag.added && !drag.wanted && drag.y < origin.top)
                return;
        }

        const wanted = `${x},${y}`;
        if (wanted === drag.wanted)
            return;
        drag.wanted = wanted;
        drag.next = [x, y];
        send(drag);
    }

    // One call at a time. Cells that were passed during a call are skipped.
    function send(current) {
        if (current.busy)
            return;
        current.busy = true;
        current.sending = (async () => {
            while (current.next) {
                const [x, y] = current.next;
                current.next = null;
                await dashboard.invokeMethodAsync('Drag', current.key, x, y, current.resize);
            }
            current.busy = false;
        })();
    }

    // Scrolls when the pointer is near the top or bottom.
    function scroll() {
        if (!drag)
            return;
        const step = drag.y > innerHeight - 50 ? 12 : drag.y < 80 ? -12 : 0;
        if (step) {
            const before = scrollY;
            scrollBy(0, step);
            if (scrollY !== before)
                follow();
        }
        requestAnimationFrame(scroll);
    }

    async function end(keep) {
        const ended = drag;
        drag = null;
        removeEventListener('pointermove', move);
        removeEventListener('pointerup', drop);
        removeEventListener('pointercancel', cancel);
        removeEventListener('keydown', escape, true);
        document.body.style.userSelect = '';
        ended.copy?.remove();
        if (!ended.started)
            return;
        if (ended.added)
            swallowClick();
        await ended.sending;
        await dashboard.invokeMethodAsync('EndDrag', keep);
    }

    // Dropping a new widget back on its button would also click the button.
    function swallowClick() {
        const stop = e => { e.stopPropagation(); e.preventDefault(); };
        addEventListener('click', stop, { capture: true, once: true });
        setTimeout(() => removeEventListener('click', stop, true));
    }

    const drop = e => { if (e.pointerId === drag.pointer) end(true); };
    const cancel = e => { if (e.pointerId === drag.pointer) end(false); };
    const escape = e => { if (e.key === 'Escape') { e.stopPropagation(); end(false); } };
    // Arrow keys move the widget here instead of scrolling the page.
    const arrows = e => {
        if (e.key.startsWith('Arrow') && e.target.matches('.editing > .widget'))
            e.preventDefault();
    };

    area.addEventListener('pointerdown', start);
    area.addEventListener('keydown', arrows);
    return {
        stop() {
            area.removeEventListener('pointerdown', start);
            area.removeEventListener('keydown', arrows);
            if (drag) {
                drag.started = false;
                end(false);
            }
        }
    };
}
