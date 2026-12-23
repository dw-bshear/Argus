"""Portable source contracts only; not native IIS/Kerberos acceptance.

Run: python3 Argus.Tests/test_windows_auth_markup.py
"""
from pathlib import Path
import re
import unittest

ROOT = Path(__file__).resolve().parents[1]
PAGES = ROOT / "Argus.Web/Pages/Admin"


class WindowsAuthenticationMarkupTests(unittest.TestCase):
    def test_general_replaces_directory_with_windows_status(self):
        page = (PAGES / "Settings.cshtml").read_text()
        self.assertNotIn('name="_DirectorySettings"', page)
        self.assertIn("Model.WindowsAuthenticationAvailable", page)
        self.assertIn('href="#settings-users"', page)
        self.assertIn('name="_DatabaseSettings"', page)

    def test_mapping_forms_are_independent_anchored_posts(self):
        path = PAGES / "_WindowsGroups.cshtml"
        self.assertTrue(path.exists(), "Windows group mapping partial is missing")
        markup = path.read_text()
        self.assertIn("Model.WindowsGroups", markup)
        forms = re.findall(r"<form\b[^>]*>[\s\S]*?</form>", markup)
        self.assertEqual(2, len(forms))
        for form, handler in zip(forms, ["AddWindowsGroup", "RemoveWindowsGroup"]):
            self.assertIn('method="post"', form)
            self.assertIn(f'asp-page-handler="{handler}"', form)
            self.assertIn('asp-fragment="settings-users"', form)
            self.assertEqual(1, form.count("<form"), "Nested form")
        self.assertIn('name="groupName"', forms[0])
        self.assertIn('name="roleId"', forms[0])
        for role, name in [(1, "View"), (2, "User"), (3, "Administrator")]:
            self.assertIn(f'<option value="{role}">{name}</option>', forms[0])
        self.assertIn('name="sid" value="@group.Sid"', forms[1])
        self.assertIn("@group.Name", markup)
        self.assertIn("@group.Sid", markup)
        self.assertIn("RoleName(group.RoleId)", markup)
        self.assertIn("Highest", markup)
        self.assertIn("local recovery administrator", markup)

    def test_user_sources_and_managed_roles_are_explicit(self):
        markup = (PAGES / "_UserManagement.cshtml").read_text()
        self.assertIn('<partial name="_WindowsGroups" model="Model" />', markup)
        self.assertLess(markup.index('name="_WindowsGroups"'), markup.index('id="create-local-user-toggle"'))
        self.assertIn('new[] { "Local", "Windows", "Directory" }', markup)
        self.assertIn('user.Source == "Windows"', markup)
        self.assertIn('user.Source == "Directory"', markup)
        self.assertIn('name="roleId" value="@user.RoleId"', markup)
        self.assertIn("Group-managed", markup)
        self.assertIn("Retired LDAP account", markup)
        self.assertRegex(markup, r'if \(user.Source == "Directory"\)[\s\S]*?Retired LDAP account[\s\S]*?else[\s\S]*?asp-page-handler="EditUser"')

    def test_deployment_documents_current_security_boundary(self):
        text = (ROOT / "docs/windows-authentication.md").read_text() if (ROOT / "docs/windows-authentication.md").exists() else ""
        for term in ["AutomaticAuthentication=false", "Anonymous Authentication", "Windows Authentication", "Authentication:WindowsEnabled", "/LocalLogin", "/SignedOut", "Windows:Group:<SID>", "S-1-5-21-", "Tailscale", "SPN", "Linux", "NTLM", "no user", "SID"]:
            self.assertIn(term, text)

    def test_long_windows_usernames_scroll_inside_the_mobile_table(self):
        css = (ROOT / "Argus.Web/wwwroot/css/settings-access.css").read_text()
        self.assertIn(".user-management > .user-table-scroll > .user-table { min-width:42rem; }", css)


if __name__ == "__main__":
    unittest.main(verbosity=2)
