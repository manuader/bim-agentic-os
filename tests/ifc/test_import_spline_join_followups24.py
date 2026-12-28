"""P8-66: the lookup rule of `strays` named, two more lookups of `outcome` seen, an owner that is not a dotted name
refused, one owner rule shared by `calls` and `helpers`, the scoped getsource patch shown after its side_effect returns,
the not-seen dict of followups23 renamed.

- Lookup rule: `lookup` of followups21 reads the call and the subscript, not what they reach, so
  `self.getattr(x, 'outcome')` on an unrelated object and `f().__dict__['outcome']` are lookups of `outcome` (planted
  as counted). Counting more is the safe side here: a stray is reported, never let through. The followups21 `lookup`
  docstring names the rule.
- More lookups: `locals()['outcome']` and `inspect.getattr_static(m, 'outcome')` (also a plain `getattr_static`) are
  now lookups `strays` gives (planted; each also fails the followups21 home test when added to spline_join_checks.py).
- Owner: `calls` of followups20 read the last part of `ast.unparse` of the owner, so `f().followups19.pin_problem(*PIN)`
  was a use. A use is the unsafe side (a non-use taken for one hides a missing check), so the owner must now be a
  dotted name, a name or names joined by dots (planted: `f().followups19.pin_problem` and
  `x[0].test_import_spline_join_followups19.pin_problem` are not uses; `pkg.followups19.pin_problem` still is).
- Shared rule: `calls` no longer repeats the last-part rule; it asks `module` of followups20 with `alias=True`, which
  also takes `followups<n>`. `helpers` keeps `module` without the alias, so a followups module re-exported under the
  name `followups16` stays pinned as not reported.
- After the side_effect: the spy of followups23 asked the patched inspect.getsource only from inside `fixed_source`.
  Here the test's wrapper around `calls` (`calls_then_ask`) asks inspect.getsource again while the plant runs, after
  the side_effect has returned (P8-68: the plant alone asks once), and every call is logged: the real source for
  another function, the fixed line for the budget pins test of followups19, each through `fixed_source`.
- Naming: the not-seen dict of followups23 is UNSEEN, so GAPS names only the not-reported cases of followups19,
  followups20 and followups21.

Pure Python but for the modules test_import_spline_join_followups11.py imports; the geometry kernel is not used.
"""
import ast
import inspect
import textwrap
import unittest
from unittest import mock

import test_import_spline_join_followups16 as followups16
import test_import_spline_join_followups17 as followups17
import test_import_spline_join_followups19 as followups19
import test_import_spline_join_followups20 as followups20
import test_import_spline_join_followups21 as followups21
import test_import_spline_join_followups23 as followups23

NAME = 'test_import_spline_join_followups24.py'
CHECK = followups19.SplineJoinFollowUps19.test_followups16_gives_the_budget_pins_line_number
BROAD = {  # lookups `strays` counts by their form alone
    'self.getattr': ("result = self.getattr(x, 'outcome')\n", [(1, "self.getattr(x, 'outcome')")]),
    'f().__dict__': ("result = f().__dict__['outcome']\n", [(1, "f().__dict__['outcome']")]),
}
SEEN = {  # lookups `strays` gives since P8-66
    'locals': ("def test(self):\n    result = locals()['outcome'](case)\n", [(2, "locals()['outcome']")]),
    'getattr_static': ("import inspect\n\n\ndef test(self):\n    result = inspect.getattr_static(m, 'outcome')(case)\n",
                       [(5, "inspect.getattr_static(m, 'outcome')")]),
    'plain getattr_static': ("result = getattr_static(m, 'outcome')\n", [(1, "getattr_static(m, 'outcome')")]),
}
FINE = {  # the same forms for another name
    'locals other': "result = locals()['refused']\n",
    'getattr_static other': "result = inspect.getattr_static(m, 'refused')\n",
}
REFUSED = {  # an owner that is not a dotted name, not a use
    'call': 'problem = f().followups19.pin_problem(*PIN)\n',
    'subscript': 'problem = x[0].test_import_spline_join_followups19.pin_problem(*PIN)\n',
}
USES = {  # dotted owners, still uses
    'alias': 'problem = followups19.pin_problem(*PIN)\n',
    'dotted alias': 'problem = pkg.followups19.pin_problem(*PIN)\n',
    'dotted module': 'problem = pkg.test_import_spline_join_followups19.pin_problem(*PIN)\n',
}


def other():
    """A function whose source the scoped patch must leave real."""
    return 'other'


def tree(obj):
    return ast.parse(textwrap.dedent(followups21.GETSOURCE(obj)))


class SplineJoinFollowUps24(unittest.TestCase):
    maxDiff = None

    def test_the_lookup_rule_is_named(self):
        for name, (text, found) in BROAD.items():
            self.assertEqual(found, followups21.strays(text), name)
        doc = ' '.join(followups21.lookup.__doc__.split())
        for text in ("`self.getattr(x, 'outcome')`", "`f().__dict__['outcome']`", 'not what they reach'):
            self.assertIn(text, doc)

    def test_locals_and_getattr_static_are_seen(self):
        for name, (text, found) in SEEN.items():
            self.assertEqual(found, followups21.strays(text), name)
        for name, text in FINE.items():
            self.assertEqual([], followups21.strays(text), name)
        check = followups21.SplineJoinFollowUps21('test_outcome_has_a_home_the_check_sees')
        for name, (text, found) in SEEN.items():
            with mock.patch.object(followups21, 'sources', return_value=followups23.planted(text)):
                result = followups16.outcome(check)
            self.assertEqual(1, len(result.failures), (name, result.errors))
            self.assertIn(found[0][1], result.failures[0][1], name)
        doc = ' '.join(followups21.lookup.__doc__.split())
        self.assertIn("`locals()['outcome']`", doc)
        self.assertIn("`inspect.getattr_static(<x>, 'outcome')`", doc)

    def test_an_owner_that_is_not_a_dotted_name_is_refused(self):
        for name, text in REFUSED.items():
            self.assertFalse(followups20.calls(text, 'pin_problem'), name)
        for name, text in USES.items():
            self.assertTrue(followups20.calls(text, 'pin_problem'), name)
        doc = ' '.join(followups20.calls.__doc__.split())
        self.assertIn('`f().followups19.pin_problem`', doc)
        self.assertIn('dotted name', doc)

    def test_calls_and_helpers_share_the_owner_rule(self):
        self.assertTrue(followups20.module('pkg.followups19', alias=True))
        self.assertTrue(followups20.module('pkg.test_import_spline_join_followups19', alias=True))
        self.assertFalse(followups20.module('pkg.followups19'))
        self.assertFalse(followups20.module('pkg.my_followups19', alias=True))
        used = {ast.unparse(n.func) for n in ast.walk(tree(followups20.calls)) if isinstance(n, ast.Call)}
        self.assertIn('module', used)
        self.assertNotIn('rpartition', followups21.GETSOURCE(followups20.calls))
        for name, text in followups20.GAPS.items():
            self.assertEqual([], followups20.runs_twice(text), f'{name}: the gap is pinned as not reported')

    def test_the_scoped_patch_holds_after_the_side_effect_returns(self):
        asked, later = [], {}
        scoped, real_calls = followups21.fixed_source, followups20.calls

        def spy(obj):
            source = scoped(obj)
            asked.append(obj)
            return source

        def calls_then_ask(text, name):
            later['other'] = inspect.getsource(other)  # the side_effect has returned the text already
            later['check'] = inspect.getsource(CHECK)
            return real_calls(text, name)

        plant = followups21.SplineJoinFollowUps21('test_followups20_fails_on_a_fixed_line_with_the_name_in_a_comment')
        with mock.patch.object(followups21, 'fixed_source', side_effect=spy), \
                mock.patch.object(followups20, 'calls', side_effect=calls_then_ask):
            result = followups16.outcome(plant)
        self.assertEqual([], result.failures + result.errors)
        self.assertEqual([CHECK, other, CHECK], asked)
        self.assertEqual(followups21.GETSOURCE(other), later['other'])
        self.assertEqual(followups21.FIXED, later['check'])
        self.assertIs(followups21.GETSOURCE, inspect.getsource)

    def test_the_followups23_not_seen_dict_is_unseen(self):
        self.assertFalse(hasattr(followups23, 'GAPS'))
        self.assertEqual({'globals', '__getattribute__', 'attrgetter'}, set(followups23.UNSEEN))
        self.assertIn('UNSEEN, pinned as not seen', ' '.join(followups23.__doc__.split()))

    def test_the_docs_say_so(self):
        self.assertIn(NAME, followups17.WIDE)
        text = followups16.paragraph(NAME, followups16.docs_text())
        for phrase in ('(P8-66)', "`self.getattr(x, 'outcome')`", "`f().__dict__['outcome']`", "`locals()['outcome']`",
                       "`inspect.getattr_static(m, 'outcome')`", '`f().followups19.pin_problem`', 'dotted name',
                       '`alias=True`', 'after the side_effect', 'UNSEEN'):
            self.assertIn(phrase, text)


if __name__ == '__main__':
    unittest.main()
