import Gio from 'gi://Gio';
import St from 'gi://St';
import GLib from 'gi://GLib';
import {Extension} from 'resource:///org/gnome/shell/extensions/extension.js';

/** Applies a stylesheet only in the disposable GNOME Shell preview session. */
export default class PreviewTheme extends Extension {
    enable() {
        this._file = Gio.File.new_for_path(`${this.path}/preview.css`);
        this._context = St.ThemeContext.get_for_stage(global.stage);
        this._theme = this._context.get_theme();
        this._theme.load_stylesheet(this._file);
        this._monitor = this._file.monitor_file(Gio.FileMonitorFlags.WATCH_MOVES, null);
        this._exportPath = GLib.getenv('GNOME_DESIGNER_ACTORS');
        if (this._exportPath) {
            this._timer = GLib.timeout_add(GLib.PRIORITY_DEFAULT, 1500, () => {
                try { this._exportActors(); } catch (error) { console.error(`GNOME-Designer actor inspection: ${error.message}`); }
                return GLib.SOURCE_CONTINUE;
            });
        }
        this._monitor.connect('changed', () => {
            try {
                this._theme.unload_stylesheet(this._file);
                this._theme.load_stylesheet(this._file);
            } catch (error) {
                console.error(`GNOME-Designer theme reload: ${error.message}`);
            }
        });
    }

    // Never export labels, entry text, or application content from the scene.
    _exportActors() {
        let count = 0;
        const inspect = (actor, depth) => {
            if (depth > 20 || count++ >= 2000)
                return null;
            const [x, y] = actor.get_transformed_position();
            const [width, height] = actor.get_transformed_size();
            const result = {
                name: actor.get_name() ?? '',
                type: actor.constructor.name,
                classes: actor instanceof St.Widget ? actor.get_style_class_name() ?? '' : '',
                pseudo: actor instanceof St.Widget ? actor.get_style_pseudo_class() ?? '' : '',
                x, y, width, height, visible: actor.visible,
                children: actor.get_children().map(child => inspect(child, depth + 1)).filter(Boolean),
            };
            if (actor instanceof St.Widget && actor.mapped) {
                try {
                    const node = actor.get_theme_node();
                    const color = node.get_foreground_color();
                    result.foreground = `rgba(${color.red}, ${color.green}, ${color.blue}, ${color.alpha / 255})`;
                } catch (_) { /* Actor may not yet have a theme node. */ }
            }
            return result;
        };
        GLib.file_set_contents(this._exportPath, JSON.stringify(inspect(global.stage, 0)));
    }

    disable() {
        if (this._timer) GLib.source_remove(this._timer);
        this._timer = 0;
        this._monitor?.cancel();
        this._theme?.unload_stylesheet(this._file);
        this._monitor = null;
        this._theme = null;
        this._file = null;
        this._context = null;
    }
}
