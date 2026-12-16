#!/usr/bin/env python3
"""Linux PTY regression for the real .NET initial-password prompt (no SQL/lab changes)."""
import os
from pathlib import Path
import select
import subprocess
import sys
import tempfile
import time
import xml.sax.saxutils


def main():
    if sys.platform != 'linux':
        print('SKIP: Linux PTY test; native Windows console acceptance is separate.')
        return
    import pty
    import resource
    import termios

    resource.setrlimit(resource.RLIMIT_CORE, (0, 0))

    root = Path(__file__).resolve().parents[1]
    with tempfile.TemporaryDirectory(prefix='argus-terminal-') as temporary:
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
        command = ['dotnet', str(app), '--initialize-database']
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
