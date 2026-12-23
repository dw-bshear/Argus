#!/usr/bin/env python3
"""Real Program/Razor/auth/antiforgery acceptance; creates its own disposable host.
No persistent lab, SQL configuration or credential files are used.
"""
import importlib.util
import http.cookiejar
from html.parser import HTMLParser
import json
import os
from pathlib import Path
import secrets
import socket
import subprocess
import tempfile
import time
import urllib.request
from typing import Any

ROOT = Path(__file__).resolve().parents[1]
spec = importlib.util.spec_from_file_location('inventory', ROOT/'tools/test-network-inventory.py')
assert spec is not None and spec.loader is not None
inventory = importlib.util.module_from_spec(spec)
spec.loader.exec_module(inventory)
Client, Markup = inventory.Client, inventory.Markup


class SettingsPanels(HTMLParser):
    """Track form ownership in the actual rendered tab-panel hierarchy."""
    def __init__(self, body):
        super().__init__()
        self.stack = []
        self.forms = {}
        self.tabs = []
        self.notes = []
        self.disclosures = []
        self.feed(body)

    def handle_starttag(self, tag, attrs):
        attrs = dict(attrs)
        panel = attrs.get('id') if 'data-settings-panel' in attrs else (self.stack[-1][1] if self.stack else None)
        if 'data-settings-tab' in attrs:
            self.tabs.append(attrs['data-settings-tab'])
        if 'data-settings-panel' in attrs:
            self.forms[panel] = []
        if tag == 'form' and panel:
            self.forms[panel].append(attrs.get('action', ''))
        if tag == 'details' and panel:
            self.disclosures.append(attrs)
        if tag in {'p','li'} and panel and not any(item[0] == 'details' for item in self.stack):
            note = {'panel':panel, 'tag':tag, 'role':attrs.get('role'), 'classes':attrs.get('class',''), 'text':[]}
            self.notes.append(note)
            attrs['_note'] = note
        if tag not in {'area','base','br','col','embed','hr','img','input','link','meta','param','source','track','wbr'}:
            self.stack.append((tag, panel, attrs))

    def handle_data(self, data):
        for _, _, attrs in reversed(self.stack):
            if '_note' in attrs:
                attrs['_note']['text'].append(data)
                break

    def handle_endtag(self, tag):
        for i in range(len(self.stack)-1, -1, -1):
            if self.stack[i][0] == tag:
                del self.stack[i:]
                break


class LocationPickers(HTMLParser):
    """Keep repeated location checkbox values scoped to their actual view form."""
    def __init__(self, body):
        super().__init__()
        self.by_id: dict[str, dict[str, Any]] = {}
        self.current: dict[str, Any] | None = None
        self.feed(body)

    def handle_starttag(self, tag, attrs):
        attrs = dict(attrs)
        if tag == 'form':
            self.current = {'attrs':attrs, 'id':None, 'all':{}, 'picker':None, 'locations':[], 'select':False}
        if self.current is None:
            return
        if tag == 'input':
            if attrs.get('name') == 'viewId':
                self.current['id'] = attrs['value']
            elif attrs.get('name') == 'allLocations':
                self.current['all'] = attrs
            elif attrs.get('name') == 'locationIds':
                self.current['locations'].append(attrs)
        if tag == 'fieldset' and 'data-location-picker' in attrs:
            self.current['picker'] = attrs
        if tag == 'select' and attrs.get('name') == 'locationIds':
            self.current['select'] = True

    def handle_endtag(self, tag):
        if tag == 'form' and self.current is not None:
            # Delete forms share view IDs; retain the actual edit form only.
            if self.current['id'] and 'handler=SaveMonitoring' in self.current['attrs'].get('action',''):
                self.by_id[self.current['id']] = self.current
            self.current = None


def run(base, password, temp):
    admin = Client(base)
    assert admin.request('/')[0] == 302
    admin.login('admin', password)

    panels = SettingsPanels(admin.request('/Admin/Settings')[2])
    assert panels.tabs == ['settings-general','settings-dashboards','settings-maps','settings-integration','settings-users']
    assert any('handler=SaveBanner' in action for action in panels.forms['settings-general'])
    assert all('handler=SaveMonitoring' not in action and 'handler=SaveViewRules' not in action for action in panels.forms['settings-general'])
    for panel in ('settings-dashboards','settings-maps'):
        assert any('handler=SaveMonitoring' in action for action in panels.forms[panel])
        assert all('handler=SaveViewRules' not in action for action in panels.forms[panel])
        assert all('handler=SaveBanner' not in action for action in panels.forms[panel])
    assert 'Login defaults' not in admin.request('/Admin/Settings')[2]
    print('PASS authenticated Settings: Banners in General, Dashboard/Map panels without login-default forms')

    access_lines = [
        'View — View permitted dashboards and maps.',
        'User — Same viewing access as View; no administrative access.',
        'Administrator — Access all dashboards and maps; manage inventory, settings and users.'
    ]
    visible_user_notes = [' '.join(' '.join(note['text']).split()) for note in panels.notes if note['panel']=='settings-users' and note['tag']=='p']
    for line in access_lines:
        assert visible_user_notes.count(line)==1, ('Missing/duplicated visible access description',line)
    print('PASS User Management: three separate concise access-level descriptions visible without opening Help')

    assert any(item.get('id') == 'sync-history' for item in panels.disclosures), 'Sync history must be collapsed'
    assert any(item.get('id') == 'settings-users-help' for item in panels.disclosures), 'Access guidance must be collapsed'
    assert all('open' not in item for item in panels.disclosures), 'Optional Settings guidance must start closed'
    for note in panels.notes:
        text = ' '.join(' '.join(note['text']).split())
        if not text or note['role'] in {'status','alert'} or 'text-danger' in note['classes']:
            continue
        assert note['tag'] != 'li', ('Role instructions must be in Help', text)
        assert len(text.split()) <= 18, ('Excess default-visible Settings prose',note['panel'],text)
    print('PASS compact Settings: optional guidance/history collapsed, access descriptions and other visible notes concise')

    sql_markup = admin.request('/Admin/Settings')[2]
    assert 'Windows service identity (including gMSA)' in sql_markup
    assert 'data-windows-sql-help' in sql_markup and 'Windows manages the password' in sql_markup
    assert 'name="gmsaAccount"' not in sql_markup and 'name="gmsaPassword"' not in sql_markup
    sql_form = next(f for f in Markup(sql_markup).forms if 'handler=SaveDatabase' in f['action'])
    status, _, denied = admin.request('/Admin/Settings?handler=TestDatabase', {
        '__RequestVerificationToken': sql_form['fields']['__RequestVerificationToken'],
        'database.Server':'not-approved.example.test', 'database.Database':'Argus', 'database.Authentication':'Windows'
    })
    assert status == 200 and 'not host-approved' in denied
    assert 'data-settings-initial-panel="settings-general"' in denied
    print('PASS rendered gMSA option/help and integrated-mode unapproved-server denial before connection')

    def settings():
        status, _, body = admin.request('/Admin/Settings')
        assert status == 200, status
        return Markup(body)

    def form(handler, view_id=None):
        return next(f for f in settings().forms if 'handler='+handler in f['action'] and
                    (view_id is None or f['fields'].get('viewId') == view_id))

    def post(handler, fields, view_id=None, expected=302):
        f = form(handler, view_id)
        fields = dict(fields, __RequestVerificationToken=f['fields']['__RequestVerificationToken'])
        if 'revision' not in fields:
            fields['revision'] = f['fields']['revision']
        kind = fields.get('kind') or (form('SaveMonitoring', fields['viewId'])['fields'].get('kind') if fields.get('viewId') else f['fields'].get('kind'))
        panel = {'Dashboard':'settings-dashboards','Map':'settings-maps'}.get(kind, 'settings-general')
        result = admin.request('/Admin/Settings?handler='+handler, fields)
        assert result[0] == expected, (handler, result[0], Markup(result[2]).forms[0]['action'] if result[0] == 200 else '')
        if expected == 302:
            assert result[1]['Location'].endswith('#'+panel), (handler, result[1]['Location'], panel)
            assert admin.request(result[1]['Location'])[0] == 200
        else:
            assert 'data-settings-initial-panel="'+panel+'"' in result[2]
            assert 'data-settings-force-panel="true"' in result[2]
        return result

    pickers = LocationPickers(admin.request('/Admin/Settings')[2]).by_id
    dashboard = pickers['default-dashboard']
    assert dashboard['picker'] is not None and 'hidden' in dashboard['picker']
    assert 'checked' in dashboard['all'] and dashboard['all']['aria-expanded'] == 'false'
    assert dashboard['all']['aria-controls'] == dashboard['picker']['id']
    assert not dashboard['select'] and len(dashboard['locations']) >= 2
    assert all(item['type'] == 'checkbox' and 'disabled' not in item for item in dashboard['locations'])
    assert pickers['default-map']['select'] and pickers['default-map']['picker'] is None
    selected_ids = [item['value'] for item in dashboard['locations'][:2]]

    def save_dashboard_locations(all_locations, ids):
        current = form('SaveMonitoring', 'default-dashboard')['fields']
        fields = [(key,value) for key,value in current.items() if key not in {'allLocations','locationIds'}]
        if all_locations:
            fields.append(('allLocations','true'))
        fields.extend(('locationIds', value) for value in ids)
        status, headers, _ = admin.request('/Admin/Settings?handler=SaveMonitoring', fields)
        assert status == 302 and headers['Location'].endswith('#settings-dashboards')
        saved = LocationPickers(admin.request('/Admin/Settings')[2]).by_id['default-dashboard']
        assert ('hidden' in saved['picker']) == all_locations
        assert ('checked' in saved['all']) == all_locations
        assert saved['all']['aria-expanded'] == str(not all_locations).lower()
        assert {item['value'] for item in saved['locations'] if 'checked' in item} == set(ids)
        return saved

    save_dashboard_locations(False, selected_ids)
    save_dashboard_locations(True, selected_ids)
    save_dashboard_locations(False, selected_ids)
    save_dashboard_locations(False, [])
    assert 'class="location-card ' not in admin.request('/?view=default-dashboard')[2]
    save_dashboard_locations(True, [])
    print('PASS default Dashboard checkbox POSTs/readback: multiple/empty selection, hidden all-mode, reload and retained picks')

    post('SaveBanner', dict(enabled='true', bannerText='<mark>OPERATIONS</mark>', background='yellow', foreground='black'))
    html = admin.request('/')[2]
    assert 'has-view-banner' in html and '&lt;mark&gt;OPERATIONS&lt;/mark&gt;' in html
    assert '<mark>OPERATIONS</mark>' not in html
    assert 'has-view-banner' not in admin.request('/Admin/Settings')[2]
    for asset in ('/css/monitoring-views.css', '/js/monitoring-views.js'):
        status, headers, content = admin.request(asset)
        assert status == 200 and len(content)>500 and 'text/html' not in headers.get('Content-Type','')
    # A new login must use configured defaults, not an old tab's remembered view.
    jar = next(h.cookiejar for h in admin.opener.handlers if isinstance(h, urllib.request.HTTPCookieProcessor))
    for kind in ('Dashboard', 'Map'):
        jar.set_cookie(http.cookiejar.Cookie(0, 'Argus.Selected.'+kind, 'remembered-before-login', None, False, '127.0.0.1', False, False, '/', True, False, None, True, None, None, {}))
    admin.login('admin', password)
    assert all(not c.name.startswith('Argus.Selected.') for c in jar), 'Successful sign-in must reset Dashboard/Map selections'
    print('PASS real banner save/readback, encoded text, Dashboard/Map-only placement and served assets')

    # Create via the actual binder; independent forms may not require unrelated fields.
    for kind in ('Dashboard','Map'):
        post('SaveMonitoring',dict(kind=kind,viewName='Public '+kind,bannerMode='inherit'))
        post('SaveMonitoring',dict(kind=kind,viewName='Private '+kind,bannerMode='inherit'))
    views={f['fields']['viewName']:f['fields']['viewId'] for f in settings().forms if 'handler=SaveMonitoring' in f['action'] and 'viewId' in f['fields']}
    assert len(views)==6
    # Use stable location IDs from the actual Settings selector, never name matching.
    html=admin.request('/Admin/Settings')[2]
    import re
    location_match=re.search(r'<select name="locationIds"[^>]*>\s*<option value="(\d+)"[^>]*>([^<]+)',html)
    assert location_match is not None
    location_id=location_match.group(1)
    selected_location=location_match.group(2).strip()
    for kind in ('Dashboard','Map'):
        vid=views['Public '+kind]
        post('SaveMonitoring',dict(viewId=vid,viewName='Public '+kind,everyone='true',locationIds=location_id,bannerMode='override',enabled='false'),vid)
        f=form('SaveMonitoring',vid)
        assert f['fields'].get('locationIds') == location_id and 'allLocations' not in f['fields']
        assert f['fields']['bannerMode']=='override' and 'enabled' not in f['fields']
    # Restrict installed defaults explicitly; administrators still see them.
    for vid in ('default-dashboard','default-map'):
        f=form('SaveMonitoring',vid)['fields']
        post('SaveMonitoring',dict(viewId=vid,viewName=f['viewName'],allLocations='true',bannerMode='inherit'),vid)
    for kind in ('Dashboard','Map'):
        vid=views['Private '+kind]
        path=('/Map' if kind=='Map' else '/')+'?view='+vid
        assert admin.request(path)[0]==200
    # Create a local reader and exercise actual endpoint authorization.
    user='monitoring-fixture'; user_password=secrets.token_urlsafe(24)
    f=form('CreateUser')
    status, _, _=admin.request('/Admin/Settings?handler=CreateUser',dict(username=user,displayName=user,roleId='1',password=user_password,__RequestVerificationToken=f['fields']['__RequestVerificationToken']))
    assert status==302
    reader=Client(base); reader.login(user,user_password)
    for kind in ('Dashboard','Map'):
        public=views['Public '+kind]; private=views['Private '+kind]
        path='/Map' if kind=='Map' else '/'
        status, _, body=reader.request(path+'?view='+public)
        assert status==200
        if kind=='Dashboard':
            assert selected_location in body
        assert private not in body and 'has-view-banner' not in body
        assert 'selected="selected"' in body
        assert public in reader.request(path)[2], 'Independent selection retained'
        for vid in (private, 'default-map' if kind=='Map' else 'default-dashboard', 'unknown'):
            status, headers, body=reader.request(path+'?view='+vid)
            assert status==302 and '/AccessDenied' in headers['Location']
            assert selected_location not in body
    public_map=views['Public Map']
    status,_,feed=reader.request('/api/map/locations?view='+public_map)
    assert status==200
    locations=json.loads(feed)['locations']; assert len(locations)==1 and locations[0]['name']==selected_location
    assert len(json.loads(reader.request('/api/map/locations')[2])['locations'])==1
    for vid in (views['Private Map'],'default-map',views['Public Dashboard'],'unknown'):
        status, headers, body=reader.request('/api/map/locations?view='+vid)
        assert status==302 and '/AccessDenied' in headers['Location'] and selected_location not in body
    token=next(f['fields']['__RequestVerificationToken'] for f in Markup(reader.request('/')[2]).forms if '__RequestVerificationToken' in f['fields'])
    for handler in ('SaveMonitoring','DeleteMonitoring','SaveBanner','SaveViewRules'):
        status, headers, _=reader.request('/Admin/Settings?handler='+handler,dict(__RequestVerificationToken=token))
        assert status==302 and '/AccessDenied' in headers['Location']
    print('PASS view CRUD, stable location assignment, admin-all access, independent remembered choices, direct URL and data endpoint denial')
    def assert_menu(client, dashboard, maps, administrator=False):
        body=client.request('/Account/Password')[2]
        menu=re.search(r'id="argusNav"[\s\S]*?</nav>',body)
        assert menu is not None
        for path, visible in [('/',dashboard),('/Map',maps),('/Inventory',administrator),('/Admin/Settings',administrator),('/Admin/MapTiles',administrator),('/Account/Password',True)]:
            assert ('href="'+path+'"' in menu.group()) == visible, (path,visible)
        assert 'Sign out' in menu.group()

    assert_menu(reader,True,True)
    for kind, dashboard, maps in [('Map',True,False),('Dashboard',False,False)]:
        vid=views['Public '+kind]
        fields=dict(form('SaveMonitoring',vid)['fields'])
        fields.pop('everyone',None)
        post('SaveMonitoring',fields,vid)
        assert_menu(reader,dashboard,maps)
        assert_menu(admin,True,True,administrator=True)
        status,headers,_=reader.request('/Map' if kind=='Map' else '/')
        assert status==302 and '/AccessDenied' in headers['Location']
        if kind=='Map':
            dashboard_body=reader.request('/')[2]
            assert '>Open map</a>' not in dashboard_body and 'href="/Map"' not in dashboard_body
            for route in ('/Map?view='+public_map,'/api/map/locations','/api/map/locations?view='+public_map):
                status,headers,denied=reader.request(route)
                assert status==302 and '/AccessDenied' in headers['Location']
                assert selected_location not in denied
    for kind in ('Dashboard','Map'):
        vid=views['Public '+kind]
        fields=dict(form('SaveMonitoring',vid)['fields'],everyone='true')
        post('SaveMonitoring',fields,vid)
    assert_menu(reader,True,True)
    print('PASS actual local-reader/admin menus track visibility changes; unauthorized routes remain denied')
    post('SaveMonitoring',dict(kind='Dashboard',viewName='Alternate Dashboard',everyone='true',allLocations='true',bannerMode='override'))
    alternate=next(f['fields']['viewId'] for f in settings().forms if f['fields'].get('viewName')=='Alternate Dashboard')
    public_dashboard=views['Public Dashboard']
    all_count=admin.request('/?view=default-dashboard')[2].count('class="location-card ')
    assert all_count > 1
    for chosen in (public_dashboard,alternate,public_dashboard):
        status,_,body=reader.request('/?'+urllib.parse.urlencode({'view':chosen}))
        assert status==200
        selector=re.search(r'<form\b[^>]*class="monitoring-view-selector"[^>]*>[\s\S]*?</form>',body)
        assert selector is not None
        selector=selector.group()
        assert 'data-auto-open="true"' in selector and 'method="get"' in selector
        assert set(re.findall(r'<option value="([^"]+)"',selector))=={public_dashboard,alternate}
        assert '<noscript>' in selector
        assert '<button' not in re.sub(r'<noscript>[\s\S]*?</noscript>','',selector)
        assert next(f['fields']['view'] for f in Markup(body).forms if 'view' in f['fields'])==chosen
        assert 'hero-panel' not in body and 'hero-metrics' not in body and '<h1>Dashboard</h1>' not in body
        assert '>Open map</a>' not in body
        assert '<h1 class="h2">WAN locations</h1>' in body, 'WAN locations heading missing'
        scripts=re.findall(r'<script[^>]*src="([^"]+)"',body)
        controller=next((src for src in scripts if src.startswith('/js/monitoring-views') and '.js' in src),None)
        assert controller is not None, ('Dashboard controller missing',scripts)
        assert reader.request(controller)[2]==(ROOT/'Argus.Web/wwwroot/js/monitoring-views.js').read_text()
        assert body.count('class="location-card ')==(1 if chosen==public_dashboard else all_count)
        assert next(f['fields']['view'] for f in Markup(reader.request('/')[2]).forms if 'view' in f['fields'])==chosen
    map_match=re.search(r'<form\b[^>]*class="monitoring-view-selector"[^>]*>[\s\S]*?</form>',reader.request('/Map')[2])
    assert map_match is not None
    map_selector=map_match.group()
    assert 'data-auto-open="false"' in map_selector and '>Open</button>' in map_selector
    print('PASS streamlined Dashboard: permitted choices only, GET selection/scoping/remembering, no summary boxes or normal Open button; Map unchanged')
    # Stale forms and invalid inputs must not alter saved state.
    stale=form('SaveBanner')['fields']['revision']
    post('SaveBanner',dict(enabled='true',bannerText='CURRENT',background='blue',foreground='white'))
    post('SaveBanner',dict(revision=stale,enabled='true',bannerText='STALE',background='blue',foreground='white'),expected=200)
    assert form('SaveBanner')['fields']['bannerText']=='CURRENT'
    post('SaveBanner',dict(enabled='true',bannerText='BAD',background='url(evil)',foreground='white'),expected=200)
    assert form('SaveBanner')['fields']['bannerText']=='CURRENT'
    post('DeleteMonitoring',dict(viewId='default-map'),expected=200)
    vid=views['Private Map']; post('DeleteMonitoring',dict(viewId=vid))
    assert not any(f['fields'].get('viewId')==vid for f in settings().forms)
    assert admin.request('/Map?view='+vid)[0]==302
    print('PASS stale revision/invalid palette/default deletion rejected, named-view deletion persisted')
    if chrome := os.environ.get('ARGUS_TEST_CHROME'):
        jar=next(h.cookiejar for h in admin.opener.handlers if isinstance(h,urllib.request.HTTPCookieProcessor))
        cookie_file=temp/'browser-cookie.json'
        with os.fdopen(os.open(cookie_file,os.O_WRONLY|os.O_CREAT|os.O_EXCL,0o600),'w') as handle:
            json.dump([dict(name=c.name,value=c.value,path=c.path,httpOnly=True,sameSite='Lax') for c in jar],handle)
        artifacts=os.environ.get('ARGUS_TEST_ARTIFACT_DIR',str(temp/'screenshots'))
        subprocess.run(['node',str(ROOT/'tools/test-monitoring-views-browser.mjs'),chrome,base,str(cookie_file),artifacts],check=True,timeout=120)


if __name__ == '__main__':
    with tempfile.TemporaryDirectory(prefix='argus-monitoring-',dir=os.environ['TMPDIR']) as temp:
        temp=Path(temp)
        with socket.socket() as sock:
            sock.bind(('127.0.0.1',0)); port=sock.getsockname()[1]
        password=secrets.token_urlsafe(24)
        env={k:v for k,v in os.environ.items() if not k.startswith(('ConnectionStrings__','Authentication__','SolarWinds__','Database__','Demo__','MapData__'))}
        env.update(ASPNETCORE_ENVIRONMENT='Development',DOTNET_ENVIRONMENT='Development')
        binary=ROOT/'Argus.Web/bin/Debug/net9.0/Argus.Web.dll'
        with (temp/'host.log').open('w') as log:
            proc=subprocess.Popen(['dotnet',str(binary),'--urls',f'http://127.0.0.1:{port}', '--contentRoot',str(ROOT/'Argus.Web'),
                '--ConnectionStrings:DefaultConnection=', '--ConnectionStrings:DefaultConnectionFile=',
                '--Authentication:WindowsEnabled=false','--Authentication:InitialAdminPassword='+password,
                '--Authentication:KeyRingPath='+str(temp/'keys'),'--MapData:StoragePath='+str(temp/'maps'),'--SolarWinds:Enabled=false'],env=env,stdout=log,stderr=log)
            try:
                base=f'http://127.0.0.1:{port}'
                for _ in range(100):
                    if proc.poll() is not None: raise RuntimeError('Disposable host failed to start')
                    try:
                        if Client(base).request('/LocalLogin')[0]==200: break
                    except OSError: pass
                    time.sleep(.1)
                run(base,password,temp)
            finally:
                proc.terminate()
                try: proc.wait(timeout=15)
                except subprocess.TimeoutExpired: proc.kill(); proc.wait(timeout=5)
        print('Disposable actual-host monitoring acceptance passed; host stopped.')
