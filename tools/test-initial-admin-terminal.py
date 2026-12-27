#!/usr/bin/env python3
"""Linux PTY regression for the real .NET initial-password prompt (no SQL/lab changes)."""
import html
from html.parser import HTMLParser
import http.cookiejar
import os
from pathlib import Path
import re
import socket
import urllib.error
import urllib.parse
import urllib.request
import select
import subprocess
import sys
import tempfile
import time
import xml.sax.saxutils


def check_ordinary_startup(app, work, env):
    """Real disposable web process: never connect to SQL or lab accounts."""
    with socket.socket() as listener:
        listener.bind(('127.0.0.1', 0))
        url = f'http://127.0.0.1:{listener.getsockname()[1]}'
    content_root = work / 'content'
    (content_root / 'wwwroot').mkdir(parents=True)
    command = ['dotnet', str(app), '--urls', url, '--contentRoot', str(content_root)]
    missing_env = dict(env)
    missing_env.pop('Authentication__InitialAdminPasswordFile', None)
    with (work / 'missing-host.log').open('w+b') as output:
        child = subprocess.Popen(command, env=missing_env, cwd=app.parent,
                                 stdin=subprocess.DEVNULL, stdout=output, stderr=output)
        try:
            try:
                child.wait(timeout=15)
            except subprocess.TimeoutExpired:
                raise AssertionError('Fresh ordinary Development startup accepted missing provisioning') from None
            output.seek(0)
            captured = output.read()
            assert child.returncode != 0 and b'Authentication:InitialAdminPasswordFile' in captured
            assert b'Initial administrator password:' not in captured
            assert b'password1234' not in captured, 'Legacy credential leaked to host output'
        finally:
            if child.poll() is None:
                child.kill()
                child.wait(timeout=10)
    print('PASS: fresh ordinary Development web startup rejects missing provisioning without prompting.')

    # A terminal newline is removed, but significant password whitespace is not.
    secret = '  disposable-host-password-123  '
    password_file = work / 'web-password.txt'
    password_file.touch(mode=0o600)
    password_file.write_bytes((secret + '\r\n').encode())
    configured_env = dict(env, Authentication__InitialAdminPasswordFile=str(password_file))
    with (work / 'configured-host.log').open('w+b') as output:
        child = subprocess.Popen(command, env=configured_env, cwd=app.parent,
                                 stdin=subprocess.DEVNULL, stdout=output, stderr=output)
        try:
            opener = urllib.request.build_opener(urllib.request.ProxyHandler({}),
                                                urllib.request.HTTPCookieProcessor(http.cookiejar.CookieJar()))
            deadline = time.monotonic() + 30
            while True:
                assert child.poll() is None, 'Configured disposable host exited unexpectedly'
                try:
                    with opener.open(url + '/LocalLogin', timeout=1) as response:
                        assert response.status == 200
                    break
                except (urllib.error.URLError, TimeoutError):
                    assert time.monotonic() < deadline, 'Configured host did not become ready'
                    time.sleep(0.1)

            class NoRedirect(urllib.request.HTTPRedirectHandler):
                def redirect_request(self, req, fp, code, msg, headers, newurl):
                    return None

            cookies = http.cookiejar.CookieJar()
            opener = urllib.request.build_opener(urllib.request.ProxyHandler({}),
                                                urllib.request.HTTPCookieProcessor(cookies), NoRedirect())

            def login(password):
                with opener.open(url + '/LocalLogin', timeout=5) as response:
                    page = response.read().decode()
                token = re.search(r'name="__RequestVerificationToken"[^>]*value="([^"]+)"', page)
                assert token, 'Antiforgery token missing'
                request = urllib.request.Request(url + '/LocalLogin', data=urllib.parse.urlencode({
                    'Username': 'admin', 'Password': password,
                    '__RequestVerificationToken': html.unescape(token.group(1))}).encode())
                try:
                    with opener.open(request, timeout=5) as response:
                        return response.status, response.headers, response.read()
                except urllib.error.HTTPError as response:
                    return response.code, response.headers, response.read()

            status, headers, body = login('password1234')
            assert status == 200 and b'Sign in failed.' in body, 'Legacy default accepted'
            assert not any(cookie.name == 'Argus.Session.v2' for cookie in cookies)
            status, headers, body = login(secret)
            assert status == 302 and headers.get('Location') == '/', 'Provisioned CRLF-file password rejected'
            assert any(cookie.name == 'Argus.Session.v2' for cookie in cookies), 'Session cookie missing'
            with opener.open(url + '/', timeout=5) as response:
                assert response.status == 200, 'Provisioned session was not admitted'

            class ScriptReferences(HTMLParser):
                def __init__(self):
                    super().__init__()
                    self.sources = []

                def handle_starttag(self, tag, attrs):
                    if tag == 'script' and (source := dict(attrs).get('src')):
                        self.sources.append(source)

            def submit_invalid(route, values, expected):
                with opener.open(url + route, timeout=5) as response:
                    page = response.read().decode()
                scripts = ScriptReferences(); scripts.feed(page)
                assert not any('jquery-validation' in source or 'jquery.validate' in source for source in scripts.sources), 'Unexpected client-validation script dependency'
                token = re.search(r'name="__RequestVerificationToken"[^>]*value="([^"]+)"', page)
                assert token, 'Validation test page lacks antiforgery token'
                request = urllib.request.Request(url + route, data=urllib.parse.urlencode({
                    **values, '__RequestVerificationToken': html.unescape(token.group(1))}).encode())
                with opener.open(request, timeout=5) as response:
                    assert response.status == 200, 'Invalid input was not returned as a validation response'
                    body = response.read()
                for message in expected:
                    assert message in body, 'Expected server-side validation was not exercised'
                assert secret.encode() not in body, 'Validation response disclosed the fixture credential'

            submit_invalid('/Account/Password', {'CurrentPassword': secret, 'NewPassword': 'bad', 'ConfirmPassword': 'bad'},
                           [b'Use a password between 12 and 1024 characters.'])
            submit_invalid('/Admin/MapTiles', {'MinimumZoom': '9', 'MaximumZoom': '3'},
                           [b'Choose a map tile .zip package to import.', b'Choose a valid zoom range between 0 and 18.'])
            for asset in ['/lib/jquery-validation/dist/jquery.validate.min.js',
                          '/lib/jquery-validation-unobtrusive/dist/jquery.validate.unobtrusive.min.js']:
                try:
                    with opener.open(url + asset, timeout=5):
                        raise AssertionError('Unused validation asset is still publicly served')
                except urllib.error.HTTPError as response:
                    assert response.code == 404, 'Unused validation asset did not return 404'
            status, headers, body = login(secret)
            assert status == 302, 'Rejected password change altered the existing credential'
            print('PASS: invalid password and map-upload posts are rejected server-side without client validation scripts; retired assets return 404.')
        finally:
            if child.poll() is None:
                child.kill()
            child.wait(timeout=10)
            output.seek(0)
            captured = output.read()
            assert secret.encode() not in captured and secret.strip().encode() not in captured
            assert b'password1234' not in captured, 'Credentials leaked to host output'
            assert b'Initial administrator password:' not in captured
    print('PASS: ordinary Development protected CRLF file permits HTTP login and authenticated access; legacy default denied; secrets absent from logs.')


def main():
    if sys.platform != 'linux':
        print('SKIP: Linux PTY test; native Windows console acceptance is separate.')
        return
    import pty
    import resource
    import termios

    resource.setrlimit(resource.RLIMIT_CORE, (0, 0))

    root = Path(__file__).resolve().parents[1]
    with tempfile.TemporaryDirectory(prefix='argus-terminal-', dir=os.environ.get('TMPDIR')) as temporary:
        work = Path(temporary)
        project = xml.sax.saxutils.escape(str(root / 'Argus.Web/Argus.Web.csproj'))
        (work / 'Probe.csproj').write_text(f'''<Project Sdk="Microsoft.NET.Sdk">
<PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net9.0</TargetFramework><ImplicitUsings>enable</ImplicitUsings></PropertyGroup>
<ItemGroup><ProjectReference Include="{project}" /></ItemGroup></Project>''')
        (work / 'Program.cs').write_text('''using Argus.Web.Services;
try { InitialAdminPasswordPrompt.Read(); Console.WriteLine("PASSWORD_ACCEPTED"); }
catch (OperationCanceledException) { Console.WriteLine("PASSWORD_CANCELLED"); }
''')
        subprocess.run(['dotnet', 'build', str(work / 'Probe.csproj'), '-c', 'Release', '--verbosity', 'quiet'], check=True)
        dll = str(work / 'bin/Release/net9.0/Probe.dll')
        for cancel in (None, b'\x1b', b'\x03'):
            master, slave = pty.openpty()
            before = termios.tcgetattr(slave)
            child = subprocess.Popen(['dotnet', dll], stdin=slave, stdout=slave, stderr=slave, start_new_session=True)
            captured = bytearray()
            cursor = 0
            deadline = time.monotonic() + 20

            def expect(text):
                nonlocal cursor
                target = text.encode()
                while True:
                    index = captured.find(target, cursor)
                    if index >= 0:
                        cursor = index + len(target)
                        return
                    assert time.monotonic() < deadline, 'Prompt process timed out'
                    if select.select([master], [], [], 0.1)[0]:
                        captured.extend(os.read(master, 65536))
                    assert child.poll() is None, 'Prompt exited unexpectedly'

            try:
                expect('Initial administrator password: ')
                # Check the mode before submitting any input: this catches the
                # first-ReadKey race deterministically, not by a scheduling delay.
                assert not termios.tcgetattr(slave)[3] & termios.ECHO, 'Terminal echo still enabled when password prompt is visible'
                secret = b'terminal-regression-password-123'
                os.write(master, secret + b'\r')
                expect('Confirm password: ')
                assert not termios.tcgetattr(slave)[3] & termios.ECHO
                os.write(master, cancel if cancel else secret + b'\r')
                expect('PASSWORD_CANCELLED' if cancel else 'PASSWORD_ACCEPTED')
                child.wait(timeout=10)
                assert child.returncode == 0
                assert secret not in captured, 'Password echoed to terminal'
                assert termios.tcgetattr(slave)[3] & termios.ECHO == before[3] & termios.ECHO, 'Terminal echo not restored on exit'
            finally:
                if child.poll() is None:
                    child.kill()
                    child.wait(timeout=10)
                os.close(master)
                os.close(slave)
        print('PASS: echo disabled before first prompt; immediate entry hidden; Escape/Ctrl+C confirmation cancellation; terminal restored.')

        env = {key: value for key, value in os.environ.items() if not key.startswith(('Authentication__', 'ConnectionStrings__', 'DOTNET_', 'ASPNETCORE_'))}
        env.update({'DOTNET_ENVIRONMENT': 'Development', 'ASPNETCORE_ENVIRONMENT': 'Development',
                    'Authentication__KeyRingPath': str(work / 'keys'), 'MapData__StoragePath': str(work / 'maps')})
        app = root / 'Argus.Web/bin/Release/net9.0/Argus.Web.dll'
        check_ordinary_startup(app, work, env)
        command = ['dotnet', str(app), '--initialize-database', '--contentRoot', str(work / 'content')]
        # Exercise the real CLI dispatch, not only the standalone prompt probe.
        master, slave = pty.openpty()
        before = termios.tcgetattr(slave)
        child = subprocess.Popen(command, env=env, cwd=app.parent, stdin=slave,
                                 stdout=slave, stderr=slave, start_new_session=True)
        captured = bytearray()
        try:
            deadline = time.monotonic() + 20
            for label in (b'Initial administrator password: ', b'Confirm password: '):
                while label not in captured:
                    assert time.monotonic() < deadline, 'Initialization terminal prompt timed out'
                    assert child.poll() is None, 'Initialization exited before prompting'
                    if select.select([master], [], [], 0.1)[0]:
                        captured.extend(os.read(master, 65536))
                assert not termios.tcgetattr(slave)[3] & termios.ECHO
                os.write(master, b'real-cli-terminal-password-123\r')
            child.wait(timeout=10)
            while select.select([master], [], [], 0)[0]:
                captured.extend(os.read(master, 65536))
            assert child.returncode == 0, 'Interactive initialization failed'
            assert b'real-cli-terminal-password-123' not in captured
            assert termios.tcgetattr(slave)[3] & termios.ECHO == before[3] & termios.ECHO
        finally:
            if child.poll() is None:
                child.kill()
                child.wait(timeout=10)
            os.close(master)
            os.close(slave)
        print('PASS: real --initialize-database terminal prompt masks both entries and restores terminal.')
        result = subprocess.run(command, env=env, cwd=app.parent, input=b'', capture_output=True, timeout=30)
        assert result.returncode != 0 and b'InitialAdminPasswordFile' in result.stdout + result.stderr, 'Development initialization silently used preview password'
        password_file = work / 'initial-password.txt'
        password_file.touch(mode=0o600)
        password_file.write_text('unattended-fixture-password-123')
        env['Authentication__InitialAdminPasswordFile'] = str(password_file)
        result = subprocess.run(command, env=env, cwd=app.parent, input=b'', capture_output=True, timeout=30)
        assert result.returncode == 0, 'Explicit protected-file provisioning failed'
        assert b'Initial administrator password:' not in result.stdout + result.stderr
        assert password_file.read_bytes() not in result.stdout + result.stderr, 'Provisioned password leaked to output'
        print('PASS: real Development initialization rejects missing password noninteractively; explicit protected-file provisioning succeeds without prompting/leaking.')


if __name__ == '__main__':
    main()
