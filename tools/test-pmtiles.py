#!/usr/bin/env python3
"""Real HTTP acceptance probe for an explicitly disposable loopback PMTiles host.
Produces a genuine bounded PMTiles v3/PNG test archive, not geographic map data.
No secrets in output. Requires only Python stdlib. Never targets the live lab.
"""
import argparse
import hashlib
import importlib.util
import json

from pathlib import Path
import struct
import urllib.error
import urllib.parse
import urllib.request
import zlib
credentials_spec = importlib.util.spec_from_file_location('probe_credentials', Path(__file__).with_name('probe_credentials.py'))
assert credentials_spec is not None and credentials_spec.loader is not None
credentials_helper = importlib.util.module_from_spec(credentials_spec)
credentials_spec.loader.exec_module(credentials_helper)
external_output_path = credentials_helper.external_output_path
read_admin_password = credentials_helper.read_admin_password
require_disposable_host = credentials_helper.require_disposable_host
write_private_json = credentials_helper.write_private_json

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
    require_disposable_host(args.base_url, 'http://127.0.0.1:5094', args.disposable)
    if args.browser_cookie_file:
        args.browser_cookie_file = external_output_path(args.browser_cookie_file)
    admin_password = read_admin_password(args.admin_password_file)
    anonymous=Client(args.base_url)
    for path in ('/Admin/MapTiles','/api/map/source','/map-data/'+'0'*64+'.pmtiles'):
        status,headers,_=raw(anonymous,path); assert status==302 and '/Login' in headers['Location']
    admin=Client(args.base_url); admin.login('admin',admin_password)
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
            status,headers,_=user.request('/Admin/MapTiles?handler='+handler,{'__RequestVerificationToken':token(user,'/')}); assert status==302 and '/AccessDenied' in headers['Location']
        assert source(admin)==active
    print('PASS View/User range reads; admin upload and fallback handlers denied; active version unchanged')
    # Capture only the disposable admin session for the optional actual browser probe.
    if args.browser_cookie_file:
        cookie=next(c for handler in admin.opener.handlers if isinstance(handler,urllib.request.HTTPCookieProcessor) for c in handler.cookiejar if c.name=='Argus.Session.v2')
        write_private_json(args.browser_cookie_file, {'name':cookie.name,'value':cookie.value})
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
    parser.add_argument('--admin-password-file',type=Path,required=True,help='Protected administrator password outside the repository; no default')
    run(parser.parse_args())
