#!/usr/bin/env python3
"""Mutating credential/LDAP acceptance probe. ONLY an explicitly disposable loopback staging host.
Credentials stay in protected files outside the repository; never print passwords/cookies/tokens.
"""
import argparse
import importlib.util
import json
import os
from pathlib import Path
import secrets
import time
import urllib.parse

spec = importlib.util.spec_from_file_location('inventory_probe', Path(__file__).with_name('test-network-inventory.py'))
assert spec is not None and spec.loader is not None
inventory = importlib.util.module_from_spec(spec)
spec.loader.exec_module(inventory)
Client, Markup = inventory.Client, inventory.Markup

def token(client, path='/Admin/Settings'):
    status, _, html = client.request(path)
    if status == 429:
        time.sleep(61); status, _, html = client.request(path)
    assert status == 200, f'Form GET {path}: {status}'
    return next(f['fields']['__RequestVerificationToken'] for f in Markup(html).forms if '__RequestVerificationToken' in f['fields'])

def post(client, handler, fields=None):
    return client.request('/Admin/Settings?handler=' + handler, (fields or {}) | {'__RequestVerificationToken': token(client)})

def login(client, username, password, redirect=None):
    t = token(client, '/Login')
    fields = {'Username': username, 'Password': password, '__RequestVerificationToken': t}
    if redirect: fields['ReturnUrl'] = redirect
    result = client.request('/Login', fields)
    if result[0] == 429:
        time.sleep(61); fields['__RequestVerificationToken'] = token(client, '/Login'); result = client.request('/Login', fields)
    return result

def uid(client, name):
    status, _, html = client.request('/Admin/Settings?Q=' + urllib.parse.quote(name))
    assert status == 200
    return int(next(f['fields']['id'] for f in Markup(html).forms if 'handler=EditUser' in f['action'] and f['fields'].get('displayName') == name))

def readback(client, headers):
    status, _, html = client.request(headers['Location'])
    assert status == 200
    return html

def run(args):
    assert args.disposable and args.base_url == 'http://127.0.0.1:5092', 'Probe permits only explicitly disposable local staging :5092'
    anonymous = Client(args.base_url)
    for route in ('/', '/Map', '/Inventory', '/Admin/Settings', '/Admin/MapTiles', '/api/map/locations', '/Account/Password'):
        status, headers, _ = anonymous.request(route)
        assert status == 302 and '/Login' in headers['Location'], f'Anonymous {route}: {status}'
    status, _, html = anonymous.request('/Login')
    assert status == 200 and '<nav' not in html and 'Dashboard' not in html and 'Network Inventory' not in html and 'identity-chip' not in html
    assert 'name="Role"' not in html and 'name="Username"' in html and 'name="Password"' in html
    for asset in Markup(html).assets:
        status, headers, content = anonymous.request(asset)
        assert status == 200 and len(content) > 100 and 'text/html' not in headers.get('Content-Type', ''), asset
    assert anonymous.request('/Login', {'Username': 'admin', 'Password': 'password1234'})[0] == 400
    for fields in ({'Username': 'admin', 'Password': 'wrong'}, {'Role': 'Administrator'}):
        status, _, body = anonymous.request('/Login', fields | {'__RequestVerificationToken': token(anonymous, '/Login')})
        assert status == 200 and 'Sign in failed.' in body
    print('PASS anonymous routes redirect; standalone Login and assets; antiforgery 400; wrong credentials and forged role denied')
    admin = Client(args.base_url)
    initial = 'password1234'
    if args.credentials_file.exists(): initial = json.loads(args.credentials_file.read_text())['Administrator']['password']
    status, headers, _ = login(admin, 'admin', initial, 'https://untrusted.invalid/')
    assert status == 302 and headers['Location'] == '/', 'Bootstrap admin/open redirect'
    assert '<nav' not in admin.request('/Login')[2], 'Authenticated Login must remain standalone'
    status, _, html = admin.request('/Admin/Settings')
    assert status == 200 and 'User Management' in html and 'name="config.BindDn"' in html and 'name="bindPassword"' in html
    credentials = {'Administrator': {'username': 'admin', 'password': initial}}
    names = {}
    suffix = secrets.token_hex(4)
    for role, level in (('View', 1), ('User', 2), ('Disabled', 1), ('OtherAdmin', 3)):
        name = f'review-{role.lower()}-{suffix}'; password = secrets.token_urlsafe(24)
        status, headers, _ = post(admin, 'CreateUser', {'username': name, 'displayName': name, 'roleId': level, 'password': password})
        assert status == 302
        body = readback(admin, headers); assert name in body, 'Created account readback'
        names[role] = name; credentials[role] = {'username': name, 'password': password}; credentials[role]['id'] = uid(admin, name)
    status, headers, _ = post(admin, 'EditUser', {'id': credentials['Disabled']['id'], 'displayName': names['Disabled'], 'roleId': 1})
    assert status == 302 and 'Disabled' in readback(admin, headers)
    assert login(Client(args.base_url), names['Disabled'], credentials['Disabled']['password'])[0] == 200
    assert login(Client(args.base_url), 'legacy-disabled', 'wrongpassword1234')[0] == 200
    print('PASS searchable user create/readback, enable/disable, inactive account denial')
    active_clients = {}
    for role in ('View', 'User'):
        client = Client(args.base_url); status, _, _ = login(client, names[role], credentials[role]['password']); assert status == 302
        active_clients[role] = client
        for route in ('/', '/Map', '/Inventory', '/api/map/locations'):
            status, _, body = client.request(route); assert status == 200
            assert 'href="/Admin/Settings"' not in body and 'href="/Admin/MapTiles"' not in body
        for route in ('/Admin/Settings', '/Admin/MapTiles'):
            status, headers, _ = client.request(route); assert status == 302 and '/AccessDenied' in headers['Location']
        t = token(client, '/Inventory')
        for handler in ('CreateUser', 'EditUser', 'ResetPassword', 'Directory', 'TestDirectory', 'ImportDirectory'):
            status, headers, _ = client.request('/Admin/Settings?handler=' + handler, {'__RequestVerificationToken': t})
            assert status == 302 and '/AccessDenied' in headers['Location'], handler
        if role == 'View':
            assert 'handler=SaveLocation' not in client.request('/Inventory')[2]
            for route in ('/Inventory', '/Locations'):
                for handler in ('SaveLocation', 'Assign', 'Annotate'):
                    status, headers, _ = client.request(route+'?handler='+handler, {'__RequestVerificationToken': t, 'name': 'forged'})
                    assert status == 302 and '/AccessDenied' in headers['Location']
        else: assert 'handler=SaveLocation' in client.request('/Inventory')[2]
    print('PASS View/User routes and nav; all admin handlers denied; View canonical/legacy inventory mutations denied')
    # Immediate cookie revocation after role/status edits and local reset.
    view = active_clients['View']; vid = credentials['View']['id']
    status, headers, _ = post(admin, 'EditUser', {'id': vid, 'displayName': names['View'], 'roleId': 2, 'active': 'true'})
    assert status == 302; readback(admin, headers)
    assert view.request('/')[0] == 302
    reset = secrets.token_urlsafe(24)
    status, headers, _ = post(admin, 'ResetPassword', {'id': credentials['User']['id'], 'password': reset})
    assert status == 302; readback(admin, headers); assert active_clients['User'].request('/')[0] == 302
    assert login(Client(args.base_url), names['User'], credentials['User']['password'])[0] == 200
    credentials['User']['password'] = reset
    # Restore View after revocation test; do not leave the credential matrix misleading.
    assert post(admin, 'EditUser', {'id': vid, 'displayName': names['View'], 'roleId': 1, 'active': 'true'})[0] == 302
    aid = uid(admin, 'Administrator')
    status, _, body = post(admin, 'EditUser', {'id': aid, 'displayName': 'Administrator', 'roleId': 1})
    assert status == 200 and 'cannot disable or demote' in body
    print('PASS database cookie revocation, local password reset/login, self-lockout protection')
    # Real LDAP search/bind/paging against a dedicated loopback-only fixture; no remote directory modifications.
    secret = args.ldap_password_file.read_text().strip()
    config = {'config.Host': '127.0.0.1', 'config.Port': 13892, 'config.Security': 'Plaintext', 'config.BaseDn': 'dc=argus,dc=test', 'config.BindDn': 'cn=admin,dc=argus,dc=test', 'config.Filter': '(&(objectClass=inetOrgPerson)(departmentNumber=Argus))', 'config.UsernameAttribute': 'uid', 'config.DisplayNameAttribute': 'cn', 'config.EmailAttribute': 'mail', 'config.UpnAttribute': '', 'config.ObjectIdAttribute': 'entryUUID', 'config.DisabledAttribute': 'employeeType', 'config.DisabledValue': 'disabled'}
    assert post(admin, 'Directory', config | {'bindPassword': secret})[0] == 302
    status, headers, _ = post(admin, 'TestDirectory'); assert status == 302
    body = readback(admin, headers); assert 'complete search succeeded: 206 accounts found' in body, 'Actual LDAP paged search must work'
    status, headers, _ = post(admin, 'ImportDirectory'); assert status == 302
    body = readback(admin, headers); assert '206 added' in body and secret not in body
    status, _, body = admin.request('/Admin/Settings?Q=ldap-alice'); assert status == 200 and 'Disabled' in body and '>View<' in body and 'Directory' in body
    assert login(Client(args.base_url), 'ldap-alice', 'directorypassword1234')[0] == 200, 'New imported user must be inactive'
    did = uid(admin, 'LDAP Review 0')
    status, headers, _ = post(admin, 'EditUser', {'id': did, 'displayName': 'LDAP Review 0', 'roleId': 2, 'active': 'true'})
    assert status == 302; readback(admin, headers)
    directory_client = Client(args.base_url)
    status, _, _ = login(directory_client, 'ldap-alice', 'directorypassword1234'); assert status == 302
    assert directory_client.request('/Inventory')[0] == 200 and 'handler=SaveLocation' in directory_client.request('/Inventory')[2]
    assert login(Client(args.base_url), 'ldap-unknown', 'directorypassword1234')[0] == 200
    assert login(Client(args.base_url), 'ldap-disabled', 'directorypassword1234')[0] == 200
    status, _, body = post(admin, 'ResetPassword', {'id': did, 'password': 'unrelatedlocalpassword1234'})
    assert status == 200 and 'Directory passwords' in body
    status, headers, _ = post(admin, 'ImportDirectory'); assert status == 302
    body = readback(admin, headers); assert '206 updated' in body
    status, _, body = admin.request('/Admin/Settings?Q=ldap-alice'); assert '>User<' in body and 'Active' in body, 'Role/activation preserved during sync'
    assert directory_client.request('/')[0] == 302, 'Sync revokes prior directory sessions'
    print('PASS real LDAP 206-entry paged search/import, disabled View defaults, activation, actual DN bind, unknown/disabled denial, directory reset rejection and privilege preservation')
    # A failed search must not disable active imported accounts.
    broken = config | {'config.Port': 13999}
    status, _, body = post(admin, 'Directory', broken)
    assert status == 200 and 'new bind password' in body, 'Retained secret must not follow a new endpoint'
    assert post(admin, 'Directory', config)[0] == 302
    # Change filter, not destination: source and protected password stay; upstream failure remains non-destructive.
    invalid_filter = config | {'config.Filter': '(invalid'}
    assert post(admin, 'Directory', invalid_filter)[0] == 200
    failed_bind = config | {'bindPassword': 'wrongbindpassword1234'}
    assert post(admin, 'Directory', failed_bind)[0] == 302
    status, headers, _ = post(admin, 'ImportDirectory'); assert status == 302
    body = readback(admin, headers); assert 'Directory import failed.' in body and 'wrongbindpassword1234' not in body
    status, _, body = admin.request('/Admin/Settings?Q=ldap-alice'); assert '>User<' in body and 'Active' in body
    assert post(admin, 'Directory', config | {'bindPassword': secret})[0] == 302
    print('PASS endpoint-change secret boundary, sanitized failed import and no mass deactivation')
    args.credentials_file.parent.mkdir(parents=True, exist_ok=True)
    args.credentials_file.write_text(json.dumps(credentials)); os.chmod(args.credentials_file, 0o600)
    print('Credential/LDAP HTTP acceptance passed; credential matrix saved to protected external file.')

if __name__ == '__main__':
    p = argparse.ArgumentParser()
    p.add_argument('--base-url', default='http://127.0.0.1:5092')
    p.add_argument('--disposable', action='store_true', required=True)
    p.add_argument('--credentials-file', type=Path, required=True)
    p.add_argument('--ldap-password-file', type=Path, required=True)
    run(p.parse_args())
