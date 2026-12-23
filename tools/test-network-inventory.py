#!/usr/bin/env python3
"""Authenticated HTTP acceptance checks against an isolated Development host.

Uses existing values for successful posts, but these still update assignment and
annotation timestamps. Run the default mode ONLY against a disposable datastore;
use --read-only against user-facing review data. Never prints secrets.
"""
import argparse
import json
from pathlib import Path
import http.cookiejar
from html.parser import HTMLParser
import urllib.error
import urllib.parse
import urllib.request


class Markup(HTMLParser):
    def __init__(self, text):
        super().__init__()
        self.panels = {}
        self.tabs = {}
        self.forms = []
        self.assets = []
        self.form = None
        self.select = None
        self.option = None
        self.textarea = None
        self.feed(text)

    def handle_starttag(self, tag, attrs):
        a = dict(attrs)
        if a.get('role') == 'tabpanel':
            self.panels[a['id']] = a
        if a.get('role') == 'tab':
            self.tabs[a['id']] = a
        if tag == 'form':
            self.form = {'action': a.get('action', ''), 'fields': {}}
            self.forms.append(self.form)
        if tag == 'input' and self.form is not None and 'name' in a:
            if a.get('type') != 'checkbox' or 'checked' in a:
                self.form['fields'][a['name']] = a.get('value', '')
        if tag == 'select' and self.form is not None:
            self.select = a.get('name')
        if tag == 'option' and self.select:
            self.option = a
            if 'selected' in a:
                self.form['fields'][self.select] = a.get('value', '')
        if tag == 'textarea' and self.form is not None:
            self.textarea = a.get('name')
            self.form['fields'][self.textarea] = ''
        if tag == 'script' and a.get('src'):
            self.assets.append(a['src'])
        if tag == 'link' and a.get('rel') == 'stylesheet':
            self.assets.append(a['href'])

    def handle_data(self, data):
        if self.textarea:
            self.form['fields'][self.textarea] += data

    def handle_endtag(self, tag):
        if tag == 'form':
            self.form = None
        if tag == 'select':
            self.select = None
        if tag == 'textarea':
            self.textarea = None


class NoRedirect(urllib.request.HTTPRedirectHandler):
    def redirect_request(self, req, fp, code, msg, headers, newurl):
        return None


class Client:
    def __init__(self, base):
        self.base = base
        self.opener = urllib.request.build_opener(urllib.request.HTTPCookieProcessor(http.cookiejar.CookieJar()), NoRedirect())

    def request(self, path, fields=None):
        url = urllib.parse.urljoin(self.base, path)
        body = None if fields is None else urllib.parse.urlencode(fields).encode()
        try:
            response = self.opener.open(urllib.request.Request(url, data=body), timeout=30)
        except urllib.error.HTTPError as error:
            response = error
        return response.status, response.headers, response.read().decode('utf-8', errors='replace')

    def login(self, username, password):
        status, _, html = self.request('/LocalLogin')
        assert status == 200, f'Login GET: {status}'
        token = next(f['fields']['__RequestVerificationToken'] for f in Markup(html).forms if '__RequestVerificationToken' in f['fields'])
        status, _, _ = self.request('/LocalLogin', {'Username': username, 'Password': password, '__RequestVerificationToken': token})
        assert status == 302, f'Credential login: {status}'


def panel(html, expected):
    markup = Markup(html)
    assert len(markup.panels) == 2, 'Exactly two real tab panels required'
    for name in ('locations', 'nodes'):
        attrs = markup.panels[f'inventory-{name}']
        assert ('hidden' not in attrs) == (name == expected), f'{name} panel visibility'
        assert markup.tabs[f'inventory-tab-{name}']['aria-selected'] == str(name == expected).lower()
    assert '<h1>Node Inventory</h1>' in html
    assert 'Prism/Argus' not in html
    return markup


def run(base, read_only=False, credentials=None):
    assert credentials is not None, 'Credential matrix required'
    anonymous = Client(base)
    for route in ('/Inventory', '/Nodes', '/Locations'):
        status, headers, _ = anonymous.request(route)
        assert status == 302 and '/Login' in headers['Location'], f'Anonymous {route}: {status}'
    print('PASS anonymous inventory/legacy routes require sign-in')

    for role in ('View', 'User', 'Administrator'):
        client = Client(base)
        client.login(credentials[role]['username'], credentials[role]['password'])
        if role != 'Administrator':
            for route in ('/Inventory', '/Inventory?tab=nodes', '/Locations', '/Nodes'):
                status, headers, body = client.request(route)
                assert status == 302 and '/AccessDenied' in headers['Location'], f'{role} {route}: {status}'
                assert 'handler=SaveLocation' not in body
            status, _, body = client.request('/')
            assert status == 200 and 'href="/Inventory"' not in body
            token = next(f['fields']['__RequestVerificationToken'] for f in Markup(body).forms if '__RequestVerificationToken' in f['fields'])
            for route in ('/Inventory', '/Locations', '/Nodes'):
                for handler in ('Assign', 'Annotate', 'SaveLocation'):
                    status, headers, _ = client.request(f'{route}?handler={handler}', {'__RequestVerificationToken': token, 'nodeId': '42', 'locationId': '-1', 'name': 'Forged'})
                    assert status == 302 and '/AccessDenied' in headers['Location'], f'{role} {route}/{handler}: {status}'
            print(f'PASS {role} inventory/legacy GETs and valid-antiforgery writes denied; navigation hidden')
            continue
        for route, expected in (('/Inventory', 'locations'), ('/Inventory?tab=nodes', 'nodes'), ('/Inventory?tab=locations', 'locations'), ('/Inventory?tab=invalid', 'locations')):
            status, _, html = client.request(route)
            assert status == 200, f'{role} {route}: {status}'
            panel(html, expected)
        for old, expected in (('/Nodes', 'nodes'), ('/Locations', 'locations')):
            status, headers, _ = client.request(old)
            assert status == 302, f'{role} legacy {old}: {status}'
            assert headers['Location'] == f'/Inventory?tab={expected}', headers['Location']
        status, _, html = client.request('/Inventory?tab=nodes')
        markup = panel(html, 'nodes')
        handlers = [f for f in markup.forms if 'handler=' in f['action']]
        # Both semantic validation and model-binding errors must keep Nodes visible.
        token = handlers[0]['fields']['__RequestVerificationToken']
        for handler, fields, expected in (
            ('Assign', {'nodeId': '42', 'locationId': '-1'}, 'nodes'),
            ('Assign', {'nodeId': 'not-a-number', 'locationId': '-1'}, 'nodes'),
            ('Annotate', {'nodeId': '42', 'friendlyName': 'x' * 257}, 'nodes'),
            ('SaveLocation', {'name': '', 'latitude': '0', 'longitude': '0'}, 'locations')):
            for route in ('/Inventory', '/Locations'):
                status, _, html = client.request(f'{route}?handler={handler}', fields | {'__RequestVerificationToken': token})
                assert status == 200, f'{role} validation {handler}: {status}'
                panel(html, expected)
                assert 'validation-summary-errors' in html
        if not read_only:
            # Real create/edit/disable lifecycle is restricted to disposable data.
            import uuid
            probe_name = f'Inventory smoke {uuid.uuid4().hex[:12]}'
            create = next(f for f in handlers if 'handler=SaveLocation' in f['action'] and 'id' not in f['fields'])
            fields = {'name': probe_name, 'description': 'Temporary acceptance probe', 'latitude': '12.5', 'longitude': '-45.5', 'active': 'true', '__RequestVerificationToken': create['fields']['__RequestVerificationToken']}
            status, headers, _ = client.request('/Inventory?handler=SaveLocation', fields)
            assert status == 302 and headers['Location'] == '/Inventory?tab=locations'
            status, _, html = client.request(headers['Location'])
            saved = panel(html, 'locations')
            edit = next(f for f in saved.forms if 'handler=SaveLocation' in f['action'] and f['fields'].get('name') == probe_name)
            from decimal import Decimal
            assert Decimal(edit['fields']['latitude']) == Decimal('12.5') and Decimal(edit['fields']['longitude']) == Decimal('-45.5')
            edited = edit['fields'] | {'name': probe_name + ' edited', 'description': 'Verified update'}
            edited.pop('active')
            status, headers, _ = client.request('/Inventory?handler=SaveLocation', edited)
            assert status == 302 and headers['Location'] == '/Inventory?tab=locations'
            status, _, html = client.request(headers['Location'])
            saved = panel(html, 'locations')
            readback = next(f for f in saved.forms if f['fields'].get('id') == edit['fields']['id'])
            assert readback['fields']['name'] == probe_name + ' edited'
            assert readback['fields']['description'] == 'Verified update'
            assert 'active' not in readback['fields'], 'Disable must persist'
            print(f'PASS {role} create/edit/disable location lifecycle readback')
            for handler, expected in (('Assign', 'nodes'), ('Annotate', 'nodes'), ('SaveLocation', 'locations')):
                form = next(f for f in handlers if f'handler={handler}' in f['action'] and (handler != 'Assign' or f['fields'].get('locationId')) and (handler != 'SaveLocation' or 'id' in f['fields']))
                for route in ('/Inventory', '/Locations'):
                    status, headers, _ = client.request(f'{route}?handler={handler}', form['fields'])
                    assert status == 302, f'{role} successful {handler}: {status}'
                    assert headers['Location'] == f'/Inventory?tab={expected}'
                    status, _, html = client.request(headers['Location'])
                    assert status == 200
                    saved = panel(html, expected)
                    identity = 'id' if handler == 'SaveLocation' else 'nodeId'
                    readback = next(f for f in saved.forms if f'handler={handler}' in f['action'] and f['fields'].get(identity) == form['fields'][identity])
                    public_fields = lambda f: {k: v for k, v in f['fields'].items() if k != '__RequestVerificationToken'}
                    assert public_fields(readback) == public_fields(form), f'{handler} readback differs'
        outcome = 'GETs and validation (no successful writes)' if read_only else 'GETs, validation and successful posts/readback'
        print(f'PASS {role} canonical/legacy {outcome} preserve panels')
        for asset in markup.assets:
            if '/css/site.css' in asset or '/js/inventory-tabs.js' in asset:
                status, headers, content = client.request(asset)
                assert status == 200 and len(content) > 100
                assert 'text/html' not in headers.get('Content-Type', '')
        print(f'PASS {role} served CSS and inventory JS')
    print('Network Inventory HTTP acceptance passed')


if __name__ == '__main__':
    parser = argparse.ArgumentParser()
    parser.add_argument('--base-url', default='http://127.0.0.1:5092')
    parser.add_argument('--read-only', action='store_true', help='Only reads, denied writes and invalid posts; safe against review data')
    parser.add_argument('--credentials-file', type=Path, required=True, help='Protected JSON with username/password per View/User/Administrator; never role-selects')
    args = parser.parse_args()
    run(args.base_url, args.read_only, json.loads(args.credentials_file.read_text()))
