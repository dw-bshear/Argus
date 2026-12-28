#!/usr/bin/env python3
"""Portable public-documentation and disposable-probe safety contracts."""
import importlib.util
import hashlib
import contextlib
import io
import os
from pathlib import Path
import re
import secrets
import subprocess
import sys
import tempfile
import unittest
from unittest.mock import patch

ROOT = Path(__file__).resolve().parents[1]


class PublicationHygieneTests(unittest.TestCase):
    def test_owner_approved_apache_license_and_artwork_provenance_are_recorded(self):
        license_file = ROOT / 'LICENSE'
        self.assertTrue(license_file.is_file(), 'Owner-approved project license is missing')
        self.assertEqual(hashlib.sha256(license_file.read_bytes()).hexdigest(),
                         'cfc7749b96f63bd31c3c42b5c471bf756814053e847c10f3eb003417bc523d30')
        index = (ROOT / 'THIRD-PARTY-NOTICES.md').read_text()
        self.assertIn('[Apache-2.0](LICENSE)', index)
        self.assertNotIn('license remain undecided', index)
        self.assertNotIn('permission remain separate unresolved approvals', index)
        brand = (ROOT / 'Argus.Web/wwwroot/images/brand/README.md').read_text()
        self.assertIn('generative AI', brand)
        self.assertIn('approved public redistribution', brand)
        self.assertNotIn('must be confirmed', brand)

    def helper(self):
        path = ROOT / 'tools/probe_credentials.py'
        self.assertTrue(path.is_file(), 'Disposable probes need an explicit protected-password input helper')
        spec = importlib.util.spec_from_file_location('probe_credentials_test', path)
        assert spec is not None and spec.loader is not None
        module = importlib.util.module_from_spec(spec)
        spec.loader.exec_module(module)
        return module

    def test_public_instructions_require_provisioning_without_shared_default(self):
        for name in ['README.md', 'docs/credential-access.md']:
            body = (ROOT / name).read_text()
            self.assertNotIn('web startup defaults to', body, name)
            self.assertNotIn('defaults to the explicitly requested preview password', body, name)
            self.assertIn('every environment', body, name)
        development = (ROOT / 'README.md').read_text().split('## Development', 1)[1].split('## Documentation', 1)[0]
        self.assertIn('Authentication__InitialAdminPasswordFile', development)

    def test_lab_instructions_do_not_describe_a_specific_running_installation(self):
        body = (ROOT / 'lab/swis-simulator/README.md').read_text()
        self.assertNotRegex(body, r'The connected \w+ lab has')
        self.assertNotIn('The connected lab polls every', body)
        self.assertIn('configured polling interval', body)

    def test_static_brand_readme_uses_public_attribution_not_private_source_path(self):
        body = (ROOT / 'Argus.Web/wwwroot/images/brand/README.md').read_text()
        self.assertNotIn('Source: user-supplied `', body)
        self.assertIn('redistribution', body.lower())

    def test_publication_and_private_reporting_boundaries_are_documented(self):
        policy = ROOT / 'SECURITY.md'
        checklist = ROOT / 'docs/publication-readiness.md'
        self.assertTrue(policy.is_file(), 'Missing public vulnerability-reporting guidance')
        self.assertTrue(checklist.is_file(), 'Missing explicit publication gates')
        self.assertIn('Do not', policy.read_text())
        self.assertIn('history', checklist.read_text().lower())
        self.assertIn('license', checklist.read_text().lower())

    def test_mutating_auth_and_map_probes_require_explicit_password_file(self):
        for name in ['test-auth-access.py', 'test-pmtiles.py', 'test-vector-pmtiles.py']:
            result = subprocess.run([sys.executable, str(ROOT / 'tools' / name), '--help'], capture_output=True, text=True, timeout=15)
            self.assertEqual(result.returncode, 0, name)
            self.assertIn('--admin-password-file', result.stdout, name)

    def test_runner_context_is_not_evaluated_in_job_level_environment(self):
        for path in (ROOT / '.github/workflows').glob('*.yml'):
            lines = path.read_text().splitlines()
            for index, line in enumerate(lines):
                if line != '    env:':
                    continue
                block = []
                for child in lines[index + 1:]:
                    if child.strip() and not child.startswith('      '):
                        break
                    block.append(child)
                self.assertNotRegex('\n'.join(block), r'\$\{\{\s*runner\.',
                                    'Runner context is available in step env, not job env: ' + path.name)

    def test_public_workflows_pin_actions_and_scan_full_history_read_only(self):
        for name in ['dotnet.yml', 'security.yml']:
            path = ROOT / '.github/workflows' / name
            self.assertTrue(path.is_file(), 'Missing public-contribution security workflow')
            body = path.read_text()
            self.assertIn('permissions:\n  contents: read', body, name)
            self.assertNotIn('pull_request_target', body, name)
            self.assertNotIn('self-hosted', body, name)
            self.assertIn('TMPDIR: ${{ runner.temp }}', body, name)
            actions = re.findall(r'uses:\s*([^\s#]+)', body)
            self.assertTrue(actions, name)
            for action in actions:
                self.assertRegex(action, r'^[\w.-]+/[\w.-]+@[a-f0-9]{40}$', name)
            self.assertEqual(body.count('persist-credentials: false'), sum(action.startswith('actions/checkout@') for action in actions), name)
        security = (ROOT / '.github/workflows/security.yml').read_text()
        self.assertIn('fetch-depth: 0', security)
        self.assertIn('--all --full-history', security)
        self.assertIn('--redact=100', security)
        self.assertIn('sha256sum --check --strict', security)
        self.assertIn('python3 tools/test-publication-hygiene.py', security)

    def test_hosted_security_workflow_exercises_browser_fixture_race_regression(self):
        body = (ROOT / '.github/workflows/security.yml').read_text()
        self.assertIn('node --test tools/test-browser-fixture-files.mjs', body)

    def test_browser_probes_use_owned_child_pipes_not_network_debugging(self):
        for name in ['test-map-framing-browser.mjs', 'test-monitoring-views-browser.mjs', 'test-vector-browser.mjs']:
            body = (ROOT / 'tools' / name).read_text()
            self.assertIn("from './chromium-pipe.mjs'", body, name)
            self.assertIn('--remote-debugging-pipe', body, name)
            self.assertIn('createChromiumPipe(browser)', body, name)
            for forbidden in ['DevToolsActivePort', '--remote-debugging-port', '--remote-debugging-address',
                              'new WebSocket', 'webSocketDebuggerUrl', '/json/list']:
                self.assertNotIn(forbidden, body, name)
        self.assertIn('node --test tools/test-chromium-pipe.mjs', (ROOT / '.github/workflows/security.yml').read_text())
        monitoring = (ROOT / 'tools/test-monitoring-views-browser.mjs').read_text()
        self.assertIn('Network.setCookies', monitoring)
        self.assertNotIn('Network.setExtraHTTPHeaders', monitoring, 'Fixture cookies belong in the origin-scoped browser jar')

    def test_codeql_uses_hosted_pinned_extended_analysis_with_explicit_sdk_build(self):
        path = ROOT / '.github/workflows/codeql.yml'
        self.assertTrue(path.is_file(), 'Public source needs its CodeQL workflow')
        body = path.read_text()
        for contract in ['pull_request:', 'workflow_dispatch:', 'schedule:',
                         'runs-on: ubuntu-latest', 'security-events: write',
                         'fail-fast: false', 'queries: security-extended',
                         'tools: linked', 'build-mode: manual', 'build-mode: none',
                         'global-json-file: global.json',
                         'dotnet restore Argus.sln --locked-mode',
                         'dotnet build Argus.sln --configuration Release --no-restore',
                         'category: /language:${{ matrix.language }}',
                         'wait-for-processing: true', 'upload-database: false']:
            self.assertIn(contract, body)
        for language in ['csharp', 'javascript-typescript', 'python', 'actions']:
            self.assertIn('language: ' + language, body)
        for forbidden in ['pull_request_target', 'self-hosted', 'secrets.',
                          'continue-on-error: true', 'contents: write']:
            self.assertNotIn(forbidden, body)
        for action in re.findall(r'uses:\s*([^\s#]+)', body):
            self.assertRegex(action, r'^[\w.-]+/[\w.-]+(?:/[\w.-]+)?@[a-f0-9]{40}$')
        self.assertIn('persist-credentials: false', body)
        self.assertLess(body.index('global-json-file: global.json'), body.index('dotnet restore'))
        self.assertLess(body.index('/init@'), body.index('dotnet restore'))
        self.assertLess(body.index('dotnet build'), body.index('/analyze@'))

    def test_runtime_secrets_and_probe_outputs_are_ignored_without_hiding_public_assets(self):
        private_paths = ['.env.production', 'Argus.Web/appsettings.Local.json',
                         'runtime-secrets/initial-admin-password', 'probe-credentials.json',
                         'browser-cookie.json', 'private-backups/source.bundle',
                         'sample.pmtiles', 'private-runtime.pem', 'local.sqlite']
        public_paths = ['Argus.Web/appsettings.Development.json',
                        'Argus.Web/wwwroot/lib/protomaps/fonts/Noto Sans Regular/0-255.pbf',
                        'docs/sql/002-credential-access.sql']
        result = subprocess.run(['git', 'check-ignore', '--no-index', '--stdin'],
                                cwd=ROOT, input='\n'.join(private_paths + public_paths) + '\n',
                                capture_output=True, text=True, timeout=15)
        self.assertIn(result.returncode, (0, 1))
        self.assertEqual(set(result.stdout.splitlines()), set(private_paths))

    def test_unused_client_validation_payload_and_orphaned_partial_are_absent(self):
        for name in ['Argus.Web/wwwroot/lib/jquery-validation',
                     'Argus.Web/wwwroot/lib/jquery-validation-unobtrusive',
                     'Argus.Web/Pages/Shared/_ValidationScriptsPartial.cshtml']:
            self.assertFalse((ROOT / name).exists(), 'Unused validation scaffold remains distributed: ' + name)
        for page in (ROOT / 'Argus.Web/Pages').rglob('*.cshtml'):
            body = page.read_text()
            for reference in ['jquery-validation', 'jquery.validate', '_ValidationScriptsPartial']:
                self.assertNotIn(reference, body, str(page.relative_to(ROOT)))
        layout = (ROOT / 'Argus.Web/Pages/Shared/_Layout.cshtml').read_text()
        self.assertIn('~/lib/jquery/dist/jquery.min.js', layout)
        self.assertIn('~/lib/bootstrap/dist/js/bootstrap.bundle.min.js', layout)
        notices = (ROOT / 'THIRD-PARTY-NOTICES.md').read_text()
        self.assertNotIn('| jQuery Validation', notices)
        self.assertNotIn('Argus.Web/wwwroot/lib/jquery-validation', notices)

    def test_offline_vendor_distributions_retain_their_distinct_notices(self):
        vendor = ROOT / 'Argus.Web/wwwroot/lib'
        required = {
            'leaflet/LICENSE': ['Volodymyr Agafonkin', 'CloudMade'],
            'leaflet.markercluster/MIT-LICENCE.txt': ['David Leaver'],
            'bootstrap/POPPER-LICENSE.md': ['Federico Zivolo'],
            'bootstrap/LICENSE': ['2011-2024 The Bootstrap Authors'],
            'pmtiles/THIRD-PARTY-LICENSES.txt': ['2023 Arjun Barrett'],
            'maplibre/THIRD-PARTY-LICENSES.txt': ['Gary Court', 'Apple Inc.', 'Anand Thakker', 'quickselect'],
            'protomaps/fonts/OFL.txt': ['SIL OPEN FONT LICENSE'],
        }
        for name, credits in required.items():
            path = vendor / name
            self.assertTrue(path.is_file(), 'Missing distinct bundled-component notice: ' + name)
            body = path.read_text()
            for credit in credits: self.assertIn(credit, body, name)
        index = ROOT / 'THIRD-PARTY-NOTICES.md'
        self.assertTrue(index.is_file(), 'Missing third-party distribution index')
        self.assertIn('artwork', index.read_text().lower())

    @unittest.skipIf(os.name == 'nt', 'Unix file-mode boundary; Windows uses host ACLs')
    def test_probe_password_fixture_is_private_at_consumption_and_removed_afterward(self):
        helper = self.helper()
        read = helper.read_admin_password
        observed = []

        def inspect(path):
            observed.append((path, path.stat().st_mode & 0o777, path.parent.stat().st_mode & 0o777))
            return read(path)

        with patch.object(self, 'helper', return_value=helper), patch.object(helper, 'read_admin_password', side_effect=inspect):
            self.test_explicit_protected_password_preserves_content_and_trims_final_line_endings()
        self.assertEqual(len(observed), 1)
        path, mode, directory_mode = observed[0]
        self.assertEqual(mode, 0o600); self.assertEqual(directory_mode, 0o700)
        self.assertFalse(path.exists(), 'Synthetic password fixture survived temporary-directory cleanup')

    @unittest.skipIf(os.name == 'nt', 'Linux terminal harness; Windows acceptance is separate')
    def test_terminal_password_fixture_is_owner_only_before_host_start_and_removed_after_failure(self):
        path = ROOT / 'tools/test-initial-admin-terminal.py'
        spec = importlib.util.spec_from_file_location('terminal_fixture_review', path)
        assert spec is not None and spec.loader is not None
        module = importlib.util.module_from_spec(spec)
        spec.loader.exec_module(module)
        observed = []

        class StopBeforeHostStart(Exception):
            pass

        class MissingProvisioningHost:
            returncode = 1

            def wait(self, timeout):
                return self.returncode

            def poll(self):
                return self.returncode

        def start(command, *, env, stdout, **kwargs):
            if 'Authentication__InitialAdminPasswordFile' in env:
                fixture = Path(env['Authentication__InitialAdminPasswordFile'])
                observed.append((fixture, fixture.stat().st_mode & 0o777, fixture.parent.stat().st_mode & 0o777))
                self.assertTrue(fixture.read_bytes().endswith(b'\r\n'))
                raise StopBeforeHostStart()
            stdout.write(b'Authentication:InitialAdminPasswordFile'); stdout.flush()
            return MissingProvisioningHost()

        with tempfile.TemporaryDirectory(prefix='argus-terminal-fixture-', dir=os.environ.get('TMPDIR')) as folder:
            work = Path(folder)
            with patch.object(module.subprocess, 'Popen', side_effect=start), contextlib.redirect_stdout(io.StringIO()):
                with self.assertRaises(StopBeforeHostStart):
                    module.check_ordinary_startup(work / 'app' / 'Argus.Web.dll', work, {'Database__Provider': 'InMemory'})
        self.assertEqual(len(observed), 1)
        fixture, mode, directory_mode = observed[0]
        self.assertEqual(mode, 0o600); self.assertEqual(directory_mode, 0o700)
        self.assertFalse(fixture.exists(), 'Synthetic terminal fixture survived failure cleanup')

    def test_explicit_protected_password_preserves_content_and_trims_final_line_endings(self):
        helper = self.helper()
        with tempfile.TemporaryDirectory(prefix='argus-probe-test-', dir=os.environ.get('TMPDIR')) as folder:
            path = Path(folder) / 'initial-password'
            secret = secrets.token_urlsafe(24)
            path.write_bytes((secret + '\r\n').encode())
            path.chmod(0o600)
            self.assertTrue(helper.read_admin_password(path) == secret, 'Protected password content was changed')

    def test_password_file_must_be_external_to_repository(self):
        helper = self.helper()
        with tempfile.TemporaryDirectory(prefix='argus-probe-test-', dir=os.environ.get('TMPDIR')) as folder:
            path = Path(folder) / 'initial-password'
            path.write_text(secrets.token_urlsafe(24))
            path.chmod(0o600)
            with self.assertRaisesRegex(ValueError, 'outside'):
                helper.read_admin_password(path, repository_root=Path(folder))

    @unittest.skipIf(os.name == 'nt', 'Unix file-mode boundary; Windows uses host ACLs')
    def test_password_file_with_group_or_other_permissions_is_rejected(self):
        helper = self.helper()
        with tempfile.TemporaryDirectory(prefix='argus-probe-test-', dir=os.environ.get('TMPDIR')) as folder:
            path = Path(folder) / 'initial-password'
            path.write_text(secrets.token_urlsafe(24))
            path.chmod(0o644)
            with self.assertRaisesRegex(ValueError, 'permissions'):
                helper.read_admin_password(path)

    def test_missing_or_invalid_password_never_falls_back(self):
        helper = self.helper()
        with tempfile.TemporaryDirectory(prefix='argus-probe-test-', dir=os.environ.get('TMPDIR')) as folder:
            path = Path(folder) / 'initial-password'
            with self.assertRaisesRegex(ValueError, 'read'):
                helper.read_admin_password(path)
            for value in ['', 'short', 'x' * 1025]:
                path.write_text(value)
                path.chmod(0o600)
                with self.assertRaisesRegex(ValueError, '12'):
                    helper.read_admin_password(path)

    def test_oversized_password_file_is_not_silently_truncated_to_a_valid_prefix(self):
        helper = self.helper()
        with tempfile.TemporaryDirectory(prefix='argus-probe-test-', dir=os.environ.get('TMPDIR')) as folder:
            path = Path(folder) / 'initial-password'
            path.write_text(secrets.token_urlsafe(24) + '\n' * 4097 + 'unexpected suffix')
            path.chmod(0o600)
            with self.assertRaisesRegex(ValueError, '12'):
                helper.read_admin_password(path)

    def test_probe_outputs_must_also_remain_outside_the_repository(self):
        helper = self.helper()
        self.assertTrue(callable(getattr(helper, 'external_output_path', None)), 'Probe output paths need an enforced external-storage boundary')
        with tempfile.TemporaryDirectory(prefix='argus-probe-test-', dir=os.environ.get('TMPDIR')) as folder:
            path = Path(folder) / 'new-cookie.json'
            self.assertEqual(helper.external_output_path(path), path.resolve())
            with self.assertRaisesRegex(ValueError, 'outside'):
                helper.external_output_path(path, repository_root=Path(folder))
        for name in ['test-auth-access.py', 'test-pmtiles.py', 'test-vector-pmtiles.py']:
            self.assertIn('external_output_path(', (ROOT / 'tools' / name).read_text(), name)

    @unittest.skipIf(os.name == 'nt', 'Unix file-mode boundary; Windows uses host ACLs')
    def test_cookie_output_restricts_existing_file_permissions_before_writing(self):
        helper = self.helper()
        self.assertTrue(callable(getattr(helper, 'write_private_json', None)), 'Session output requires a permission-safe writer')
        with tempfile.TemporaryDirectory(prefix='argus-probe-test-', dir=os.environ.get('TMPDIR')) as folder:
            path = Path(folder) / 'browser-cookie.json'
            path.write_text('{}'); path.chmod(0o644)
            helper.write_private_json(path, {'fixture': 'synthetic session data'})
            self.assertEqual(path.stat().st_mode & 0o777, 0o600)
        for name in ['test-auth-access.py', 'test-pmtiles.py', 'test-vector-pmtiles.py']:
            self.assertIn('write_private_json(', (ROOT / 'tools' / name).read_text(), name)

    def test_existing_browser_fixture_loader_still_works_from_repository_root(self):
        script = ('import runpy,struct; p=runpy.run_path("tools/test-pmtiles.py")["fixture"](); '
                  'o=struct.unpack_from("<Q",p,56)[0]; assert p[o:o+8]==b"\\x89PNG\\r\\n\\x1a\\n"')
        env = dict(os.environ); env.pop('PYTHONPATH', None)
        result = subprocess.run([sys.executable, '-c', script], cwd=ROOT, env=env,
                                capture_output=True, text=True, timeout=15)
        self.assertEqual(result.returncode, 0, result.stderr)

    def test_python_probe_contracts_work_when_tmpdir_is_not_exported(self):
        with tempfile.TemporaryDirectory(prefix='argus-probe-test-', dir=os.environ.get('TMPDIR')) as folder:
            env = dict(os.environ); env.pop('TMPDIR', None)
            env.update(TEMP=folder, TMP=folder)
            result = subprocess.run([sys.executable, str(Path(__file__)),
                                     'PublicationHygieneTests.test_missing_or_invalid_password_never_falls_back'],
                                    cwd=ROOT, env=env, capture_output=True, text=True, timeout=15)
            self.assertEqual(result.returncode, 0, result.stderr)
        terminal = (ROOT / 'tools/test-initial-admin-terminal.py').read_text()
        self.assertNotIn("os.environ['TMPDIR']", terminal)

    def test_disposable_host_guard_rejects_unapproved_or_unacknowledged_targets(self):
        helper = self.helper()
        approved = 'http://127.0.0.1:5094'
        helper.require_disposable_host(approved, approved, True)
        for target, disposable in [(approved, False), ('https://example.test', True), (approved + '/other', True)]:
            with self.assertRaisesRegex(ValueError, 'disposable'):
                helper.require_disposable_host(target, approved, disposable)


if __name__ == '__main__':
    unittest.main(verbosity=2)
