// Selects the element's text and copies it. Browsers only offer the clipboard on encrypted pages, and the older way
// works on the others.
export async function copy(element) {
    getSelection().selectAllChildren(element);
    try {
        if (navigator.clipboard) {
            await navigator.clipboard.writeText(element.textContent);
            return true;
        }
    } catch { /* Not allowed. */ }
    return document.execCommand('copy');
}
