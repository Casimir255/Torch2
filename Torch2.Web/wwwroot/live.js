// Keeps a list at its end while it grows, until somebody scrolls up to read.
export function follow(list, owner) {
    let atEnd = true;
    let keep = null;

    const isAtEnd = () => list.scrollHeight - list.scrollTop - list.clientHeight < 12;
    const toEnd = () => { list.scrollTop = list.scrollHeight; };

    function set(value) {
        if (value === atEnd)
            return;
        atEnd = value;
        owner.invokeMethodAsync('Scrolled', value).catch(() => { /* The page closed in the meantime. */ });
    }

    const changed = new MutationObserver(() => {
        if (keep !== null) {
            list.scrollTop = list.scrollHeight - keep;
            keep = null;
        }
        if (atEnd)
            toEnd();
        else
            set(isAtEnd());
    });

    function click(e) {
        // Older items go above the ones in view, which should stay where they are.
        if (e.target.closest('[data-older]'))
            keep = list.scrollHeight - list.scrollTop;
        // Somebody who opens an item wants to read it.
        else if (e.target.closest('[data-open]'))
            set(false);
    }

    const scrolled = () => set(isAtEnd());
    const resized = new ResizeObserver(() => { if (atEnd) toEnd(); });

    toEnd();
    changed.observe(list, { childList: true, subtree: true, characterData: true });
    resized.observe(list);
    list.addEventListener('scroll', scrolled, { passive: true });
    list.addEventListener('click', click, true);
    return { toEnd() { atEnd = true; toEnd(); } };
}
