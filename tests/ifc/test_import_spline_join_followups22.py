"""P8-62: the homes of `outcome` read in spline_join_checks.py too, the owner of a pin_problem call, the getsource patch
of the fixed-line plant scoped to one function, `getattr(mod, 'outcome')` seen as a stray.

- Homes: `homes` of followups21 read only test_import_spline_join*.py, so a `def outcome` added to
  spline_join_checks.py, the module the spline join tests share, went unseen. `sources` of followups21 now gives
  spline_join_checks.py and every test_import_spline_join*.py, and `homes` and the stray scan read it (planted: a
  `def outcome` added to spline_join_checks.py fails the followups21 test).
- Owner: `calls` of followups20 counted any attribute named pin_problem, so `other.pin_problem(*PIN)` was a use. It now
  counts a plain name, or an attribute of a followups module: a name test_import_spline_join_followups<n> (the last
  part of a dotted name) or `followups<n>`, the alias the spline join tests give one (planted: `other.pin_problem` and
  `self.pin_problem` are not uses). The over-match is named: any name `followups<n>` is taken for a followups module by
  its name alone, not by what it is bound to.
- Scoped patch: the fixed-line plant of followups21 patched inspect.getsource for every call. It now gives the fixed
  line only for the budget pins test of followups19 (`fixed_source`, the side_effect, checks its argument) and the real
  source for any other (planted).
- getattr: `strays` of followups21 now also gives each `getattr(<x>, 'outcome')`, a lookup the run-once check does not
  read (planted).
- Docstring: the followups21 docstring says `calls` raises a SyntaxError on unparsable source (it parses with ast).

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

NAME = 'test_import_spline_join_followups22.py'
HOME = '\n\ndef outcome(case):\n    return case\n'
LOOKUP = ('import spline_join_checks as checks\n\n\ndef test(self):\n'
          "    result = getattr(checks, 'outcome')(case)\n")
OWNED = {  # a call of pin_problem through a followups module
    'alias': 'problem = followups19.pin_problem(*PIN)\n',
    'module': 'problem = test_import_spline_join_followups19.pin_problem(*PIN)\n',
    'dotted': 'problem = tests.ifc.test_import_spline_join_followups19.pin_problem(*PIN)\n',
    'name': 'problem = pin_problem(*PIN)\n',
}
NOT_OWNED = {  # pin_problem through any other object
    'other': 'problem = other.pin_problem(*PIN)\n',
    'self': 'problem = self.pin_problem(*PIN)\n',
    'not a module': 'problem = followups.pin_problem(*PIN)\n',
}


def planted(name, extra):
    """The sources of followups21 with `extra` added to the end of module `name`."""
    texts = dict(followups21.sources())
    texts[name] += extra
    return texts


class SplineJoinFollowUps22(unittest.TestCase):
    maxDiff = None

    def test_homes_read_spline_join_checks(self):
        texts = followups21.sources()
        self.assertIn('spline_join_checks', texts)
        self.assertIn('test_import_spline_join_followups16', texts)
        self.assertEqual([], [n for n in followups21.homes() if not followups20.module(n)])
        home = planted('spline_join_checks', HOME)
        self.assertIn('spline_join_checks', followups21.homes(home))
        check = followups21.SplineJoinFollowUps21('test_outcome_has_a_home_the_check_sees')
        self.assertEqual([], followups16.outcome(check).failures)
        with mock.patch.object(followups21, 'sources', return_value=home):
            result = followups16.outcome(check)
        self.assertEqual(1, len(result.failures), result.errors)
        self.assertIn('spline_join_checks', result.failures[0][1])

    def test_pin_problem_counts_only_through_a_followups_module(self):
        for name, text in OWNED.items():
            self.assertTrue(followups20.calls(text, 'pin_problem'), name)
        for name, text in NOT_OWNED.items():
            self.assertFalse(followups20.calls(text, 'pin_problem'), name)
        doc = ' '.join(followups20.calls.__doc__.split())
        self.assertIn('over-match', doc)
        self.assertIn('`followups<n>`', doc)
        with self.assertRaises(SyntaxError):
            followups20.calls('def (', 'pin_problem')
        doc = ' '.join(followups21.__doc__.split())
        self.assertIn('`calls` raises a SyntaxError on unparsable source', doc)

    def test_the_fixed_line_plant_patches_one_function(self):
        check = followups19.SplineJoinFollowUps19.test_followups16_gives_the_budget_pins_line_number
        self.assertEqual(followups21.FIXED, followups21.fixed_source(check))
        self.assertEqual(inspect.getsource(planted), followups21.fixed_source(planted))
        plant = followups21.SplineJoinFollowUps21.test_followups20_fails_on_a_fixed_line_with_the_name_in_a_comment
        patches = [node for node in ast.walk(ast.parse(textwrap.dedent(inspect.getsource(plant))))
                   if isinstance(node, ast.Call) and node.args
                   and isinstance(node.args[0], ast.Constant) and node.args[0].value == 'inspect.getsource']
        self.assertEqual(1, len(patches))
        self.assertEqual(['side_effect'], [k.arg for k in patches[0].keywords])
        self.assertEqual('fixed_source', ast.unparse(patches[0].keywords[0].value))

    def test_strays_see_getattr_outcome(self):
        self.assertEqual([(5, "getattr(checks, 'outcome')")], followups21.strays(LOOKUP))
        self.assertEqual([(1, "getattr(followups16, 'outcome', None)")],
                         followups21.strays("found = getattr(followups16, 'outcome', None)\n"))
        self.assertEqual([], followups21.strays("found = getattr(checks, 'refused')\n"))
        check = followups21.SplineJoinFollowUps21('test_outcome_has_a_home_the_check_sees')
        with mock.patch.object(followups21, 'sources', return_value=planted('spline_join_checks', '\n' + LOOKUP)):
            result = followups16.outcome(check)
        self.assertEqual(1, len(result.failures), result.errors)
        self.assertIn("getattr(checks, 'outcome')", result.failures[0][1])

    def test_the_docs_say_so(self):
        self.assertIn(NAME, followups17.WIDE)
        text = followups16.paragraph(NAME, followups16.docs_text())
        for phrase in ('(P8-62)', 'spline_join_checks.py', '`other.pin_problem`', '`followups<n>`', 'over-match',
                       'side_effect', "`getattr(mod, 'outcome')`", 'SyntaxError'):
            self.assertIn(phrase, text)


if __name__ == '__main__':
    unittest.main()
