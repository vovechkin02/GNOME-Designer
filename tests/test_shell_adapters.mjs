import assert from 'node:assert/strict';
import test from 'node:test';
import {readFile} from 'node:fs/promises';
import {validSelector, uniqueMatch, keyStroke, alignment, notificationText} from '../renderers/shell-preview/adapter-protocol.mjs';

test('semantic selector uses exact names or class tokens', () => {
    const actors = [{name: 'launcher', classes: 'dock launch', actor: 1}, {name: 'other', classes: 'launcher dock', actor: 2}];
    assert.equal(uniqueMatch(actors, '#launcher'), 1);
    assert.equal(uniqueMatch(actors, '.launcher'), 2);
    assert.throws(() => uniqueMatch(actors, '.dock'), /found 2/);
    assert.throws(() => uniqueMatch(actors, '.missing'), /found 0/);
    for (const value of ['*', 'box > button', '.dock:hover', '#a;foo', '', null]) assert.equal(validSelector(value), false);
});

test('keyvals for text, Unicode and navigation are allowlisted', () => {
    assert.deepEqual(keyStroke({kind: 'text', text: 'a'}), {keyval: 97, shift: false});
    assert.equal(keyStroke({kind: 'text', text: '日'}).keyval, 0x010065e5);
    assert.equal(keyStroke({kind: 'text', text: '😀'}).keyval, 0x0101f600);
    assert.deepEqual(keyStroke({kind: 'key', key: 'shift+Tab'}), {keyval: 0xff09, shift: true});
    for (const text of ['a b', '\r', '\ud800', '', 3]) assert.equal(keyStroke({kind: 'text', text}), null);
    for (const key of ['Alt+F4', 'constructor', 'Super_L', '__proto__']) assert.equal(keyStroke({kind: 'key', key}), null);
});

test('layout and notification requests reject invalid fields', () => {
    const request = {selector: '#panel', horizontal: 'end', vertical: 'start'};
    assert.equal(alignment(request), request);
    assert.throws(() => alignment({...request, horizontal: 'arbitrary'}));
    assert.throws(() => alignment({...request, selector: '.a .b'}));
    assert.deepEqual(notificationText({title: 'Files', body: 'Done'}), {title: 'Files', body: 'Done'});
    assert.throws(() => notificationText({title: ' ', body: ''}));
    assert.throws(() => notificationText({title: 'a', body: 'x'.repeat(1001)}));
});

// Execute the actual extension controller against deliberately small native API doubles.
// This validates transactions and command dispatch, not the GNOME ABI or rendering.
const extensionSource = (await readFile(new URL('../renderers/shell-preview/extension.js', import.meta.url), 'utf8'))
    .replace(/^import .*\n/gm, '')
    .replace('export default class PreviewTheme extends Extension', 'export default class PreviewTheme');
const makeExtension = new Function('Gio', 'Clutter', 'St', 'Shell', 'GLib', 'Main', 'uniqueMatch', 'keyStroke', 'alignment', 'notificationText',
    extensionSource.replace('export default class PreviewTheme', 'return class PreviewTheme'));
const file = name => ({name, equal: other => other?.name === name});
class Theme {
    constructor(options = {}) { this.options = options; this.custom = []; }
    load_stylesheet(value) { if (value.name.includes('style-99')) return false; this.custom.push(value); return true; }
    unload_stylesheet(value) { this.custom = this.custom.filter(f => !f.equal(value)); }
    get_custom_stylesheets() { return this.custom; }
    get_default_stylesheet() { return this.options.default_stylesheet ?? null; }
    get_theme_stylesheet() { return this.options.theme_stylesheet ?? null; }
    get_application_stylesheet() { return this.options.application_stylesheet ?? null; }
}
function controller() {
    const strokes = [];
    const notifications = [];
    const clicks = [];
    const Main = {panel: {statusArea: {}}, overview: {visible: false, animationInProgress: false}, notify: (...args) => notifications.push(args)};
    class Button {}
    const GLib = {getenv: () => '/private', get_monotonic_time: () => 100, get_real_time: () => 100000};
    const Clutter = {ButtonState: {PRESSED: 1, RELEASED: 0}, ActorAlign: {START: 1, CENTER: 2, END: 3, FILL: 4}, KeyState: {PRESSED: 1, RELEASED: 0}, InputDeviceType: {KEYBOARD_DEVICE: 1, POINTER_DEVICE: 2}, get_default_backend: () => ({get_default_seat: () => ({create_virtual_device: () => ({notify_keyval: (...args) => strokes.push(args), notify_absolute_motion: (...args) => clicks.push(args), notify_button: (...args) => clicks.push(args)})})})};
    const C = makeExtension({File: {new_for_path: file}}, Clutter, {Theme, Button}, {}, GLib, Main, uniqueMatch, keyStroke, alignment, notificationText);
    const extension = new C();
    const base = new Theme({default_stylesheet: file('stock'), application_stylesheet: file('stock-app')});
    base.load_stylesheet(file('ext'));
    extension._theme = extension._originalTheme = base;
    extension._context = {get_theme: () => extension.activeTheme, set_theme: theme => {extension.activeTheme = theme;}};
    extension.activeTheme = base; extension._attempted = -1; extension._applied = -1; extension._baseActive = false;
    extension._write = () => {}; extension._session = '/private';
    return {extension, base, strokes, notifications, clicks, Button};
}

test('base replacement preserves extension sheets; rejection leaves active theme; overlay restores original base', () => {
    const {extension: e, base} = controller();
    const style = (revision, mode) => { e._read = () => ({revision, filename: `style-${revision}.css`, mode}); e._applyStyle(); };
    style(1, 'overlay'); assert.equal(e.activeTheme, base); assert.equal(e.activeTheme.custom.length, 2);
    style(2, 'base'); assert.equal(e.activeTheme.get_default_stylesheet().name, '/private/style-2.css'); assert.equal(e.activeTheme.get_application_stylesheet(), null); assert.deepEqual(e.activeTheme.custom.map(f => f.name), ['ext']);
    const replacement = e.activeTheme;
    style(99, 'base'); assert.equal(e.activeTheme, replacement); assert.equal(e._applied, 2); assert.match(e._error, /rejected/);
    style(100, 'overlay'); assert.equal(e.activeTheme.get_default_stylesheet().name, 'stock'); assert.equal(e.activeTheme.get_application_stylesheet().name, 'stock-app'); assert.deepEqual(e.activeTheme.custom.map(f => f.name), ['ext', '/private/style-100.css']);
});

test('alignment restoration and paired key releases', () => {
    const {extension: e, strokes} = controller();
    const actor = {x_align: 1, y_align: 2, connect: () => 77, disconnect: id => assert.equal(id, 77)};
    e._visibleActor = () => actor; e._layoutRevision = -1;
    e._read = () => ({revision: 1, selector: '#panel', horizontal: 'end', vertical: 'start'});
    e._applyLayout(); assert.deepEqual([actor.x_align, actor.y_align], [3, 1]);
    e._read = () => ({revision: 2, reset: true}); e._applyLayout(); assert.deepEqual([actor.x_align, actor.y_align], [1, 2]);
    e._sendKey({keyval: 0xff09, shift: true});
    assert.deepEqual(strokes.map(s => s.slice(1)), [[0xffe1, 1], [0xff09, 1], [0xff09, 0], [0xffe1, 0]]);
});


test('scene requests issue one native sample and require a reactive mapped launcher', () => {
    const {extension: e, notifications, clicks, Button} = controller();
    e._sceneRevision = -1; e._pressed = new Set();
    e._read = () => ({revision: 1, scene: 'notification', title: 'Files', body: 'Transfer complete'});
    e._applyScene(); e._applyScene(); assert.deepEqual(notifications, [['Files', 'Transfer complete']]);
    const button = new Button(); button.reactive = true; button.get_transformed_position = () => [10, 20]; button.get_transformed_size = () => [30, 40];
    e._visibleActor = selector => { assert.equal(selector, '#launcher'); return button; };
    e._read = () => ({revision: 2, scene: 'home-menu', selector: '#launcher'});
    e._applyScene(); assert.deepEqual(clicks.map(args => args.slice(1)), [[25, 40], [1, 1], [1, 0]]);
    button.reactive = false;
    e._read = () => ({revision: 3, scene: 'home-menu', selector: '#launcher'});
    e._applyScene(); assert.match(e._sceneError, /reactive/); assert.equal(clicks.length, 3);
});
