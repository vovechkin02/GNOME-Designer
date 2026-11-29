import GLib from 'gi://GLib';
import Gio from 'gi://Gio';
import St from 'gi://St';
import * as Main from 'resource:///org/gnome/shell/ui/main.js';
import {Extension} from 'resource:///org/gnome/shell/extensions/extension.js';

// Never read actor text, accessible names, entry values, user names or input events.
const identifiers = value => (value ?? '').split(/\s+/).filter(token => /^[A-Za-z_][A-Za-z0-9_-]{0,95}$/.test(token)).join(' ').slice(0, 512);
const hex = color => '#' + [color.red, color.green, color.blue, color.alpha].map(v => v.toString(16).padStart(2, '0')).join('');

export default class GuestInspector extends Extension {
    enable() {
        this._path = GLib.build_filenamev([GLib.get_user_runtime_dir(), 'gnome-designer-system-actors.json']);
        this._timer = GLib.timeout_add(GLib.PRIORITY_DEFAULT, 1000, () => {
            try { this._export(); } catch (error) { console.error(`GNOME-Designer guest inspector: ${error.message}`); }
            return GLib.SOURCE_CONTINUE;
        });
    }

    _export() {
        let count = 0;
        const visit = (actor, depth) => {
            if (depth > 20 || count >= 1000 || !actor.visible || !actor.mapped) return null;
            count++;
            const [x, y] = actor.get_transformed_position();
            const [width, height] = actor.get_transformed_size();
            const node = {type: identifiers(actor.constructor.name), name: identifiers(actor.get_name()),
                classes: '', pseudo: '', x, y, width, height, visible: true, mapped: true, children: []};
            if (actor instanceof St.Widget) {
                node.classes = identifiers(actor.get_style_class_name());
                node.pseudo = identifiers(actor.get_style_pseudo_class());
                try {
                    const theme = actor.get_theme_node();
                    node.foreground = hex(theme.get_foreground_color());
                    node.background = hex(theme.get_background_color());
                } catch (_) { /* Unavailable native values are omitted. */ }
            }
            for (const child of actor.get_children()) {
                const entry = visit(child, depth + 1);
                if (entry) node.children.push(entry);
            }
            return node;
        };
        const root = visit(global.stage, 0);
        if (!root) return;
        const value = JSON.stringify({protocol: 1, mode: Main.sessionMode.currentMode,
            timestamp: GLib.get_real_time() / 1000000, width: global.stage.width, height: global.stage.height,
            monitors: Main.layoutManager.monitors.length, root});
        const bytes = new TextEncoder().encode(value);
        if (bytes.length > 384 * 1024) return;
        // Private replacement within the session-owned runtime directory.
        Gio.File.new_for_path(this._path).replace_contents(bytes, null, false,
            Gio.FileCreateFlags.PRIVATE | Gio.FileCreateFlags.REPLACE_DESTINATION, null);
    }

    disable() {
        if (this._timer) GLib.source_remove(this._timer);
        this._timer = 0;
        if (this._path) GLib.unlink(this._path);
        this._path = null;
    }
}
