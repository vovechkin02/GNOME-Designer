import {test} from 'node:test';
import assert from 'node:assert/strict';
import {readFileSync} from 'node:fs';
import {validateLayout, LayoutController} from '../renderers/shell-preview/desktop-layout/desktop-layout.mjs';

const read = path => JSON.parse(readFileSync(new URL(path, import.meta.url), 'utf8'));
const spec = read('../renderers/shell-preview/desktop-layout/contract.json');
const initial = read('../samples/shell-adapter-fixture/majoris-desktop-layout.json');
const empty = () => ({schemaVersion: 1, settings: {}});

test('defaults and fixture cover all five roles and every field', () => {
    assert.deepEqual(validateLayout(spec, empty()), initial);
    assert.deepEqual(spec, read('../samples/shell-adapter-fixture/desktop-layout-contract.json'));
    for (const file of ['desktop-layout.mjs', 'desktop-layout-runtime.js']) {
        assert.equal(readFileSync(new URL(`../renderers/shell-preview/desktop-layout/${file}`, import.meta.url), 'utf8'), readFileSync(new URL(`../samples/shell-adapter-fixture/${file}`, import.meta.url), 'utf8'));
    }
});
test('bounded integers and enumerations reject invalid types and values', () => {
    for (const settings of [{home: {columns: 0}}, {home: {columns: 1.5}}, {dock: {iconSize: '48'}}, {dock: {edge: 'floating'}}, {topBar: null}, {contextMenu: {gap: true}}, {notifications: {anchor: null}}]) {
        assert.throws(() => validateLayout(spec, {schemaVersion: 1, settings}));
    }
});
test('unknown keys and future schema versions are rejected', () => {
    for (const doc of [{schemaVersion: 2, settings: {}}, {...empty(), script: 'ignored?'}, {schemaVersion: 1, settings: {home: {command: 'bad'}}}, {schemaVersion: 1, settings: JSON.parse('{"__proto__":{}}')}]) {
        assert.throws(() => validateLayout(spec, doc));
    }
});
test('partial values fill defaults without modifying source', () => {
    const draft = {schemaVersion: 1, settings: {dock: {edge: 'left'}, home: {columns: 6}}};
    const result = validateLayout(spec, draft);
    assert.equal(result.settings.dock.iconSize, 48);
    assert.equal(result.settings.home.columns, 6);
    assert.deepEqual(draft.settings.dock, {edge: 'left'});
});
test('controller applies whole revisions, ignores stale messages and reports errors', () => {
    const applied = [];
    const controller = new LayoutController(spec, initial, values => applied.push(values));
    assert.equal(controller.update({revision: 2, document: {schemaVersion: 1, settings: {dock: {edge: 'left'}}}}).applied, true);
    assert.equal(controller.update({revision: 1, document: empty()}), null);
    assert.equal(controller.update({revision: 3, document: {schemaVersion: 1, settings: {dock: {edge: 'bad'}}}}).applied, false);
    assert.equal(applied.length, 2);
    assert.equal(controller.current.settings.dock.edge, 'left');
});
test('consumer failure reapplies last accepted values', () => {
    let visible;
    const controller = new LayoutController(spec, initial, values => {
        visible = values;
        if (values.home.columns === 12) throw new Error('cannot allocate');
    });
    const result = controller.update({revision: 1, document: {schemaVersion: 1, settings: {home: {columns: 12}}}});
    assert.equal(result.applied, false);
    assert.equal(visible.home.columns, initial.settings.home.columns);
    assert.match(result.message, /cannot allocate/);
});
test('consumer cannot mutate accepted data and reset is a new revision', () => {
    const controller = new LayoutController(spec, initial, values => { values.dock.edge = 'top'; });
    assert.equal(controller.current.settings.dock.edge, 'bottom');
    assert.equal(controller.update({revision: 1, document: {schemaVersion: 1, settings: {dock: {edge: 'right'}}}}).applied, true);
    assert.equal(controller.update({revision: 2, document: initial}).applied, true);
    assert.equal(controller.current.settings.dock.edge, 'bottom');
});

test('production startup loads saved source; preview polls only its own UUID and stops cleanly', () => {
    const source = readFileSync(new URL('../renderers/shell-preview/desktop-layout/desktop-layout-runtime.js', import.meta.url), 'utf8')
        .replace(/^import .*\n/gm, '').replace('export class DesktopLayoutRuntime', 'return class DesktopLayoutRuntime');
    const files = new Map([['/extension/desktop-layout-contract.json', JSON.stringify(spec)], ['/extension/majoris-desktop-layout.json', JSON.stringify(initial)]]);
    let session = null;
    let tick;
    const removed = [];
    const GLib = {
        getenv: () => session,
        file_get_contents: path => [files.has(path), Buffer.from(files.get(path) ?? '')],
        file_test: path => files.has(path), FileTest: {EXISTS: 1}, PRIORITY_DEFAULT: 0, SOURCE_CONTINUE: true,
        timeout_add: (_, __, callback) => {tick = callback; return 42;},
        source_remove: id => removed.push(id), file_set_contents: (path, data) => files.set(path, data)
    };
    const Runtime = new Function('GLib', 'LayoutController', source)(GLib, LayoutController);
    let visible;
    const runtime = new Runtime({uuid: 'demo@majoris.local', path: '/extension'}, values => {visible = values;});
    runtime.start();
    assert.equal(visible.dock.edge, 'bottom');
    assert.equal(tick, undefined);
    session = '/private'; runtime.start();
    const request = JSON.stringify({revision: 1, document: {schemaVersion: 1, settings: {dock: {edge: 'right'}}}});
    files.set('/private/desktop-layout-request-other@majoris.local.json', request); tick();
    assert.equal(visible.dock.edge, 'bottom');
    files.set('/private/desktop-layout-request-demo@majoris.local.json', request); tick();
    assert.equal(visible.dock.edge, 'right');
    const ack = JSON.parse(files.get('/private/desktop-layout-status-demo@majoris.local.json'));
    assert.equal(ack.revision, 1); assert.equal(ack.applied, true);
    assert.equal(files.get('/extension/majoris-desktop-layout.json'), JSON.stringify(initial));
    runtime.stop(); assert.deepEqual(removed, [42]);
});

test('fixture consumes layout data through explicit native operations (API doubles)', () => {
    const source = readFileSync(new URL('../samples/shell-adapter-fixture/extension.js', import.meta.url), 'utf8')
        .replace(/^import .*\n/gm, '').replace('export default class AdapterFixture extends Extension', 'return class AdapterFixture');
    class Actor {
        constructor(props = {}) { Object.assign(this, props); this.children = []; this.visible = true; }
        add_child(child) { this.children.push(child); child.parent = this; }
        set_child(child) { this.add_child(child); }
        get_children() { return [...this.children]; }
        destroy() { if (this.parent) this.parent.children = this.parent.children.filter(child => child !== this); }
        set_size(w, h) { this.width = w; this.height = h; }
        set_width(w) { this.width = w; }
        set_height(h) { this.height = h; }
        set_style(s) { this.style = s; }
        set_icon_size(n) { this.icon_size = n; }
        set_vertical(v) { this.vertical = v; }
        set_x_align(v) { this.x_align = v; }
        set_position(x, y) { this.x = x; this.y = y; }
        get_preferred_width() { return [0, this.width ?? 120]; }
        get_preferred_height() { return [0, this.height ?? 64]; }
        hide() { this.visible = false; }
        show() { this.visible = true; }
        connect() { return 1; }
    }
    const chrome = [];
    const Main = {layoutManager: {primaryMonitor: {x: 0, y: 0, width: 1200, height: 800}, addChrome: actor => chrome.push(actor), removeChrome: actor => chrome.splice(chrome.indexOf(actor), 1), connect: () => 1, disconnect: () => {}}};
    const St = {BoxLayout: Actor, Button: Actor, Icon: Actor, Widget: Actor, Entry: Actor, Label: Actor};
    const Clutter = {ActorAlign: {START: 1, CENTER: 2, END: 3}};
    class Runtime { constructor(_, apply) { this.apply = apply; } start() { this.apply(initial.settings); } stop() {} }
    const Fixture = new Function('GLib', 'Clutter', 'St', 'Main', 'DesktopLayoutRuntime', source)({getenv: () => '/private'}, Clutter, St, Main, Runtime);
    const fixture = new Fixture(); fixture.enable();
    const next = validateLayout(spec, {schemaVersion: 1, settings: {home: {width: 520, columns: 3, searchHeight: 40}, dock: {edge: 'right', iconSize: 64, indicatorSize: 8}, topBar: {height: 40, alignment: 'end'}, notifications: {anchor: 'bottom-left', width: 420, margin: 20}, contextMenu: {rowHeight: 40, separatorGap: 12}}});
    fixture._applyLayout(next.settings);
    assert.equal(fixture._menu.width, 520); assert.equal(fixture._search.height, 40); assert.deepEqual(fixture._grid.children.map(row => row.children.length), [3, 3, 2]);
    assert.equal(fixture._dock.vertical, true); assert.equal(fixture._dock.x, 1072); assert.equal(fixture._icons[0].icon_size, 64); assert.equal(fixture._indicators[0].width, 8);
    assert.equal(fixture._bar.height, 40); assert.equal(fixture._barItems.x_align, 3);
    assert.equal(fixture._banners.width, 420); assert.equal(fixture._banners.x, 20); assert.equal(fixture._banners.y, 716);
    assert.match(fixture._contextRows[0].style, /40px/); assert.match(fixture._separator.style, /12px/);
    fixture.disable(); assert.equal(chrome.length, 0);
});
