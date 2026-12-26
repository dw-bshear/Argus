#!/usr/bin/env python3
"""Version contract tests; no publishing or external services required."""
import importlib.util
from pathlib import Path
import tempfile
import unittest
from unittest.mock import patch
import xml.etree.ElementTree as ET

ROOT = Path(__file__).resolve().parents[1]
spec = importlib.util.spec_from_file_location('package_windows', ROOT / 'tools/package-windows.py')
assert spec is not None and spec.loader is not None
package = importlib.util.module_from_spec(spec)
spec.loader.exec_module(package)


class PackageVersionTests(unittest.TestCase):
    def test_distribution_notices_are_copied_byte_for_byte(self):
        self.assertTrue(callable(getattr(package, 'copy_distribution_notices', None)), 'Package must carry root security and third-party notices')
        with tempfile.TemporaryDirectory(prefix='argus-notices-') as temporary:
            source = Path(temporary) / 'source'; source.mkdir()
            destination = Path(temporary) / 'stage'; destination.mkdir()
            expected = {'README.md': b'preview readme\n', 'SECURITY.md': b'private reporting\n',
                        'THIRD-PARTY-NOTICES.md': b'third-party terms remain controlling\n',
                        'LICENSE': b'SYNTHETIC LICENSE FIXTURE ONLY\r\n'}
            for name, value in expected.items(): (source / name).write_bytes(value)
            package.copy_distribution_notices(destination, source_root=source)
            for name, value in expected.items(): self.assertEqual((destination / name).read_bytes(), value)

    def test_distribution_copy_does_not_invent_an_unapproved_project_license(self):
        self.assertTrue(callable(getattr(package, 'copy_distribution_notices', None)), 'Missing distribution notice contract')
        with tempfile.TemporaryDirectory(prefix='argus-notices-') as temporary:
            source = Path(temporary) / 'source'; source.mkdir()
            destination = Path(temporary) / 'stage'; destination.mkdir()
            for name in ['README.md', 'SECURITY.md', 'THIRD-PARTY-NOTICES.md']:
                (source / name).write_text('Synthetic notice fixture\n')
            package.copy_distribution_notices(destination, source_root=source)
            self.assertFalse((destination / 'LICENSE').exists())
            self.assertTrue((destination / 'THIRD-PARTY-NOTICES.md').is_file())

    def test_binary_notice_index_links_follow_the_app_directory_layout(self):
        with tempfile.TemporaryDirectory(prefix='argus-notices-') as temporary:
            source = Path(temporary) / 'source'; source.mkdir()
            destination = Path(temporary) / 'stage'; destination.mkdir()
            for name in ['README.md', 'SECURITY.md']:
                (source / name).write_text('Synthetic notice fixture\n')
            text = '[Vendor](Argus.Web/wwwroot/lib/example/LICENSE)\nhttps://example.test/Argus.Web/source\n'
            (source / 'THIRD-PARTY-NOTICES.md').write_text(text)
            package.copy_distribution_notices(destination, source_root=source)
            self.assertEqual((destination / 'THIRD-PARTY-NOTICES.md').read_text(),
                             '[Vendor](app/wwwroot/lib/example/LICENSE)\nhttps://example.test/Argus.Web/source\n')
            self.assertEqual((source / 'THIRD-PARTY-NOTICES.md').read_text(), text)

    def test_missing_required_distribution_notice_fails_before_copy(self):
        self.assertTrue(callable(getattr(package, 'copy_distribution_notices', None)), 'Missing distribution notice contract')
        with tempfile.TemporaryDirectory(prefix='argus-notices-') as temporary:
            source = Path(temporary) / 'source'; source.mkdir()
            destination = Path(temporary) / 'stage'; destination.mkdir()
            (source / 'README.md').write_text('Synthetic readme fixture\n')
            with self.assertRaises(FileNotFoundError):
                package.copy_distribution_notices(destination, source_root=source)
            self.assertEqual(list(destination.iterdir()), [])

    def test_project_declares_three_part_product_version(self):
        version = ET.parse(ROOT / 'Argus.Web/Argus.Web.csproj').findtext('./PropertyGroup/Version')
        self.assertIsNotNone(version, 'Declare the Argus product version explicitly')
        assert version is not None
        self.assertRegex(version, r'^(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)$')

    def test_package_reads_version_from_web_project(self):
        self.assertTrue(hasattr(package, 'product_version'), 'Packaging needs a shared version source')
        self.assertEqual(package.product_version(), ET.parse(ROOT / 'Argus.Web/Argus.Web.csproj').findtext('./PropertyGroup/Version'))

    @patch.object(package, 'run', side_effect=AssertionError('Invalid version reached publishing'))
    def test_invalid_versions_rejected_before_creating_output(self, _run):
        with tempfile.TemporaryDirectory(prefix='argus-version-') as temporary:
            for index, version in enumerate(('', '1', '1.0', '1.0.0.0', '01.0.0', '1..0', '1.0.0\n', '1.0.0-preview')):
                output = Path(temporary) / f'output-{index}'
                with self.subTest(version=version):
                    with self.assertRaises(ValueError):
                        package.build(output, version)
                    self.assertFalse(output.exists())

    @patch.object(package, 'run', side_effect=AssertionError('Mismatched version reached publishing'))
    def test_mismatched_package_version_rejected_before_creating_output(self, _run):
        with tempfile.TemporaryDirectory(prefix='argus-version-') as temporary:
            output = Path(temporary) / 'output'
            with self.assertRaisesRegex(ValueError, 'match'):
                package.build(output, '999.0.0')
            self.assertFalse(output.exists())


if __name__ == '__main__':
    unittest.main()
