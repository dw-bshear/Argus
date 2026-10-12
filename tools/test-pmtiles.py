#!/usr/bin/env python3
"""Real HTTP acceptance probe for an explicitly disposable loopback PMTiles host.
Produces a genuine bounded PMTiles v3/PNG test archive, not geographic map data.
No secrets in output. Requires only Python stdlib. Never targets the live lab.
"""
import argparse
import hashlib
import importlib.util
import json
import os
from pathlib import Path
import struct
import urllib.error
import urllib.parse
import urllib.request
import zlib

spec = importlib.util.spec_from_file_location('inventory', Path(__file__).with_name('test-network-inventory.py'))
assert spec is not None and spec.loader is not None
inventory = importlib.util.module_from_spec(spec)
spec.loader.exec_module(inventory)
Client, Markup = inventory.Client, inventory.Markup

def fixture():
    def chunk(kind, content):
        return struct.pack('>I', len(content)) + kind + content + struct.pack('>I', zlib.crc32(kind + content))
    # A conspicuous green checkerboard, not a basemap or a user archive.
    rows = b''.join(b'\x00' + b''.join(bytes((24, 180 if (x//32+y//32)%2 else 110, 90)) for x in range(256)) for y in range(256))
    png = b'\x89PNG\r\n\x1a\n' + chunk(b'IHDR', struct.pack('>IIBBBBB', 256,256,8,2,0,0,0)) + chunk(b'IDAT', zlib.compress(rows)) + chunk(b'IEND', b'')
    def varint(n):
        result=bytearray()
        while n>127: result.append((n&127)|128); n>>=7
        result.append(n); return bytes(result)
    root = b'\x01\x00\x01' + varint(len(png)) + b'\x01'
    metadata = json.dumps({'name':'Argus test fixture only', 'attribution':'Test fixture <img src=x onerror=alert(1)>'}).encode()
    header=bytearray(127); header[:8]=b'PMTiles\x03'
    numbers=(127,len(root),127+len(root),len(metadata),127+len(root)+len(metadata),0,127+len(root)+len(metadata),len(png),1,1,1)
    for offset,n in zip(range(8,96,8),numbers): struct.pack_into('<Q',header,offset,n)
    header[96:102]=bytes((1,1,1,2,0,0))
    struct.pack_into('<iiii',header,102,-1800000000,-850000000,1800000000,850000000)
    return bytes(header)+root+metadata+png

def raw(client,path,data=None,headers=None,method=None):
    try: response=client.opener.open(urllib.request.Request(client.base+path,data=data,headers=headers or {},method=method),timeout=30)
    except urllib.error.HTTPError as error: response=error
    return response.status,response.headers,response.read()

def token(client,path='/Admin/MapTiles'):
    status,_,html=client.request(path); assert status==200
    return next(f['fields']['__RequestVerificationToken'] for f in Markup(html).forms if '__RequestVerificationToken' in f['fields'])

def upload(client,payload,name='test.pmtiles',csrf=True):
    boundary='ArgusPmTilesAcceptanceBoundary'
    parts=[]
    if csrf: parts.append(f'--{boundary}\r\nContent-Disposition: form-data; name="__RequestVerificationToken"\r\n\r\n{token(client)}\r\n'.encode())
    parts.append(f'--{boundary}\r\nContent-Disposition: form-data; name="PmTilesPackage"; filename="{name}"\r\nContent-Type: application/octet-stream\r\n\r\n'.encode()+payload+b'\r\n')
    parts.append(f'--{boundary}--\r\n'.encode())
    return raw(client,'/Admin/MapTiles?handler=PmTiles',b''.join(parts),{'Content-Type':'multipart/form-data; boundary='+boundary})

def source(client):
    status,_,data=raw(client,'/api/map/source'); assert status==200; return json.loads(data)

def run(args):
    assert args.disposable and args.base_url=='http://127.0.0.1:5094', 'Only disposable loopback staging :5094 is permitted'
    anonymous=Client(args.base_url)
    for path in ('/Admin/MapTiles','/api/map/source','/map-data/'+'0'*64+'.pmtiles'):
        status,headers,_=raw(anonymous,path); assert status==302 and '/Login' in headers['Location']
    admin=Client(args.base_url); admin.login('admin','password1234')
    assert source(admin) is None, 'Probe requires clean disposable map storage'
    payload=fixture(); digest=hashlib.sha256(payload).hexdigest()
    assert upload(admin,payload,csrf=False)[0]==400
    assert upload(admin,payload)[0]==302
    active=source(admin); assert active['id']==digest and active['tileType']=='PNG' and active['minZoom']==active['maxZoom']==0
    path=f'/map-data/{digest}.pmtiles'
    status,h,data=raw(admin,path); assert status==200 and data==payload and h['Content-Type']=='application/vnd.pmtiles' and h['X-Content-Type-Options']=='nosniff'
    etag=h['ETag']; assert etag=='"'+digest+'"'
    for request_range,expected in [('bytes=0-126',payload[:127]),('bytes=-16',payload[-16:]),('bytes=127-',payload[127:])]:
        status,h,data=raw(admin,path,headers={'Range':request_range}); assert status==206 and data==expected and h['Accept-Ranges']=='bytes' and h['Content-Range'].endswith('/'+str(len(payload)))
    assert raw(admin,path,headers={'Range':f'bytes={len(payload)}-'})[0]==416
    status,h,data=raw(admin,path,method='HEAD'); assert status==200 and not data and int(h['Content-Length'])==len(payload)
    assert raw(admin,path,headers={'If-None-Match':etag})[0]==304
    assert raw(admin,path,headers={'Range':'bytes=0-126','If-Range':'"stale"'})[0]==200
    assert raw(admin,'/map-data/not-a-valid-id.pmtiles')[0]==404
    assert raw(admin,'/map-data/%2e%2e%2factive.json.pmtiles')[0]==404
    print('PASS anonymous protection; antiforgery; real upload/readback; full/HEAD/206/suffix/open-ended/416/304/If-Range; traversal rejection')
    for bad,name in [(b'not a PMTiles archive'*20,'bad.pmtiles'),(payload,'bad.zip')]:
        status,_,body=upload(admin,bad,name); assert status==200 and b'field-validation-error' in body
        assert source(admin)==active
    vector=bytearray(payload); vector[99]=1
    status,_,body=upload(admin,bytes(vector)); assert status==200 and b'Protomaps Basemap v4 schema' in body and source(admin)==active
    status,_,_=upload(admin,b'x'*(2*1024*1024)); assert status in (200,400,413) and source(admin)==active, 'Probe host must use a small configured upload cap'
    print('PASS invalid/extension/vector/over-limit rejection preserves the previous map')
    t=token(admin,'/Admin/Settings')
    for name,role in [('pmtiles-view-fixture',1),('pmtiles-user-fixture',2)]:
        status,_,_=admin.request('/Admin/Settings?handler=CreateUser',{'__RequestVerificationToken':t,'username':name,'displayName':name,'roleId':role,'password':'testpassword1234'}); assert status==302
        user=Client(args.base_url); user.login(name,'testpassword1234')
        assert raw(user,path,headers={'Range':'bytes=0-126'})[0]==206
        status,headers,_=raw(user,'/Admin/MapTiles'); assert status==302 and '/AccessDenied' in headers['Location']
        for handler in ('PmTiles','RasterZip'):
            status,headers,_=user.request('/Admin/MapTiles?handler='+handler,{'__RequestVerificationToken':token(user,'/Inventory')}); assert status==302 and '/AccessDenied' in headers['Location']
        assert source(admin)==active
    print('PASS View/User range reads; admin upload and fallback handlers denied; active version unchanged')
    # Capture only the disposable admin session for the optional actual browser probe.
    if args.browser_cookie_file:
        cookie=next(c for handler in admin.opener.handlers if isinstance(handler,urllib.request.HTTPCookieProcessor) for c in handler.cookiejar if c.name=='Argus.Session.v2')
        args.browser_cookie_file.parent.mkdir(parents=True,exist_ok=True)
        with os.fdopen(os.open(args.browser_cookie_file,os.O_WRONLY|os.O_CREAT|os.O_TRUNC,0o600),'w') as f: json.dump({'name':cookie.name,'value':cookie.value},f)
        args.browser_cookie_file.with_suffix('.pmtiles').write_bytes(payload)
    if not args.leave_active:
        assert admin.request('/Admin/MapTiles?handler=RasterZip',{'__RequestVerificationToken':token(admin)})[0]==302
        assert source(admin) is None and raw(admin,path,headers={'Range':'bytes=0-126'})[0]==206
        print('PASS ZIP fallback activation/readback retains the old immutable archive')
    print('PMTiles HTTP acceptance complete; fixture is a generated valid z0 checkerboard, not user map data')

if __name__=='__main__':
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--base-url',default='http://127.0.0.1:5094'); parser.add_argument('--disposable',action='store_true')
    parser.add_argument('--browser-cookie-file',type=Path); parser.add_argument('--leave-active',action='store_true')
    run(parser.parse_args())
