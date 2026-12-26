#!/usr/bin/env python3
"""Mutating local recovery/auth-boundary probe. ONLY an explicitly disposable loopback staging host.
Credentials stay in protected files outside the repository; never print passwords/cookies/tokens.
"""
import argparse
import importlib.util

from pathlib import Path
import secrets
import time
import urllib.parse
credentials_spec = importlib.util.spec_from_file_location('probe_credentials', Path(__file__).with_name('probe_credentials.py'))
assert credentials_spec is not None and credentials_spec.loader is not None
credentials_helper = importlib.util.module_from_spec(credentials_spec)
credentials_spec.loader.exec_module(credentials_helper)
external_output_path = credentials_helper.external_output_path
read_admin_password = credentials_helper.read_admin_password
require_disposable_host = credentials_helper.require_disposable_host
write_private_json = credentials_helper.write_private_json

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
    t = token(client, '/LocalLogin')
    fields = {'Username': username, 'Password': password, '__RequestVerificationToken': t}
    if redirect: fields['ReturnUrl'] = redirect
    result = client.request('/LocalLogin', fields)
    if result[0] == 429:
        time.sleep(61); fields['__RequestVerificationToken'] = token(client, '/LocalLogin'); result = client.request('/LocalLogin', fields)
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
    require_disposable_host(args.base_url, 'http://127.0.0.1:5092', args.disposable)
    args.credentials_file = external_output_path(args.credentials_file)
    initial = read_admin_password(args.admin_password_file)
    anonymous = Client(args.base_url)
    for route in ('/', '/Map', '/Inventory', '/Admin/Settings', '/Admin/MapTiles', '/api/map/locations', '/Account/Password'):
        status, headers, _ = anonymous.request(route)
        assert status == 302 and '/Login' in headers['Location'], f'Anonymous {route}: {status}'
    status, _, html = anonymous.request('/LocalLogin')
    assert status == 200 and '<nav' not in html and 'Dashboard' not in html and 'Network Inventory' not in html and 'identity-chip' not in html
    assert 'name="Role"' not in html and 'name="Username"' in html and 'name="Password"' in html
    for asset in Markup(html).assets:
        status, headers, content = anonymous.request(asset)
        assert status == 200 and len(content) > 100 and 'text/html' not in headers.get('Content-Type', ''), asset
    assert anonymous.request('/LocalLogin', {'Username': 'admin', 'Password': initial})[0] == 400
    for fields in ({'Username': 'admin', 'Password': 'wrong'}, {'Role': 'Administrator'}):
        status, _, body = anonymous.request('/LocalLogin', fields | {'__RequestVerificationToken': token(anonymous, '/LocalLogin')})
        assert status == 200 and 'Sign in failed.' in body
    print('PASS anonymous routes redirect; standalone Login and assets; antiforgery 400; wrong credentials and forged role denied')
    admin = Client(args.base_url)
    status, headers, _ = login(admin, 'admin', initial, 'https://untrusted.invalid/')
    assert status == 302 and headers['Location'] == '/', 'Bootstrap admin/open redirect'
    assert '<nav' not in admin.request('/LocalLogin')[2], 'Local recovery login must remain standalone'
    status, _, html = admin.request('/Admin/Settings')
    assert status == 200 and 'User Management' in html and 'AddWindowsGroup' in html and 'name="bindPassword"' not in html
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
        for route in ('/', '/Map', '/api/map/locations'):
            status, _, body = client.request(route); assert status == 200
            assert 'href="/Admin/Settings"' not in body and 'href="/Admin/MapTiles"' not in body
        for route in ('/Admin/Settings', '/Admin/MapTiles', '/Inventory', '/Locations', '/Nodes'):
            status, headers, _ = client.request(route); assert status == 302 and '/AccessDenied' in headers['Location']
        t = token(client, '/')
        for handler in ('CreateUser', 'EditUser', 'ResetPassword', 'AddWindowsGroup', 'RemoveWindowsGroup', 'TestDatabase', 'SaveDatabase'):
            status, headers, _ = client.request('/Admin/Settings?handler=' + handler, {'__RequestVerificationToken': t})
            assert status == 302 and '/AccessDenied' in headers['Location'], handler
        for route in ('/Inventory', '/Locations'):
            for handler in ('SaveLocation', 'Assign', 'Annotate'):
                status, headers, _ = client.request(route+'?handler='+handler, {'__RequestVerificationToken': t, 'name': 'forged'})
                assert status == 302 and '/AccessDenied' in headers['Location']
    print('PASS View/User dashboard/map; inventory, group configuration and SQL admin handlers denied')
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
    # Group lookup is a native Windows boundary, not an LDAP/import fixture.
    status, _, body = post(admin, 'AddWindowsGroup', {'groupName': 'S-1-5-11', 'roleId': 3})
    assert status == 200 and 'could not be validated' in body
    assert 'name="bindPassword"' not in body and 'ImportDirectory' not in body
    assert admin.request('/Logout', {'__RequestVerificationToken': token(admin)})[1]['Location'] == '/SignedOut'
    assert admin.request('/SignedOut')[0] == 200 and admin.request('/')[0] == 302
    print('PASS invalid/broad group mapping denied; LDAP controls removed; logout lands on a non-challenging signed-out page')
    write_private_json(args.credentials_file, credentials)
    print('Local recovery/access HTTP acceptance passed. Native IIS/domain group resolution and silent Kerberos sign-in require separate Windows acceptance.')

if __name__ == '__main__':
    p = argparse.ArgumentParser()
    p.add_argument('--base-url', default='http://127.0.0.1:5092')
    p.add_argument('--disposable', action='store_true', required=True)
    p.add_argument('--credentials-file', type=Path, required=True)
    p.add_argument('--admin-password-file', type=Path, required=True, help='Protected initial administrator password outside the repository; no default')

    run(p.parse_args())
