"""Prepare disposable builder XML for visual-only composite template previews.

Template expansion never imports application modules or registers synthetic GTypes.
Original source objects retain their ordinal keys; expanded internals are read-only.
"""
from copy import deepcopy
import re
import xml.etree.ElementTree as ET

MAX_OBJECTS = 4096
MAX_DEPTH = 16
MAX_DOCUMENTS = 256
MAX_TEXT = 8_000_000
VISUAL_PROPERTIES = frozenset('label text title subtitle placeholder-text tooltip-text visible sensitive active inconsistent fraction value selected expanded reveal-child visible-child-name orientation spacing halign valign hexpand vexpand width-request height-request margin-start margin-end margin-top margin-bottom xalign yalign wrap max-width-chars width-chars selectable editable opacity icon-name'.split())
REFERENCE_ATTRIBUTES = {'bind-source', 'object', 'target', 'source'}
REFERENCE_PROPERTIES = {'adjustment', 'model', 'buffer', 'mnemonic-widget', 'relative-to', 'transient-for', 'popover', 'child', 'visible-child', 'title-widget', 'layout-manager', 'factory', 'expression', 'filter', 'sorter', 'selection-model'}


def parse_interface(text):
    if not isinstance(text, str) or len(text) > MAX_TEXT:
        raise ValueError('UI document exceeds the design preview limit.')
    if re.search(r'<!\s*(DOCTYPE|ENTITY)', text, re.I):
        raise ValueError('DTD and entities are not allowed in previews.')
    root = ET.fromstring(text)
    if root.tag != 'interface':
        raise ValueError('Expected GTK Builder interface.')
    return root


def objects(root):
    return [node for node in root.iter() if node.tag in ('object', 'template')]


def literal_property(node, name):
    return next((p for p in node.findall('property') if p.get('name') == name and not len(p)
                 and not any(k.startswith('bind-') for k in p.attrib)), None)


def rewrite_references(root, mapping, is_reference):
    """Rewrite only known references, never arbitrary label or translation text."""
    for node in root.iter():
        for attr in REFERENCE_ATTRIBUTES & node.attrib.keys():
            if node.get(attr) in mapping:
                node.set(attr, mapping[node.get(attr)])
        if node.tag in ('relation', 'lookup') and (node.text or '').strip() in mapping:
            node.text = mapping[node.text.strip()]
        if node.tag == 'widget' and node.get('name') in mapping:
            node.set('name', mapping[node.get('name')])
        if node.tag == 'object' and node.get('id') in mapping:
            node.set('id', mapping[node.get('id')])
        if node.tag in ('object', 'template'):
            kind = node.get('parent') if node.tag == 'template' else node.get('class')
            for prop in node.findall('property'):
                value = (prop.text or '').strip()
                name = prop.get('name')
                if not len(prop) and value in mapping and (name in REFERENCE_PROPERTIES or is_reference(kind, name)):
                    prop.text = mapping[value]


class TemplateExpander:
    """Expand repository-local templates while retaining source instance identity."""

    def __init__(self, definitions, native_type, is_reference):
        self.definitions = {}
        self.ambiguous = set()
        self.source_types = {}
        self.native_type = native_type
        self.is_reference = is_reference
        self.warnings = []
        self.used = set()
        self.serial = 0
        self.expanded = 0
        self.template_nodes = set()
        if not isinstance(definitions, list) or len(definitions) > MAX_DOCUMENTS:
            raise ValueError('Too many template definitions.')
        if sum(len(d.get('xml', '')) for d in definitions) > MAX_TEXT:
            raise ValueError('Template definitions exceed the preview size limit.')
        for entry in definitions:
            root = parse_interface(entry['xml'])
            for template in root.findall('template'):
                name = template.get('class')
                if not name or not template.get('parent'):
                    raise ValueError('Template needs class and parent attributes.')
                if name in self.definitions:
                    self.ambiguous.add(name)
                else:
                    self.definitions[name] = (root, template, entry.get('path', ''))

    def identifier(self, stem):
        name = stem
        while name in self.used:
            name += '_'
        self.used.add(name)
        return name

    def prepare(self, source):
        root = parse_interface(source)
        originals = objects(root)
        if len(originals) > MAX_OBJECTS:
            raise ValueError('Too many source objects.')
        ids = [node.get('id') for node in originals if node.get('id')]
        if len(ids) != len(set(ids)):
            raise ValueError('Duplicate GtkBuilder IDs in source.')
        self.used.update(ids)
        keys = {node: f'n{i}' for i, node in enumerate(originals)}
        self.source_types = {node: node.get('parent') if node.tag == 'template' else node.get('class') for node in originals}
        for i, node in enumerate(originals):
            if not node.get('id'):
                node.set('id', self.identifier(f'__gnome_designer_{i}'))
        for node in originals:
            if node.tag == 'template':
                if node not in list(root):
                    raise ValueError('Nested builder factory templates require a dedicated design adapter.')
                name, parent = node.get('class'), node.get('parent')
                if not name or not parent:
                    raise ValueError('Template needs class and parent attributes.')
                rewrite_references(node, {name: node.get('id')}, self.is_reference)
                node.tag = 'object'
                node.set('class', node.attrib.pop('parent'))
                self.template_nodes.add(node)
                self.warnings.append(f'Template {name}: native parent preview; application class code is not executed.')
                self.expand(node, root, (name,))
            else:
                self.expand(node, root, ())
        if len(objects(root)) > MAX_OBJECTS:
            raise ValueError('Expanded template object limit exceeded.')
        return root, keys, self.template_nodes, self.warnings

    def expand(self, node, document, chain):
        kind = node.get('class')
        if self.native_type(kind) or kind not in self.definitions:
            return
        if kind in self.ambiguous:
            raise ValueError(f'Ambiguous template class {kind}; choose a single definition.')
        if kind in chain or len(chain) >= MAX_DEPTH:
            raise ValueError('Recursive template dependency: ' + ' → '.join((*chain, kind)))
        self.expanded += 1
        if self.expanded > MAX_OBJECTS:
            raise ValueError('Expanded template object limit exceeded.')
        root, template, path = self.definitions[kind]
        # Clone the definition and its companion objects together. IDs are scoped to the instance.
        copy = ET.Element('interface')
        template_copy = deepcopy(template)
        copy.append(template_copy)
        for companion in root.findall('object'):
            copy.append(deepcopy(companion))
        self.serial += 1
        prefix = f'__gd_template_{self.serial}_'
        mapping = {kind: node.get('id')}
        local_ids = set()
        for child in objects(copy):
            identifier = child.get('id')
            if identifier:
                if identifier in local_ids:
                    raise ValueError(f'Duplicate ID {identifier} in template {kind}.')
                local_ids.add(identifier)
                mapping[identifier] = node.get('id') if child is template_copy else self.identifier(prefix + identifier)
            elif child is not template_copy:
                child.set('id', self.identifier(prefix + str(len(self.used))))
        rewrite_references(copy, mapping, self.is_reference)
        template_copy.tag = 'object'
        template_copy.set('class', template_copy.attrib.pop('parent'))
        template_copy.set('id', node.get('id'))
        # A custom instance can override literal root properties; ambiguous child composition
        # is rejected rather than silently dropping source children or corrupting placement.
        original_children = list(node)
        for item in original_children:
            if item.tag == 'property':
                for previous in template_copy.findall('property'):
                    if previous.get('name') == item.get('name'):
                        template_copy.remove(previous)
            elif item.tag == 'child' and template_copy.findall('child'):
                raise ValueError(f'{kind}: instance children conflict with template children; edit the template or use a native adapter.')
            elif item.tag == 'style':
                previous = template_copy.find('style')
                if previous is not None:
                    known = {c.get('name') for c in item.findall('class')}
                    for css_class in previous.findall('class'):
                        if css_class.get('name') not in known:
                            item.append(css_class)
                    template_copy.remove(previous)
        node.set('class', template_copy.get('class'))
        # Keep instance attributes (including unsupported ones, checked by the caller).
        for attr in ('constructor', 'type-func'):
            if attr in template_copy.attrib:
                node.set(attr, template_copy.get(attr))
        for index, item in enumerate(list(template_copy)):
            node.insert(index, item)
        self.template_nodes.add(node)
        self.warnings.append(f'Template {kind}: expanded {path or "local definition"} as {node.get("class")}; internal widgets are read-only in this instance.')
        companions = [item for item in copy if item is not template_copy]
        for item in companions:
            document.insert(next((i for i, child in enumerate(document) if child.tag != 'requires'), len(document)), item)
        if len(objects(document)) > MAX_OBJECTS:
            raise ValueError('Expanded template object limit exceeded.')
        self.expand(node, document, (*chain, kind))
        # Only cloned children belong to this expansion chain. Source children are processed
        # independently so two nested source instances of the same class are not a false cycle.
        for item in [*list(template_copy), *companions]:
            for child in objects(item):
                self.expand(child, document, (*chain, kind))


def apply_design_values(root, values, simulate, warnings):
    """Supply scalar sample values and resolve simple direct bindings without callbacks."""
    nodes = {node.get('id'): node for node in objects(root)}
    if not isinstance(values, dict) or len(values) > 512:
        raise ValueError('Invalid design-time value map.')
    for identifier, properties in values.items():
        node = nodes.get(identifier)
        if not isinstance(properties, dict) or len(properties) > 64:
            raise ValueError('Invalid design-time property map.')
        if node is None:
            warnings.append(f'Design data: object {identifier} not found.')
            continue
        for name, value in properties.items():
            if name not in VISUAL_PROPERTIES or not isinstance(value, str) or len(value) > 4096:
                raise ValueError(f'Design data: unsupported scalar property {name}.')
            previous = next((p for p in node.findall('property') if p.get('name') == name), None)
            if previous is not None:
                if any(child.tag in ('object', 'template') for child in previous.iter() if child is not previous):
                    raise ValueError(f'Design data cannot replace an object-valued property: {identifier}.{name}.')
                node.remove(previous)
            for binding in node.findall('binding'):
                if binding.get('name') == name:
                    node.remove(binding)
            prop = ET.Element('property', {'name': name})
            prop.text = value
            node.insert(0, prop)
    if not simulate:
        return
    for node in nodes.values():
        for binding in list(node.findall('binding')):
            lookup = binding.find('lookup')
            name = binding.get('name')
            if (name in VISUAL_PROPERTIES and len(binding) == 1 and lookup is not None and not len(lookup)
                    and lookup.get('name') in VISUAL_PROPERTIES and (lookup.text or '').strip() in nodes
                    and not any(p.get('name') == name for p in node.findall('property'))):
                node.remove(binding)
                node.insert(0, ET.Element('property', {'name': name, 'bind-source': lookup.text.strip(),
                                                       'bind-property': lookup.get('name'), 'bind-flags': 'sync-create'}))
            else:
                warnings.append(f'Design expression unresolved: {node.get("id")}.{name} (use a sample value).')
    pending = [(node, p) for node in nodes.values() for p in node.findall('property') if 'bind-source' in p.attrib]
    # Resolve forward references and chains in a bounded number of passes.
    for _ in range(len(pending) + 1):
        changed = False
        for node, prop in pending[:]:
            name = prop.get('name')
            source_name = prop.get('bind-property', name)
            flags = set(re.split(r'[|,\s]+', prop.get('bind-flags', '')))-{''}
            source = nodes.get(prop.get('bind-source'))
            if name not in VISUAL_PROPERTIES or source_name not in VISUAL_PROPERTIES or source is None or flags - {'sync-create', 'invert-boolean', 'default'}:
                continue
            original = literal_property(source, source_name)
            if original is None:
                continue
            value = original.text or ''
            if 'invert-boolean' in flags:
                if value.lower() not in ('true', 'false', '1', '0', 'yes', 'no'):
                    continue
                value = 'false' if value.lower() in ('true', '1', 'yes') else 'true'
            for attr in list(prop.attrib):
                if attr.startswith('bind-'):
                    del prop.attrib[attr]
            prop.text = value
            pending.remove((node, prop))
            changed = True
        if not changed:
            break
    for node, prop in pending:
        warnings.append(f'Design binding unresolved: {node.get("id")}.{prop.get("name")} (use a sample value).')
