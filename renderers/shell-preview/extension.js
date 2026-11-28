import Gio from 'gi://Gio';
import St from 'gi://St';
import {Extension} from 'resource:///org/gnome/shell/extensions/extension.js';

/** Applies a stylesheet only in the disposable GNOME Shell preview session. */
export default class PreviewTheme extends Extension {
    enable() {
        this._file = Gio.File.new_for_path(`${this.path}/preview.css`);
        this._context = St.ThemeContext.get_for_stage(global.stage);
        this._theme = this._context.get_theme();
        this._theme.load_stylesheet(this._file);
        this._monitor = this._file.monitor_file(Gio.FileMonitorFlags.WATCH_MOVES, null);
        this._monitor.connect('changed', () => {
            try {
                this._theme.unload_stylesheet(this._file);
                this._theme.load_stylesheet(this._file);
            } catch (error) {
                console.error(`GNOME-Designer theme reload: ${error.message}`);
            }
        });
    }

    disable() {
        this._monitor?.cancel();
        this._theme?.unload_stylesheet(this._file);
        this._monitor = null;
        this._theme = null;
        this._file = null;
        this._context = null;
    }
}
