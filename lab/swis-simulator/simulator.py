#!/usr/bin/env python3
"""Private lab SWIS-shaped simulator. Synthetic data; never contacts network devices."""
import argparse
import base64
from datetime import datetime, timezone
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
import hmac
import json
import os
from pathlib import Path
import secrets
import ssl
import threading
from urllib.parse import urlsplit

QUERY = 'SELECT NodeID, Caption, IPAddress, Status, Vendor, MachineType, LastSync FROM Orion.Nodes'
QUERY_PATH = '/SolarWinds/InformationService/v3/Json/Query'
SCENARIOS = ('mixed', 'healthy', 'site-outage', 'recovery', 'unknown', 'unmanaged', 'cycling', 'api-down', 'auth-failure')
# Approximate city centers, not actual customer/network locations.
SITES = [
    ('NYC', 'New York', 40.7128, -74.0060), ('IAD', 'Washington', 38.9072, -77.0369),
    ('ATL', 'Atlanta', 33.7490, -84.3880), ('CHI', 'Chicago', 41.8781, -87.6298),
    ('DFW', 'Dallas', 32.7767, -96.7970), ('DEN', 'Denver', 39.7392, -104.9903),
    ('SEA', 'Seattle', 47.6062, -122.3321), ('SFO', 'San Francisco', 37.7749, -122.4194),
    ('LAX', 'Los Angeles', 34.0522, -118.2437), ('MIA', 'Miami', 25.7617, -80.1918),
    ('LON', 'London', 51.5074, -0.1278), ('PAR', 'Paris', 48.8566, 2.3522),
    ('FRA', 'Frankfurt', 50.1109, 8.6821), ('MAD', 'Madrid', 40.4168, -3.7038),
    ('SAO', 'Sao Paulo', -23.5505, -46.6333), ('JNB', 'Johannesburg', -26.2041, 28.0473),
    ('DXB', 'Dubai', 25.2048, 55.2708), ('SIN', 'Singapore', 1.3521, 103.8198),
    ('TYO', 'Tokyo', 35.6762, 139.6503), ('SYD', 'Sydney', -33.8688, 151.2093),
]
DEVICES = (
    ('RTR-01', 'Cisco', 'Simulated WAN router'), ('RTR-02', 'Cisco', 'Simulated WAN router'),
    ('FW-01', 'Palo Alto', 'Simulated firewall'), ('SW-CORE-01', 'Aruba', 'Simulated core switch'),
    ('SW-ACCESS-01', 'Cisco', 'Simulated access switch'), ('SW-ACCESS-02', 'Cisco', 'Simulated access switch'),
    ('SRV-01', 'Microsoft', 'Simulated Windows server'), ('SRV-02', 'Microsoft', 'Simulated Windows server'),
    ('SRV-03', 'Linux', 'Simulated Linux server'), ('AP-01', 'Aruba', 'Simulated wireless access point'),
    ('UPS-01', 'APC', 'Simulated UPS'), ('EDGE-01', 'Juniper', 'Simulated edge router'),
)


def validate(scenario, site):
    if scenario not in SCENARIOS or type(site) is not int or not 1 <= site <= len(SITES):
        raise ValueError('Choose a listed scenario and site.')


def inventory(scenario, site, now=None):
    validate(scenario, site)
    now = now or datetime.now(timezone.utc)
    result = []
    for index, (code, _, _, _) in enumerate(SITES, 1):
        for number, (device, vendor, machine) in enumerate(DEVICES, 1):
            group = index % 5
            status = 1 if group == 0 else 2 if group == 1 else (2 if number <= 2 else 1) if group == 2 else 0 if group == 3 else (3 if number == 1 else 9 if number == 12 else 1)
            if scenario == 'healthy':
                status = 1
            elif scenario in ('site-outage', 'recovery') and index == site:
                status = 2 if scenario == 'site-outage' else 1
            elif scenario in ('unknown', 'unmanaged'):
                status = 0 if scenario == 'unknown' else 9
            elif scenario == 'cycling' and index == site:
                status = (1, 2, 1, 3)[int(now.timestamp() // 60) % 4]
            result.append({'NodeID': 900000 + index * 100 + number, 'Caption': f'SIM-{code}-{device}',
                           'IPAddress': f'10.250.{index}.{number}', 'Status': status, 'Vendor': vendor,
                           'MachineType': machine, 'LastSync': now.isoformat()})
    return result


class State:
    def __init__(self, path):
        self.path = Path(path)
        self.lock = threading.RLock()
        self.scenario, self.site = 'mixed', 1
        self.query_count = 0
        self.last_query = None
        if self.path.exists():
            value = json.loads(self.path.read_text())
            validate(value['scenario'], value['site'])
            self.scenario, self.site = value['scenario'], value['site']

    def get(self):
        with self.lock:
            return self.scenario, self.site

    def set(self, scenario, site):
        validate(scenario, site)
        with self.lock:
            self.path.parent.mkdir(parents=True, exist_ok=True, mode=0o700)
            temporary = self.path.with_name(self.path.name + '.' + secrets.token_hex(8))
            try:
                descriptor = os.open(temporary, os.O_WRONLY | os.O_CREAT | os.O_EXCL, 0o600)
                with os.fdopen(descriptor, 'w') as output:
                    json.dump({'scenario': scenario, 'site': site}, output)
                    output.flush()
                    os.fsync(output.fileno())
                os.replace(temporary, self.path)
                self.scenario, self.site = scenario, site
            finally:
                temporary.unlink(missing_ok=True)

    def summary(self):
        with self.lock:
            rows = inventory(self.scenario, self.site)
            return {'synthetic': True, 'scenario': self.scenario, 'site': self.site, 'node_count': len(rows),
                    'status_counts': {str(status): sum(x['Status'] == status for x in rows) for status in (0, 1, 2, 3, 9)},
                    'query_count': self.query_count, 'last_query': self.last_query,
                    'sites': [{'id': i, 'code': s[0], 'name': 'SIM — ' + s[1], 'latitude': s[2], 'longitude': s[3]} for i, s in enumerate(SITES, 1)]}


def make_server(address, state, reader_password, operator_password):
    if not reader_password.strip() or not operator_password.strip() or reader_password == operator_password:
        raise ValueError('Distinct, nonblank reader and operator credentials are required.')
    reader = 'Basic ' + base64.b64encode(('sim-reader:' + reader_password).encode()).decode()
    operator = 'Basic ' + base64.b64encode(('sim-operator:' + operator_password).encode()).decode()

    class Handler(BaseHTTPRequestHandler):
        server_version = 'ArgusSwisSimulator'
        sys_version = ''

        def setup(self):
            super().setup()
            self.connection.settimeout(10)

        def log_message(self, format, *args):
            pass  # No credential, body, or browser-header logging.

        def reply(self, status, value, html=False):
            data = value.encode() if html else json.dumps(value).encode()
            self.send_response(status)
            self.send_header('Content-Type', 'text/html; charset=utf-8' if html else 'application/json')
            self.send_header('Content-Length', str(len(data)))
            self.send_header('Cache-Control', 'no-store')
            self.send_header('X-Synthetic-Data', 'true')
            self.send_header('X-Content-Type-Options', 'nosniff')
            self.send_header('Referrer-Policy', 'no-referrer')
            self.send_header('X-Frame-Options', 'DENY')
            self.send_header('Content-Security-Policy', "default-src 'self'; style-src 'self' 'unsafe-inline'; script-src 'self' 'unsafe-inline'; frame-ancestors 'none'; base-uri 'none'; form-action 'self'")
            if status == 401:
                self.send_header('WWW-Authenticate', 'Basic realm="Argus SWIS simulator", charset="UTF-8"')
            self.end_headers()
            self.wfile.write(data)

        def authorize(self, control=False):
            supplied = self.headers.get('Authorization', '')
            is_operator = hmac.compare_digest(supplied.encode(), operator.encode())
            is_reader = hmac.compare_digest(supplied.encode(), reader.encode())
            if not (is_operator or is_reader):
                self.reply(401, {'error': 'Simulator credentials required.', 'synthetic': True})
                return False
            if control and not is_operator:
                self.reply(403, {'error': 'Operator access required.'})
                return False
            return True

        def do_GET(self):
            if self.path == '/health':
                self.reply(200, {'synthetic': True, 'service': 'Argus SWIS simulator'})
                return
            if not self.authorize(control=True):
                return
            if self.path == '/':
                self.reply(200, Path(__file__).with_name('control.html').read_text(), html=True)
            elif self.path == '/control/state':
                self.reply(200, state.summary())
            else:
                self.reply(404, {'error': 'Not found.'})

        def do_POST(self):
            control = self.path == '/control/state'
            if self.path not in (QUERY_PATH, '/control/state'):
                self.reply(404, {'error': 'Not found.'})
                return
            if not self.authorize(control=control):
                return
            if control:
                origin = self.headers.get('Origin')
                if self.headers.get('X-Simulator-Control') != '1' or (origin and urlsplit(origin).netloc != self.headers.get('Host')):
                    self.reply(403, {'error': 'Same-origin control request required.'})
                    return
            try:
                if self.headers.get('Content-Type', '').split(';')[0].strip() != 'application/json':
                    self.reply(415, {'error': 'JSON required.'})
                    return
                value = json.loads(self.read_body())
                if not isinstance(value, dict):
                    raise ValueError('Object required.')
                if control:
                    state.set(value.get('scenario'), value.get('site'))
                    self.reply(200, state.summary())
                    return
                if not isinstance(value.get('query'), str) or ' '.join(value['query'].split()) != QUERY:
                    self.reply(400, {'error': 'Only the Argus read-only Orion.Nodes query is supported.'})
                    return
                with state.lock:
                    scenario, site = state.get()
                    state.query_count += 1
                    state.last_query = datetime.now(timezone.utc).isoformat()
                if scenario == 'api-down':
                    self.reply(503, {'error': 'Simulated API outage.'})
                elif scenario == 'auth-failure':
                    self.reply(401, {'error': 'Simulated authentication failure.'})
                else:
                    self.reply(200, {'results': inventory(scenario, site)})
            except (ValueError, TypeError, KeyError):
                self.reply(400, {'error': 'Invalid simulator request.'})

        def read_body(self):
            transfer = self.headers.get('Transfer-Encoding')
            length = self.headers.get('Content-Length')
            if transfer:
                if transfer.lower() != 'chunked' or length is not None:
                    raise ValueError('Ambiguous body framing.')
                body = bytearray()
                for _ in range(256):
                    line = self.rfile.readline(66)
                    if not line.endswith(b'\r\n') or len(line) > 65:
                        raise ValueError('Invalid chunk header.')
                    size = int(line.strip(), 16)
                    if size == 0:
                        if self.rfile.readline(3) != b'\r\n':
                            raise ValueError('Trailers are unsupported.')
                        return body
                    if size < 0 or len(body) + size > 16384:
                        raise ValueError('Request exceeds body budget.')
                    chunk = self.rfile.read(size)
                    if len(chunk) != size or self.rfile.read(2) != b'\r\n':
                        raise ValueError('Incomplete chunk.')
                    body.extend(chunk)
                raise ValueError('Too many chunks.')
            size = int(length or '0')
            if not 0 < size <= 16384:
                raise ValueError('Request exceeds body budget.')
            body = self.rfile.read(size)
            if len(body) != size:
                raise ValueError('Incomplete body.')
            return body

    return ThreadingHTTPServer(address, Handler)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--port', type=int, default=5590)
    parser.add_argument('--state-file', type=Path, required=True)
    parser.add_argument('--reader-password-file', type=Path, required=True)
    parser.add_argument('--operator-password-file', type=Path, required=True)
    parser.add_argument('--tls-cert', type=Path, required=True)
    parser.add_argument('--tls-key', type=Path, required=True)
    args = parser.parse_args()
    state = State(args.state_file)
    server = make_server(('127.0.0.1', args.port), state,
                         args.reader_password_file.read_text().rstrip('\r\n'), args.operator_password_file.read_text().rstrip('\r\n'))
    context = ssl.SSLContext(ssl.PROTOCOL_TLS_SERVER)
    context.minimum_version = ssl.TLSVersion.TLSv1_2
    context.load_cert_chain(args.tls_cert, args.tls_key)
    server.socket = context.wrap_socket(server.socket, server_side=True)
    print(f'Argus SWIS simulator: synthetic data only; loopback HTTPS port {args.port}.', flush=True)
    try:
        server.serve_forever()
    finally:
        server.server_close()


if __name__ == '__main__':
    main()
