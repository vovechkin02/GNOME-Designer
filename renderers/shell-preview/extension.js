import Gio from 'gi://Gio';
import Clutter from 'gi://Clutter';
import St from 'gi://St';
import Shell from 'gi://Shell';
import GLib from 'gi://GLib';
import * as Main from 'resource:///org/gnome/shell/ui/main.js';
import {Extension} from 'resource:///org/gnome/shell/extensions/extension.js';

/** Captures and styles only the disposable nested preview session. */
export default class PreviewTheme extends Extension {
    enable() {
        this._context = St.ThemeContext.get_for_stage(global.stage);
        this._theme = this._context.get_theme();
        this._session = GLib.getenv('GNOME_DESIGNER_SESSION');
        this._exportPath = GLib.getenv('GNOME_DESIGNER_ACTORS');
        this._active = true;
        this._generation = (this._generation ?? 0) + 1;
        this._sequence = 0;
        this._applied = -1;
        this._attempted = -1;
        this._sceneRevision = -1;
        this._scene = 'desktop';
        this._error = '';
        this._sceneError = '';
        this._capturing = false;
        this._pointer = null;
        this._pressed = new Set();
        this._inputSequence = 0;
        this._inputError = '';
        if (this._session) {
            const existing = this._read(`${this._session}/input.json`);
            if (Array.isArray(existing) && existing.length) this._inputSequence = existing[existing.length - 1].sequence;
            this._inputTimer = GLib.timeout_add(GLib.PRIORITY_DEFAULT, 75, () => {
                try { this._applyPointer(); }
                catch (error) {
                    this._inputError = error.message;
                    this._releasePointer();
                    console.error(`GNOME-Designer pointer: ${error.message}`);
                }
                return GLib.SOURCE_CONTINUE;
            });
            this._timer = GLib.timeout_add(GLib.PRIORITY_DEFAULT, 750, () => {
                try {
                    if (this._capturing) return GLib.SOURCE_CONTINUE;
                    this._applyStyle();
                    this._applyScene();
                    this._capture();
                } catch (error) {
                    console.error(`GNOME-Designer: ${error.message}`);
                }
                return GLib.SOURCE_CONTINUE;
            });
        } else {
            this._file = Gio.File.new_for_path(`${this.path}/preview.css`);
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
            if (this._exportPath) {
                this._timer = GLib.timeout_add(GLib.PRIORITY_DEFAULT, 1500, () => {
                    try { this._write(this._exportPath, this._actors()); }
                    catch (error) { console.error(error.message); }
                    return GLib.SOURCE_CONTINUE;
                });
            }
        }
    }

    _read(path) {
        if (!GLib.file_test(path, GLib.FileTest.EXISTS))
            return null;
        const [ok, data] = GLib.file_get_contents(path);
        return ok ? JSON.parse(new TextDecoder().decode(data)) : null;
    }

    _write(path, value) {
        // GLib writes a replacement file atomically; the host never pairs separate PNG/tree files.
        GLib.file_set_contents(path, JSON.stringify(value));
    }

    _applyStyle() {
        const theme = this._context.get_theme();
        if (theme !== this._theme) {
            this._theme = theme;
            this._file = null;
            this._attempted = -1;
            this._applied = -1;
        }
        const stage = GLib.getenv('GNOME_DESIGNER_STAGE');
        const request = this._read(`${stage}/style-ready.json`);
        if (!request || request.revision <= this._attempted || request.filename !== `style-${request.revision}.css`)
            return;
        this._attempted = request.revision;
        const next = Gio.File.new_for_path(`${stage}/${request.filename}`);
        try {
            // Keep the last successfully loaded sheet until the replacement is accepted.
            if (!this._theme.load_stylesheet(next)) throw new Error('St rejected the stylesheet.');
            if (this._file)
                this._theme.unload_stylesheet(this._file);
            this._file = next;
            this._applied = request.revision;
            this._error = '';
        } catch (error) {
            this._error = `Stylesheet revision ${request.revision}: ${error.message}`;
            console.error(this._error);
        }
        this._write(`${this._session}/style-status.json`, {applied: this._applied, attempted: this._attempted, error: this._error});
    }

    _applyScene() {
        const request = this._read(`${this._session}/scene.json`);
        if (!request || request.revision <= this._sceneRevision)
            return;
        try {
            const calendar = Main.panel.statusArea.dateMenu?.menu;
            const quick = Main.panel.statusArea.quickSettings?.menu;
            calendar?.close();
            quick?.close();
            // Overview.show() cannot change an already visible overview's mode.
            // Let the native hide animation finish before opening the requested scene.
            if (Main.overview.visible || Main.overview.animationInProgress) {
                Main.overview.hide();
                return;
            }
            if (request.scene === 'overview') {
                Main.overview.show();
            } else if (request.scene === 'applications') {
                Main.overview.showApps();
            } else if (['desktop', 'calendar', 'quick-settings'].includes(request.scene)) {
                if (request.scene === 'calendar') {
                    if (!calendar) throw new Error('Calendar menu unavailable.');
                    calendar.open();
                } else if (request.scene === 'quick-settings') {
                    if (!quick) throw new Error('Quick settings menu unavailable.');
                    quick.open();
                }
            } else {
                throw new Error('Unsupported preview scene.');
            }
            this._scene = request.scene;
            this._sceneError = '';
        } catch (error) {
            this._sceneError = error.message;
        }
        this._sceneRevision = request.revision;
    }

    _releasePointer() {
        if (this._pointer) {
            for (const button of this._pressed)
                this._pointer.notify_button(GLib.get_monotonic_time(), button, Clutter.ButtonState.RELEASED);
        }
        this._pressed.clear();
    }

    _applyPointer() {
        const events = this._read(`${this._session}/input.json`);
        if (!Array.isArray(events) || events.length > 64)
            return;
        for (const event of events) {
            if (!Number.isSafeInteger(event.sequence) || event.sequence <= this._inputSequence)
                continue;
            if (event.sequence !== this._inputSequence + 1)
                this._releasePointer();
            this._inputSequence = event.sequence;
            if (event.kind === 'reset' || !Number.isFinite(event.created) || Math.abs(GLib.get_real_time() / 1000 - event.created) > 5000) {
                this._releasePointer();
                continue;
            }
            if (!['move', 'down', 'up', 'scroll'].includes(event.kind) || !Number.isFinite(event.x) || !Number.isFinite(event.y))
                continue;
            const seat = Clutter.get_default_backend().get_default_seat();
            this._pointer ??= seat.create_virtual_device(Clutter.InputDeviceType.POINTER_DEVICE);
            const time = GLib.get_monotonic_time();
            this._pointer.notify_absolute_motion(time, event.x, event.y);
            if (event.kind === 'down' && [1, 3].includes(event.button) && !this._pressed.has(event.button)) {
                this._pointer.notify_button(time, event.button, Clutter.ButtonState.PRESSED);
                this._pressed.add(event.button);
            } else if (event.kind === 'up' && this._pressed.has(event.button)) {
                this._pointer.notify_button(time, event.button, Clutter.ButtonState.RELEASED);
                this._pressed.delete(event.button);
            } else if (event.kind === 'scroll' && [4, 5].includes(event.button)) {
                this._pointer.notify_discrete_scroll(time, event.button === 4 ? Clutter.ScrollDirection.UP : Clutter.ScrollDirection.DOWN, Clutter.ScrollSource.WHEEL);
            }
            this._inputError = '';
        }
    }

    // Never export label/entry text in metadata. The image is the nested desktop itself.
    _actors() {
        let count = 0;
        const inspect = (actor, key, depth) => {
            if (depth > 20 || count++ >= 2000)
                return null;
            const [x, y] = actor.get_transformed_position();
            const [width, height] = actor.get_transformed_size();
            const result = {
                key, name: actor.get_name() ?? '', type: actor.constructor.name,
                classes: actor instanceof St.Widget ? actor.get_style_class_name() ?? '' : '',
                pseudo: actor instanceof St.Widget ? actor.get_style_pseudo_class() ?? '' : '',
                x, y, width, height, visible: actor.visible, mapped: actor.mapped, opacity: actor.get_paint_opacity(),
                children: actor.get_children().map((child, index) => inspect(child, `${key}/${index}`, depth + 1)).filter(Boolean),
            };
            if (actor instanceof St.Widget && actor.mapped) {
                try {
                    const node = actor.get_theme_node();
                    const color = node.get_foreground_color();
                    result.foreground = `rgba(${color.red}, ${color.green}, ${color.blue}, ${color.alpha / 255})`;
                    const bg = node.get_background_color();
                    result.background = `rgba(${bg.red}, ${bg.green}, ${bg.blue}, ${bg.alpha / 255})`;
                } catch (_) { /* Actor may not yet have a theme node. */ }
            }
            return result;
        };
        return inspect(global.stage, 'stage', 0);
    }

    _capture() {
        if (this._capturing)
            return;
        this._capturing = true;
        const generation = this._generation;
        const screenshot = new Shell.Screenshot();
        const stream = Gio.MemoryOutputStream.new_resizable();
        const applied = this._applied;
        const sceneRevision = this._sceneRevision;
        let root = null;
        const handler = screenshot.connect('screenshot-taken', () => {
            try { if (this._active && generation === this._generation) root = this._actors(); }
            catch (error) { console.error(`GNOME-Designer actor inspection: ${error.message}`); }
        });
        try {
            screenshot.screenshot(false, stream, (object, result) => {
                try {
                    const [success, area] = object.screenshot_finish(result);
                    if (!success) throw new Error('Native screenshot failed.');
                    stream.close(null);
                    if (!this._active || generation !== this._generation || applied !== this._applied || sceneRevision !== this._sceneRevision)
                        return;
                    if (!root) throw new Error('Actor snapshot unavailable for native capture.');
                    this._write(`${this._session}/frame.json`, {
                        protocol: 1, sequence: ++this._sequence,
                        width: area.width, height: area.height, originX: area.x, originY: area.y,
                        png: GLib.base64_encode(stream.steal_as_bytes().get_data()), root,
                        applied, attempted: this._attempted, error: this._error,
                        scene: this._scene, sceneRevision, sceneError: this._sceneError, inputError: this._inputError,
                    });
                } catch (error) {
                    if (this._active && generation === this._generation)
                        console.error(`GNOME-Designer capture: ${error.message}`);
                } finally {
                    screenshot.disconnect(handler);
                    if (!stream.is_closed()) stream.close(null);
                    if (generation === this._generation) this._capturing = false;
                }
            });
        } catch (error) {
            screenshot.disconnect(handler);
            this._capturing = false;
            stream.close(null);
            throw error;
        }
    }

    disable() {
        this._active = false;
        if (this._inputTimer) GLib.source_remove(this._inputTimer);
        this._inputTimer = 0;
        this._releasePointer();
        this._pointer = null;
        if (this._timer) GLib.source_remove(this._timer);
        this._timer = 0;
        this._monitor?.cancel();
        if (this._file) this._theme?.unload_stylesheet(this._file);
        this._monitor = null;
        this._theme = null;
        this._file = null;
        this._context = null;
    }
}
