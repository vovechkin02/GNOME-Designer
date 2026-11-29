import GLib from 'gi://GLib';
import {LayoutController} from './desktop-layout.mjs';

/** Load saved visual settings in production and accept private-session revisions in preview. */
export class DesktopLayoutRuntime {
    constructor(extension, apply) {
        this.extension = extension;
        this.apply = apply;
        this.timer = 0;
    }

    start() {
        this.stop();
        const uuid = this.extension.uuid;
        if (!/^[A-Za-z0-9._+-]+@[A-Za-z0-9._+-]+$/.test(uuid))
            throw new Error('Invalid extension UUID.');
        const spec = this._read(`${this.extension.path}/desktop-layout-contract.json`);
        const initial = this._read(`${this.extension.path}/majoris-desktop-layout.json`);
        this.controller = new LayoutController(spec, initial, this.apply);
        const session = GLib.getenv('GNOME_DESIGNER_SESSION');
        if (!session)
            return;
        const request = `${session}/desktop-layout-request-${uuid}.json`;
        const status = `${session}/desktop-layout-status-${uuid}.json`;
        this.timer = GLib.timeout_add(GLib.PRIORITY_DEFAULT, 300, () => {
            try {
                if (GLib.file_test(request, GLib.FileTest.EXISTS)) {
                    const result = this.controller.update(this._read(request));
                    if (result) {
                        GLib.file_set_contents(status, JSON.stringify(result));
                    }
                }
            } catch (error) {
                console.error(`Desktop layout: ${error.message}`);
            }
            return GLib.SOURCE_CONTINUE;
        });
    }

    _read(path) {
        const [ok, bytes] = GLib.file_get_contents(path);
        if (!ok || bytes.length > 65536)
            throw new Error('Desktop layout file unavailable or too large.');
        return JSON.parse(new TextDecoder().decode(bytes).replace(/^\uFEFF/, ''));
    }

    stop() {
        if (this.timer) {
            GLib.source_remove(this.timer);
            this.timer = 0;
        }
        this.controller = null;
    }
}
