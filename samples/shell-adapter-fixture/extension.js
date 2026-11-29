import GLib from 'gi://GLib';
import Clutter from 'gi://Clutter';
import St from 'gi://St';
import * as Main from 'resource:///org/gnome/shell/ui/main.js';
import {Extension} from 'resource:///org/gnome/shell/extensions/extension.js';
import {DesktopLayoutRuntime} from './desktop-layout-runtime.js';

/** Native acceptance fixture; never enabled outside the designer's nested session. */
export default class AdapterFixture extends Extension {
    enable() {
        if (!GLib.getenv('GNOME_DESIGNER_SESSION') || !Main.layoutManager.primaryMonitor)
            return;
        this._actors = [];
        this._icons = [];
        this._indicators = [];
        this._dock = this._surface('designer-fixture-dock');
        const home = new St.Button({name: 'designer-fixture-launcher', style_class: 'designer-fixture-launcher', label: 'Home menu', reactive: true, can_focus: true});
        this._dock.add_child(home);
        for (const name of ['system-file-manager-symbolic', 'accessories-text-editor-symbolic', 'preferences-system-symbolic']) {
            const wrapper = new St.BoxLayout({vertical: true});
            const button = new St.Button({style_class: 'designer-fixture-icon', reactive: true, can_focus: true});
            const icon = new St.Icon({icon_name: name, style_class: 'designer-fixture-icon-image'});
            button.set_child(icon);
            wrapper.add_child(button);
            const indicator = new St.Widget({style_class: 'designer-fixture-indicator', x_align: Clutter.ActorAlign.CENTER});
            wrapper.add_child(indicator);
            this._dock.add_child(wrapper);
            this._icons.push(icon);
            this._indicators.push(indicator);
        }
        this._menu = this._surface('designer-fixture-home', true);
        this._search = new St.Entry({name: 'designer-fixture-search', style_class: 'designer-fixture-search', hint_text: 'Search apps and files…', can_focus: true});
        this._menu.add_child(this._search);
        this._grid = new St.BoxLayout({name: 'designer-fixture-grid', style_class: 'designer-fixture-grid', vertical: true});
        this._menu.add_child(this._grid);
        this._menu.add_child(new St.Label({name: 'designer-fixture-recent', text: 'Recent Files — sample.txt'}));
        const footer = new St.BoxLayout({name: 'designer-fixture-footer', style_class: 'designer-fixture-footer'});
        footer.add_child(new St.Label({text: 'Sample user'}));
        footer.add_child(new St.Button({label: 'Power (sample)', can_focus: true}));
        this._menu.add_child(footer);
        this._menu.hide();
        home.connect('clicked', () => this._toggle(this._menu));

        // These are isolated representative actors, not patches to the stock Shell panel/message tray.
        this._bar = this._surface('designer-fixture-top-bar', true);
        this._barItems = new St.BoxLayout();
        this._bar.add_child(this._barItems);
        this._barItems.add_child(new St.Label({text: 'Sample top bar'}));
        const banners = new St.Button({label: 'Notifications', can_focus: true});
        const context = new St.Button({label: 'Context menu', can_focus: true});
        this._barItems.add_child(banners);
        this._barItems.add_child(context);
        this._banners = this._surface('designer-fixture-notifications', true);
        this._bannerRows = ['File transfer completed', 'Sample notification'].map(text => {
            const actor = new St.Label({text, style_class: 'designer-fixture-banner'});
            this._banners.add_child(actor);
            return actor;
        });
        this._banners.hide();
        banners.connect('clicked', () => this._toggle(this._banners));
        this._context = this._surface('designer-fixture-context-menu', true);
        this._contextRows = ['Open', 'Copy', 'Properties'].map(text => new St.Button({label: text, can_focus: true, x_expand: true}));
        this._separator = new St.Widget({style_class: 'designer-fixture-separator'});
        this._context.add_child(this._contextRows[0]);
        this._context.add_child(this._contextRows[1]);
        this._context.add_child(this._separator);
        this._context.add_child(this._contextRows[2]);
        this._context.hide();
        context.connect('clicked', () => this._toggle(this._context));
        this._runtime = new DesktopLayoutRuntime(this, values => this._applyLayout(values));
        this._runtime.start();
        this._monitorChanged = Main.layoutManager.connect('monitors-changed', () => this._position());
    }

    _surface(name, vertical = false) {
        const actor = new St.BoxLayout({name, style_class: name, vertical});
        Main.layoutManager.addChrome(actor);
        this._actors.push(actor);
        return actor;
    }

    _toggle(actor) {
        if (actor.visible)
            actor.hide();
        else {
            actor.show();
            this._position();
        }
    }

    _applyLayout(values) {
        const {home, dock, topBar, notifications, contextMenu} = values;
        this._menu.set_size(home.width, home.height);
        this._menu.set_style(`padding: ${home.padding}px; spacing: ${home.sectionGap}px;`);
        this._search.set_height(home.searchHeight);
        this._grid.set_style(`spacing: ${home.gridGap}px;`);
        for (const child of this._grid.get_children()) child.destroy();
        const names = ['Files', 'Clock', 'Settings', 'Terminal', 'Disks', 'Stickies', 'Photos', 'Notepad'];
        for (let i = 0; i < names.length; i += home.columns) {
            const row = new St.BoxLayout({style: `spacing: ${home.gridGap}px;`});
            for (const name of names.slice(i, i + home.columns))
                row.add_child(new St.Button({label: name, can_focus: true, x_expand: true}));
            this._grid.add_child(row);
        }
        this._dock.set_vertical(['left', 'right'].includes(dock.edge));
        this._dock.set_style(`padding: ${dock.padding}px; spacing: ${dock.gap}px;`);
        for (const icon of this._icons) icon.set_icon_size(dock.iconSize);
        for (const indicator of this._indicators) indicator.set_size(dock.indicatorSize, dock.indicatorSize);
        this._bar.set_height(topBar.height);
        this._bar.set_style(`padding: 0 ${topBar.padding}px;`);
        this._barItems.set_style(`spacing: ${topBar.gap}px;`);
        this._barItems.set_x_align({start: Clutter.ActorAlign.START, center: Clutter.ActorAlign.CENTER, end: Clutter.ActorAlign.END}[topBar.alignment]);
        this._banners.set_width(notifications.width);
        this._banners.set_style(`spacing: ${notifications.gap}px;`);
        for (const row of this._bannerRows) row.set_width(notifications.width);
        this._context.set_style(`padding: ${contextMenu.padding}px; spacing: ${contextMenu.gap}px;`);
        for (const row of this._contextRows) row.set_style(`min-height: ${contextMenu.rowHeight}px;`);
        this._separator.set_style(`height: 1px; margin: ${contextMenu.separatorGap}px 0;`);
        this._values = values;
        this._position();
    }

    _position() {
        const monitor = Main.layoutManager.primaryMonitor;
        if (!monitor || !this._values) return;
        const {home, dock, topBar, notifications} = this._values;
        const extent = actor => [actor.get_preferred_width(-1)[1], actor.get_preferred_height(-1)[1]];
        const align = (length, size, mode, margin) => mode === 'start' ? margin : mode === 'end' ? length - size - margin : (length - size) / 2;
        const [dw, dh] = extent(this._dock);
        const vertical = ['left', 'right'].includes(dock.edge);
        const dx = vertical ? (dock.edge === 'left' ? dock.margin : monitor.width - dw - dock.margin) : align(monitor.width, dw, dock.alignment, dock.margin);
        const dy = vertical ? align(monitor.height, dh, dock.alignment, dock.margin) : (dock.edge === 'top' ? dock.margin : monitor.height - dh - dock.margin);
        this._dock.set_position(monitor.x + Math.max(0, dx), monitor.y + Math.max(0, dy));
        this._menu.set_position(monitor.x + 16, monitor.y + Math.max(topBar.height + 36, monitor.height - home.height - dh - 24));
        this._bar.set_width(monitor.width);
        this._bar.set_position(monitor.x, monitor.y + 28);
        const [, bh] = extent(this._banners);
        const [edge, horizontal] = notifications.anchor.split('-');
        const bx = align(monitor.width, notifications.width, horizontal === 'left' ? 'start' : horizontal === 'right' ? 'end' : 'center', notifications.margin);
        const by = edge === 'top' ? 28 + topBar.height + notifications.margin : monitor.height - bh - notifications.margin;
        this._banners.set_position(monitor.x + Math.max(0, bx), monitor.y + Math.max(0, by));
        this._context.set_position(monitor.x + 32, monitor.y + topBar.height + 36);
    }

    disable() {
        this._runtime?.stop();
        this._runtime = null;
        if (this._monitorChanged) Main.layoutManager.disconnect(this._monitorChanged);
        this._monitorChanged = 0;
        for (const actor of this._actors ?? []) {
            Main.layoutManager.removeChrome(actor);
            actor.destroy();
        }
        this._actors = [];
        this._values = null;
    }
}
