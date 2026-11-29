/** Fixed, data-only commands for the nested Shell preview. No script evaluation. */
export function validSelector(value) {
    return typeof value === 'string' && /^[.#]-?[_a-zA-Z][_a-zA-Z0-9-]*$/.test(value);
}

export function matchesSelector(name, classes, selector) {
    if (!validSelector(selector)) return false;
    return selector[0] === '#' ? name === selector.slice(1) : classes.split(/\s+/).includes(selector.slice(1));
}

export function uniqueMatch(actors, selector) {
    if (!validSelector(selector)) throw new Error('Select a single native CSS class or actor name.');
    const matches = actors.filter(actor => matchesSelector(actor.name, actor.classes, selector));
    if (matches.length !== 1) throw new Error(`Expected one visible actor for ${selector}; found ${matches.length}.`);
    return matches[0].actor;
}

export function keyStroke(event) {
    if (event.kind === 'text') {
        if (typeof event.text !== 'string') return null;
        const chars = [...event.text];
        if (chars.length !== 1) return null;
        const code = chars[0].codePointAt(0);
        if (code < 32 || (code >= 127 && code <= 159) || (code >= 0xd800 && code <= 0xdfff)) return null;
        return {keyval: code <= 255 ? code : 0x01000000 | code, shift: false};
    }
    const keys = {Return: 0xff0d, BackSpace: 0xff08, Escape: 0xff1b, Tab: 0xff09, Left: 0xff51,
        Up: 0xff52, Right: 0xff53, Down: 0xff54, Delete: 0xffff, Home: 0xff50, End: 0xff57,
        Page_Up: 0xff55, Page_Down: 0xff56};
    const shift = event.key === 'shift+Tab';
    const key = shift ? 'Tab' : event.key;
    return typeof key === 'string' && Object.hasOwn(keys, key) ? {keyval: keys[key], shift} : null;
}

export function alignment(request) {
    if (!validSelector(request.selector) || !['start', 'center', 'end', 'fill'].includes(request.horizontal) ||
        !['start', 'center', 'end', 'fill'].includes(request.vertical)) throw new Error('Invalid alignment request.');
    return request;
}

export function notificationText(request) {
    if (typeof request.title !== 'string' || !request.title.trim() || request.title.length > 120 ||
        typeof request.body !== 'string' || request.body.length > 1000) throw new Error('Invalid notification sample.');
    return {title: request.title, body: request.body};
}
