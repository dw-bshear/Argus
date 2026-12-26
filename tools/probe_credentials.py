"""Explicit protected credentials for disposable local acceptance probes only."""
import json
import os
from pathlib import Path
import stat

REPOSITORY_ROOT = Path(__file__).resolve().parents[1]


def read_admin_password(path, repository_root=REPOSITORY_ROOT):
    """Read a bounded external password file without a shared default or value logging."""
    try:
        file = Path(path).resolve(strict=True)
        if file.is_relative_to(Path(repository_root).resolve()):
            raise ValueError('Keep the administrator password file outside the repository')
        mode = file.stat().st_mode
        if not stat.S_ISREG(mode):
            raise ValueError('Administrator password input must be a regular file')
        if os.name != 'nt' and mode & 0o077:
            raise ValueError('Administrator password file permissions must exclude group and other access')
        with file.open(encoding='utf-8', newline='') as handle:
            value = handle.read(4097)
        if len(value) > 4096:
            raise ValueError('Administrator password file must contain only a 12–1024 character password and final line endings')
        value = value.rstrip('\r\n')
    except (OSError, UnicodeError, TypeError) as error:
        raise ValueError('Could not read the protected administrator password file') from error
    if not 12 <= len(value) <= 1024:
        raise ValueError('Administrator password must contain 12–1024 characters')
    return value


def external_output_path(path, repository_root=REPOSITORY_ROOT):
    """Validate credential/cookie destinations before any mutating probe request."""
    destination = Path(path).resolve()
    if destination.is_relative_to(Path(repository_root).resolve()):
        raise ValueError('Keep credential and cookie outputs outside the repository')
    return destination


def write_private_json(path, value):
    """Restrict a new or existing output descriptor before writing session data."""
    destination = external_output_path(path)
    destination.parent.mkdir(parents=True, exist_ok=True)
    descriptor = os.open(destination, os.O_WRONLY | os.O_CREAT | os.O_TRUNC | getattr(os, 'O_NOFOLLOW', 0), 0o600)
    try:
        if os.name != 'nt':
            os.fchmod(descriptor, 0o600)
        with os.fdopen(descriptor, 'w', encoding='utf-8') as handle:
            descriptor = None
            json.dump(value, handle)
    finally:
        if descriptor is not None:
            os.close(descriptor)


def require_disposable_host(base_url, approved_url, disposable):
    """Fail closed even under Python -O; these probes perform real mutations."""
    if not disposable or base_url != approved_url:
        raise ValueError('Probe permits only its explicitly acknowledged disposable loopback host')
