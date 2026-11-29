/** Pure versioned layout contract. Values are data, never evaluated as code. */
export function validateLayout(spec, document) {
    const object = value => value !== null && typeof value === 'object' && !Array.isArray(value);
    if (!object(document) || document.schemaVersion !== spec.version || !object(document.settings) ||
        Object.keys(document).some(key => !['schemaVersion', 'settings'].includes(key)))
        throw new Error('Unsupported desktop layout document.');
    const result = {};
    for (const group of Object.keys(document.settings)) {
        if (!Object.hasOwn(spec.groups, group) || !object(document.settings[group]))
            throw new Error(`Unknown desktop layout group: ${group}`);
        const fields = spec.fields.filter(field => field.group === group);
        for (const key of Object.keys(document.settings[group])) {
            if (!fields.some(field => field.key === key))
                throw new Error(`Unknown desktop layout property: ${group}.${key}`);
        }
    }
    for (const field of spec.fields) {
        const group = document.settings[field.group];
        const value = group && Object.hasOwn(group, field.key) ? group[field.key] : field.default;
        if (field.choices ? !field.choices.includes(value) :
            !Number.isSafeInteger(value) || value < field.min || value > field.max)
            throw new Error(`Invalid desktop layout value: ${field.group}.${field.key}`);
        (result[field.group] ??= {})[field.key] = value;
    }
    return {schemaVersion: spec.version, settings: result};
}

/** Apply a whole revision; a failing consumer must restore its last accepted values. */
export class LayoutController {
    constructor(spec, initial, apply) {
        this.spec = spec;
        this.apply = apply;
        this.current = validateLayout(spec, initial);
        this.revision = 0;
        this.apply(structuredCopy(this.current.settings));
    }

    update(request) {
        if (!Number.isSafeInteger(request?.revision) || request.revision <= this.revision)
            return null;
        this.revision = request.revision;
        try {
            const next = validateLayout(this.spec, request.document);
            try {
                this.apply(structuredCopy(next.settings));
            } catch (error) {
                try {
                    this.apply(structuredCopy(this.current.settings));
                } catch (rollback) {
                    throw new Error(`${error.message}; rollback failed: ${rollback.message}`);
                }
                throw error;
            }
            this.current = next;
            return {revision: this.revision, applied: true, message: 'Consumer accepted layout.'};
        } catch (error) {
            return {revision: this.revision, applied: false, message: String(error.message)};
        }
    }
}

function structuredCopy(value) {
    return JSON.parse(JSON.stringify(value));
}
