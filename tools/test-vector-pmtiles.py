#!/usr/bin/env python3
"""Real Protomaps HTTP probe: explicitly disposable 5096 host only.
Fixture must be a real bounded extract supplied by the operator (not generated).
Saves cookie in mode 0600 for Chromium; never prints credentials/cookies.
"""
import argparse
import hashlib
import importlib.util
import json

from pathlib import Path
import urllib.request
credentials_spec = importlib.util.spec_from_file_location('probe_credentials', Path(__file__).with_name('probe_credentials.py'))
assert credentials_spec is not None and credentials_spec.loader is not None
credentials_helper = importlib.util.module_from_spec(credentials_spec)
credentials_spec.loader.exec_module(credentials_helper)
external_output_path = credentials_helper.external_output_path
read_admin_password = credentials_helper.read_admin_password
require_disposable_host = credentials_helper.require_disposable_host
write_private_json = credentials_helper.write_private_json

spec=importlib.util.spec_from_file_location('pm',Path(__file__).with_name('test-pmtiles.py'))
assert spec is not None and spec.loader is not None
pm=importlib.util.module_from_spec(spec); spec.loader.exec_module(pm)
def run(args):
    require_disposable_host(args.base_url, 'http://127.0.0.1:5096', args.disposable)
    args.cookie_file = external_output_path(args.cookie_file)
    admin_password = read_admin_password(args.admin_password_file)
    payload=args.fixture.read_bytes(); assert 127<len(payload)<20*1024*1024
    assert payload[:8]==b'PMTiles\x03' and payload[99]==1
    client=pm.Client(args.base_url); client.login('admin',admin_password)
    assert pm.upload(client,payload)[0]==302
    active=pm.source(client); assert active['id']==hashlib.sha256(payload).hexdigest() and active['tileType']=='MVT'
    status,headers,data=pm.raw(client,f"/map-data/{active['id']}.pmtiles",headers={'Range':'bytes=0-126'})
    assert status==206 and data==payload[:127]
    for bad in (pm.fixture()[:10],bytes(bytearray(pm.fixture())[:99])+b'\x01'+pm.fixture()[100:]):
        assert pm.upload(client,bad)[0]==200 and pm.source(client)==active
    cookie=next(c for h in client.opener.handlers if isinstance(h,urllib.request.HTTPCookieProcessor) for c in h.cookiejar if c.name=='Argus.Session.v2')
    write_private_json(args.cookie_file, {'name':cookie.name,'value':cookie.value})
    print(json.dumps({'result':'PASS','fixtureBytes':len(payload),'archiveId':active['id'],'checks':['real MVT upload and activation readback','authenticated HTTP 206 header read','invalid/schema rejection preserves real archive']},indent=2))
if __name__=='__main__':
    p=argparse.ArgumentParser(description=__doc__);p.add_argument('--disposable',action='store_true');p.add_argument('--base-url',default='http://127.0.0.1:5096');p.add_argument('--fixture',type=Path,required=True);p.add_argument('--cookie-file',type=Path,required=True);p.add_argument('--admin-password-file',type=Path,required=True,help='Protected administrator password outside the repository; no default');run(p.parse_args())
