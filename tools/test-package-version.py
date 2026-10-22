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
