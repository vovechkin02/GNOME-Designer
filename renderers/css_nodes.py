"""Conservative decoder for GTK's diagnostic node-only tree (not a stable ABI)."""
import re

_HEADER = re.compile(r'(?P<name>[\w-]+)(?P<parts>(?:[.#][\w-]+|:[\w-]+(?:\([\w-]+\))?)*)\Z', re.ASCII)
_PART = re.compile(r'([.#:])([\w-]+(?:\([\w-]+\))?)', re.ASCII)
_ALIASES = {'prelight': 'hover', 'focused': 'focus', 'insensitive': 'disabled',
            'inconsistent': 'indeterminate', 'dir-ltr': 'dir(ltr)', 'dir-rtl': 'dir(rtl)',
            'drop-active': 'drop(active)'}
_STATES = {'hover', 'active', 'focus', 'disabled', 'checked', 'selected', 'backdrop',
           'link', 'visited', 'indeterminate', 'focus-visible', 'focus-within',
           'dir(ltr)', 'dir(rtl)', 'drop(active)'}


def parse_nodes(text, gtk_version):
    """Return a flat preorder tree; reject unknown grammar rather than invent ancestry."""
    nodes, stack = [], []
    for line in text.splitlines():
        if not line.strip():
            continue
        indent = len(line) - len(line.lstrip(' '))
        depth = indent // 2
        if indent % 2 or depth > len(stack) or depth > 64 or len(nodes) >= 4096:
            raise ValueError('Unsupported or oversized GTK CSS node indentation')
        header = line[indent:]
        visible = not header.startswith('[')
        if not visible and header.endswith(']'):
            header = header[1:-1]
        match = _HEADER.fullmatch(header)
        if not match or (depth == 0 and nodes):
            raise ValueError('Unsupported GTK CSS node header: ' + header[:120])
        classes, states, ids = [], [], []
        for kind, value in _PART.findall(match['parts']):
            if kind == '.':
                classes.append(value)
            elif kind == '#':
                ids.append(value)
            else:
                value = _ALIASES.get(value, value)
                if value not in _STATES:
                    raise ValueError('Unknown GTK CSS node state: ' + value)
                states.append(value)
        if len(ids) > 1:
            raise ValueError('Ambiguous GTK CSS node ID')
        stack = stack[:depth]
        nodes.append({'parent': stack[-1] if stack else -1, 'visible': visible,
                      'label': line[indent:], 'node': {'name': match['name'],
                      'id': ids[0] if ids else '', 'classes': classes, 'states': states,
                      'extendedStates': gtk_version == 4}})
        stack.append(len(nodes) - 1)
    return nodes
