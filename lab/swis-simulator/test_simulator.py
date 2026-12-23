import base64
from contextlib import closing
import http.client
import json
from pathlib import Path
import tempfile
import threading
import unittest

import simulator


class InventoryTests(unittest.TestCase):
    def test_inventory_is_explicitly_synthetic_and_has_stable_unique_identities(self):
        first = simulator.inventory('mixed', 1)
        second = simulator.inventory('healthy', 1)
        self.assertEqual(240, len(first))
        self.assertEqual(240, len({row['NodeID'] for row in first}))
        self.assertEqual([(x['NodeID'], x['Caption'], x['IPAddress']) for x in first],
                         [(x['NodeID'], x['Caption'], x['IPAddress']) for x in second])
        self.assertTrue(all(x['Caption'].startswith('SIM-') for x in first))
        self.assertEqual({0, 1, 2, 3, 9}, {x['Status'] for x in first})
        self.assertTrue(all(x['Status'] == 1 for x in second))
        self.assertTrue(all(x['LastSync'].endswith('+00:00') for x in first))

    def test_site_outage_and_recovery_keep_other_sites_unchanged(self):
        baseline = simulator.inventory('mixed', 3)
        outage = simulator.inventory('site-outage', 3)
        recovery = simulator.inventory('recovery', 3)
        for original, down, up in zip(baseline, outage, recovery):
            if down['NodeID'] // 100 == 9003:
                self.assertEqual(2, down['Status'])
                self.assertEqual(1, up['Status'])
            else:
                self.assertEqual(original['Status'], down['Status'])
                self.assertEqual(original['Status'], up['Status'])

    def test_state_survives_restart_and_invalid_updates_do_not_overwrite_it(self):
        with tempfile.TemporaryDirectory() as temporary:
            path = Path(temporary) / 'state.json'
            state = simulator.State(path)
            state.set('site-outage', 4)
            self.assertEqual(('site-outage', 4), simulator.State(path).get())
            for scenario, site in [('not-a-scenario', 1), ('healthy', 0), ('healthy', 21), ('healthy', True)]:
                with self.assertRaises(ValueError):
                    state.set(scenario, site)
            self.assertEqual(('site-outage', 4), simulator.State(path).get())


class ApiTests(unittest.TestCase):
    def setUp(self):
        self.temporary = tempfile.TemporaryDirectory()
        self.state = simulator.State(Path(self.temporary.name) / 'state.json')
        self.server = simulator.make_server(('127.0.0.1', 0), self.state, 'reader-fixture-password-123', 'operator-fixture-password-123')
        self.thread = threading.Thread(target=self.server.serve_forever, daemon=True)
        self.thread.start()
        self.addCleanup(self.cleanup)

    def cleanup(self):
        self.server.shutdown()
        self.server.server_close()
        self.thread.join(timeout=5)
        self.temporary.cleanup()

    def request(self, method, path, value=None, role='reader', control=False):
        headers = {}
        if role:
            password = f'{role}-fixture-password-123'
            headers['Authorization'] = 'Basic ' + base64.b64encode(f'sim-{role}:{password}'.encode()).decode()
        if control:
            headers['X-Simulator-Control'] = '1'
        body = json.dumps(value).encode() if value is not None else None
        if body:
            headers['Content-Type'] = 'application/json'
        with closing(http.client.HTTPConnection(*self.server.server_address, timeout=5)) as connection:
            connection.request(method, path, body, headers)
            response = connection.getresponse()
            return response.status, response.read(), dict(response.getheaders())

    def test_query_requires_authentication_and_matches_argus_contract(self):
        value = {'query': simulator.QUERY}
        self.assertEqual(401, self.request('POST', simulator.QUERY_PATH, value, role=None)[0])
        status, data, headers = self.request('POST', simulator.QUERY_PATH, value)
        self.assertEqual(200, status)
        self.assertEqual(240, len(json.loads(data)['results']))
        self.assertEqual('true', headers['X-Synthetic-Data'])
        self.assertEqual(400, self.request('POST', simulator.QUERY_PATH, {'query': 'DELETE FROM Orion.Nodes'})[0])
        self.assertEqual(400, self.request('POST', simulator.QUERY_PATH, [simulator.QUERY])[0])

    def test_query_identity_cannot_access_operator_controls(self):
        self.assertEqual(403, self.request('GET', '/control/state')[0])
        self.assertEqual(403, self.request('POST', '/control/state', {'scenario': 'healthy', 'site': 1}, control=True)[0])
        self.assertEqual(('mixed', 1), self.state.get())

    def test_streamed_chunked_query_matches_dotnet_jsoncontent(self):
        body = json.dumps({'query': simulator.QUERY}).encode()
        headers = {'Authorization': 'Basic ' + base64.b64encode(b'sim-reader:reader-fixture-password-123').decode(), 'Content-Type': 'application/json'}
        with closing(http.client.HTTPConnection(*self.server.server_address, timeout=5)) as connection:
            connection.request('POST', simulator.QUERY_PATH, iter([body[:20], body[20:]]), headers, encode_chunked=True)
            response = connection.getresponse()
            self.assertEqual(200, response.status)
            self.assertEqual(240, len(json.loads(response.read())['results']))

    def test_operator_updates_require_csrf_header_and_validate_values(self):
        value = {'scenario': 'site-outage', 'site': 2}
        self.assertEqual(403, self.request('POST', '/control/state', value, role='operator')[0])
        self.assertEqual(200, self.request('POST', '/control/state', value, role='operator', control=True)[0])
        self.assertEqual(('site-outage', 2), self.state.get())
        self.assertEqual(400, self.request('POST', '/control/state', {'scenario': 'healthy', 'site': 999}, role='operator', control=True)[0])
        self.assertEqual(('site-outage', 2), self.state.get())

    def test_api_failures_do_not_lock_operator_out(self):
        for scenario, expected in [('api-down', 503), ('auth-failure', 401)]:
            self.state.set(scenario, 1)
            self.assertEqual(expected, self.request('POST', simulator.QUERY_PATH, {'query': simulator.QUERY})[0])
            self.assertEqual(200, self.request('GET', '/control/state', role='operator')[0])

    def test_controls_are_clearly_labeled_and_do_not_leak_credentials(self):
        status, html, headers = self.request('GET', '/', role='operator')
        self.assertEqual(200, status)
        self.assertIn(b'Synthetic data only', html)
        self.assertIn(b'site-outage', html)
        self.assertNotIn(b'fixture-password', html)
        self.assertEqual('no-store', headers['Cache-Control'])


if __name__ == '__main__':
    unittest.main()
