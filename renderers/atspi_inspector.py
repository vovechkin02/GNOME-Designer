"""Read only the AT-SPI application belonging to the disposable GTK worker."""
import json
import sys
import time

MAX_NODES = 500
MAX_DEPTH = 32


def collect(application, atspi, limit=MAX_NODES):
    """Read a bounded accessible tree; retain errors and do not infer names from XML."""
    nodes, errors = [], []
    truncated = False

    def read(path, field, getter, default=None):
        try:
            return getter()
        except Exception as error:
            errors.append(f'{path}: {field}: {error}')
            return default

    def visit(accessible, path, depth):
        nonlocal truncated
        if len(nodes) >= limit or depth > MAX_DEPTH:
            truncated = True
            return
        if accessible is None:
            errors.append(f'{path}: missing accessible child')
            return
        states = read(path, 'states', lambda: accessible.get_state_set().get_states(), [])
        node = {'path': path, 'depth': depth,
                'name': read(path, 'name', accessible.get_name, '') or '',
                'description': read(path, 'description', accessible.get_description, '') or '',
                'role': read(path, 'role', accessible.get_role_name, '') or '',
                'accessibleId': read(path, 'id', accessible.get_accessible_id, '') or '',
                'states': [s.value_nick for s in states],
                'relations': [], 'actions': [], 'bounds': None}
        nodes.append(node)
        relations = read(path, 'relations', accessible.get_relation_set, []) or []
        for relation in relations:
            targets = []
            for index in range(min(32, relation.get_n_targets())):
                target = read(path, 'relation target', lambda: relation.get_target(index))
                if target is not None:
                    targets.append({'name': read(path, 'target name', target.get_name, '') or '',
                                    'accessibleId': read(path, 'target id', target.get_accessible_id, '') or ''})
            node['relations'].append({'type': relation.get_relation_type().value_nick, 'targets': targets})
        component = read(path, 'component', accessible.get_component_iface)
        if component is not None:
            rect = read(path, 'bounds', lambda: component.get_extents(atspi.CoordType.SCREEN))
            if rect is not None:
                node['bounds'] = dict(x=rect.x, y=rect.y, width=rect.width, height=rect.height)
        action = read(path, 'action', accessible.get_action_iface)
        if action is not None:
            count = read(path, 'action count', action.get_n_actions, 0)
            for index in range(min(32, count)):
                node['actions'].append(read(path, 'action name', lambda: action.get_action_name(index), '') or '')
        count = read(path, 'children', accessible.get_child_count, 0)
        if count > limit:
            truncated = True
        for index in range(min(count, limit)):
            if len(nodes) >= limit:
                truncated = True
                break
            child = read(path, 'child', lambda: accessible.get_child_at_index(index))
            visit(child, f'{path}/{index}', depth + 1)

    visit(application, '0', 0)
    return {'status': 'partial' if truncated or errors else 'ok', 'nodes': nodes,
            'errors': errors, 'truncated': truncated}


def inspect(pid):
    import gi
    gi.require_version('Atspi', '2.0')
    from gi.repository import Atspi
    Atspi.init()
    if hasattr(Atspi, 'set_timeout'):
        Atspi.set_timeout(1000, 1000)
    deadline = time.monotonic() + 5
    while time.monotonic() < deadline:
        desktop = Atspi.get_desktop(0)
        if desktop is not None:
            for index in range(min(100, desktop.get_child_count())):
                app = desktop.get_child_at_index(index)
                if app is not None and app.get_process_id() == pid:
                    return collect(app, Atspi)
        time.sleep(0.2)
    return {'status': 'unavailable', 'nodes': [], 'errors': ['Preview PID not registered on the private AT-SPI bus.'], 'truncated': False}


if __name__ == '__main__':
    try:
        result = inspect(int(sys.argv[1]))
    except Exception as error:
        result = {'status': 'unavailable', 'nodes': [], 'errors': [str(error)], 'truncated': False}
    print(json.dumps(result, ensure_ascii=True))
