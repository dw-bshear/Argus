#!/usr/bin/env python3
"""Real Protomaps HTTP probe: explicitly disposable 5096 host only.
Fixture must be a real bounded extract supplied by the operator (not generated).
Saves cookie in mode 0600 for Chromium; never prints credentials/cookies.
"""
import argparse
import hashlib
import importlib.util
import json
import os
from pathlib import Path
import urllib.request

spec=importlib.util.spec_from_file_location('pm',Path(__file__).with_name('test-pmtiles.py'))
assert spec is not None and spec.loader is not None
pm=importlib.util.module_from_spec(spec); spec.loader.exec_module(pm)
def run(args):
    assert args.disposable and args.base_url=='http://127.0.0.1:5096'
    payload=args.fixture.read_bytes(); assert 127<len(payload)<20*1024*1024
    assert payload[:8]==b'PMTiles\x03' and payload[99]==1
    client=pm.Client(args.base_url); client.login('admin','password1234')
    assert pm.upload(client,payload)[0]==302
    active=pm.source(client); assert active['id']==hashlib.sha256(payload).hexdigest() and active['tileType']=='MVT'
    status,headers,data=pm.raw(client,f"/map-data/{active['id']}.pmtiles",headers={'Range':'bytes=0-126'})
    assert status==206 and data==payload[:127]
    for bad in (pm.fixture()[:10],bytes(bytearray(pm.fixture())[:99])+b'\x01'+pm.fixture()[100:]):
        assert pm.upload(client,bad)[0]==200 and pm.source(client)==active
    cookie=next(c for h in client.opener.handlers if isinstance(h,urllib.request.HTTPCookieProcessor) for c in h.cookiejar if c.name=='Argus.Session.v2')
    with os.fdopen(os.open(args.cookie_file,os.O_WRONLY|os.O_CREAT|os.O_TRUNC,0o600),'w') as f:
        json.dump({'name':cookie.name,'value':cookie.value},f)
    print(json.dumps({'result':'PASS','fixtureBytes':len(payload),'archiveId':active['id'],'checks':['real MVT upload and activation readback','authenticated HTTP 206 header read','invalid/schema rejection preserves real archive']},indent=2))
if __name__=='__main__':
    p=argparse.ArgumentParser(description=__doc__);p.add_argument('--disposable',action='store_true');p.add_argument('--base-url',default='http://127.0.0.1:5096');p.add_argument('--fixture',type=Path,required=True);p.add_argument('--cookie-file',type=Path,required=True);run(p.parse_args())
