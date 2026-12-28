"""P8-68: the spy wording of followups24 matched to what makes the calls, the refused owners of the `calls` docstring
planted, the last three lookups of `outcome` seen, a bound `followups<n>` read by its binding.

- Spy wording: the followups24 docstring and its docs paragraph said the followups20 test run by the plant asks
  inspect.getsource again after the side_effect has returned. The test's wrapper around `calls` (`calls_then_ask`)
  makes those calls; the plant alone asks once, for the budget pins test of followups19 (planted: the plant run with
  the spy and no wrapper asks `[CHECK]` only). Both now name the wrapper.
- Docstring and plant: every owner the `calls` docstring of followups20 names as not counted is planted as refused here,
  `x[0].followups19.pin_problem` among them (followups24 planted `x[0].test_import_spline_join_followups19` only).
- Lookups: `lookup` of followups21 now also sees `globals()['outcome']`, `<x>.__getattribute__('outcome')` (also
  `object.__getattribute__(<x>, 'outcome')`) and `operator.attrgetter('outcome')` (also a plain `attrgetter`, a later
  argument and a dotted path ending in `.outcome`), the three UNSEEN of followups23 (planted; each also fails the
  followups21 home test when added to spline_join_checks.py). The lookup docstring names them and no longer says
  "Not seen".
- Binding: `calls` reads what the first name of the owner is bound to in the text. Bound by anything but an import
  (an assignment, a for or with target, an argument, a walrus) it is not a followups module, so `followups99 = other`
  then `followups99.pin_problem(*PIN)` is refused (planted; followups23 planted it as counted). Bound by an import, the
  imported name takes its place (`import other as followups99` is refused,
  `import test_import_spline_join_followups19 as followups19` is a use). A name the text does not bind (a method read
  alone, as the budget pins test is) is still taken by its name alone: the over-match left.

Pure Python but for the modules test_import_spline_join_followups11.py imports; the geometry kernel is not used.
"""
import inspect
import re
import unittest
from unittest import mock

import test_import_spline_join_followups16 as followups16
import test_import_spline_join_followups17 as followups17
import test_import_spline_join_followups19 as followups19
import test_import_spline_join_followups20 as followups20
import test_import_spline_join_followups21 as followups21
import test_import_spline_join_followups23 as followups23
import test_import_spline_join_followups24 as followups24

NAME = 'test_import_spline_join_followups25.py'
CHECK = followups19.SplineJoinFollowUps19.test_followups16_gives_the_budget_pins_line_number
PLANT = 'test_followups20_fails_on_a_fixed_line_with_the_name_in_a_comment'
WRAPPER = "the test's wrapper around `calls` (`calls_then_ask`)"
OLD_DOCS = 'the followups20 test the plant runs asks inspect.getsource again'
OLD_DOC = 'the followups20 test run by the plant calls inspect.getsource again'
REFUSED = {  # owners the calls docstring names as not counted
    'call': 'problem = f().followups19.pin_problem(*PIN)\n',
    'subscript alias': 'problem = x[0].followups19.pin_problem(*PIN)\n',
    'subscript module': 'problem = x[0].test_import_spline_join_followups19.pin_problem(*PIN)\n',
    'other': 'problem = other.pin_problem(*PIN)\n',
}
SEEN = {  # lookups `strays` gives since P8-68
    'globals': ("def test(self):\n    result = globals()['outcome'](case)\n", [(2, "globals()['outcome']")]),
    '__getattribute__': ("result = m.__getattribute__('outcome')(case)\n", [(1, "m.__getattribute__('outcome')")]),
    'object.__getattribute__': ("result = object.__getattribute__(m, 'outcome')\n",
                                [(1, "object.__getattribute__(m, 'outcome')")]),
    'attrgetter': ("import operator\n\n\ndef test(self):\n    result = operator.attrgetter('outcome')(m)(case)\n",
                   [(5, "operator.attrgetter('outcome')")]),
    'plain attrgetter': ("result = attrgetter('outcome')(m)\n", [(1, "attrgetter('outcome')")]),
    'later argument': ("result = attrgetter('name', 'outcome')(m)\n", [(1, "attrgetter('name', 'outcome')")]),
    'dotted path': ("result = attrgetter('checks.outcome')(m)\n", [(1, "attrgetter('checks.outcome')")]),
}
FINE = {  # the same forms for another name
    'globals other': "result = globals()['refused']\n",
    '__getattribute__ other': "result = m.__getattribute__('refused')\n",
    'attrgetter other': "result = operator.attrgetter('refused')(m)\n",
    'attrgetter in a name': "result = operator.attrgetter('outcomes')(m)\n",
    'plain dict': "result = found['outcome']\n",
}
BOUND = {  # `followups<n>` bound to something else in the text, not a use
    'assignment': followups23.OVER_MATCH,
    'annotated': 'followups99: object = other\nproblem = followups99.pin_problem(*PIN)\n',
    'for target': 'for followups99 in others:\n    problem = followups99.pin_problem(*PIN)\n',
    'with target': 'with open(x) as followups99:\n    problem = followups99.pin_problem(*PIN)\n',
    'argument': 'def test(followups99):\n    problem = followups99.pin_problem(*PIN)\n',
    'walrus': 'if (followups99 := other):\n    problem = followups99.pin_problem(*PIN)\n',
    'import other as': 'import other as followups99\nproblem = followups99.pin_problem(*PIN)\n',
    'from other import as': 'from pkg import other as followups99\nproblem = followups99.pin_problem(*PIN)\n',
    'dotted owner': 'pkg = other\nproblem = pkg.followups19.pin_problem(*PIN)\n',
    'import and assignment': ('import test_import_spline_join_followups19 as followups19\nfollowups19 = other\n'
                              'problem = followups19.pin_problem(*PIN)\n'),
}
IMPORTED = {  # `followups<n>` bound by an import of a followups module, a use
    'import as': ('import test_import_spline_join_followups19 as followups19\n'
                  'problem = followups19.pin_problem(*PIN)\n'),
    'dotted import as': ('import tests.ifc.test_import_spline_join_followups19 as followups19\n'
                         'problem = followups19.pin_problem(*PIN)\n'),
    'from import as': ('from tests.ifc import test_import_spline_join_followups19 as followups19\n'
                       'problem = followups19.pin_problem(*PIN)\n'),
    'import': ('import tests.ifc.test_import_spline_join_followups19\n'
               'problem = tests.ifc.test_import_spline_join_followups19.pin_problem(*PIN)\n'),
    'unbound': 'problem = followups99.pin_problem(*PIN)\n',
}


def doc(obj):
    return ' '.join(obj.__doc__.split())


class SplineJoinFollowUps25(unittest.TestCase):
    maxDiff = None

    def test_the_spy_wording_names_the_wrapper(self):
        asked = []
        scoped = followups21.fixed_source

        def spy(obj):
            asked.append(obj)
            return scoped(obj)

        plant = followups21.SplineJoinFollowUps21(PLANT)
        with mock.patch.object(followups21, 'fixed_source', side_effect=spy):
            result = followups16.outcome(plant)
        self.assertEqual([], result.failures + result.errors)
        self.assertEqual([CHECK], asked, 'the plant alone asks inspect.getsource once')
        test = followups24.SplineJoinFollowUps24.test_the_scoped_patch_holds_after_the_side_effect_returns
        source = followups21.GETSOURCE(test)
        self.assertIn('def calls_then_ask(text, name):', source)
        text = followups16.paragraph(followups24.NAME, followups16.docs_text())
        self.assertIn(WRAPPER, text)
        self.assertNotIn(OLD_DOCS, text)
        self.assertIn(WRAPPER, doc(followups24))
        self.assertNotIn(OLD_DOC, doc(followups24))

    def test_the_refused_owners_of_the_calls_docstring_are_planted(self):
        named = re.search(r'so ((?:`[^`]+`(?:, | and )?)+) are not counted', doc(followups20.calls))
        self.assertIsNotNone(named, 'the calls docstring names no refused owner')
        forms = re.findall(r'`([^`]+)`', named[1])
        self.assertIn('x[0].followups19.pin_problem', forms)
        planted = {text.split(' = ', 1)[1].split('(*PIN)')[0] for text in REFUSED.values()}
        self.assertEqual(set(), set(forms) - planted)
        for name, text in REFUSED.items():
            self.assertFalse(followups20.calls(text, 'pin_problem'), name)

    def test_the_last_lookups_are_seen(self):
        for name, (text, found) in SEEN.items():
            self.assertEqual(found, followups21.strays(text), name)
        for name, text in followups23.UNSEEN.items():
            self.assertEqual(1, len(followups21.strays(text)), name)
        for name, text in FINE.items():
            self.assertEqual([], followups21.strays(text), name)
        check = followups21.SplineJoinFollowUps21('test_outcome_has_a_home_the_check_sees')
        for name, (text, found) in SEEN.items():
            with mock.patch.object(followups21, 'sources', return_value=followups23.planted(text)):
                result = followups16.outcome(check)
            self.assertEqual(1, len(result.failures), (name, result.errors))
            self.assertIn(found[0][1], result.failures[0][1], name)
        lookup = doc(followups21.lookup)
        for text in ("`globals()['outcome']`", "`<x>.__getattribute__('outcome')`", "`operator.attrgetter('outcome')`",
                     '(P8-68)'):
            self.assertIn(text, lookup)
        self.assertNotIn('Not seen', lookup)
        self.assertIn("`globals()['outcome']`", doc(followups21.strays))

    def test_a_bound_name_is_read_by_its_binding(self):
        for name, text in BOUND.items():
            self.assertFalse(followups20.calls(text, 'pin_problem'), name)
        for name, text in IMPORTED.items():
            self.assertTrue(followups20.calls(text, 'pin_problem'), name)
        calls = doc(followups20.calls)
        for text in ('binding', '`followups99 = other`', '(P8-68)', 'by its name alone', 'over-match'):
            self.assertIn(text, calls)
        self.assertNotIn('not by what it is bound to', calls)

    def test_the_docs_say_so(self):
        self.assertIn(NAME, followups17.WIDE)
        text = followups16.paragraph(NAME, followups16.docs_text())
        for phrase in ('(P8-68)', WRAPPER, '`x[0].followups19.pin_problem`', "`globals()['outcome']`",
                       "`m.__getattribute__('outcome')`", "`operator.attrgetter('outcome')`", '`followups99 = other`',
                       'binding', 'by its name alone'):
            self.assertIn(phrase, text)
        for phrase in ('planted as counted', 'not seen', 'Not seen'):
            self.assertNotIn(phrase, text)
        older = followups16.paragraph(followups23.NAME, followups16.docs_text())
        self.assertIn('refused since P8-68', older)


if __name__ == '__main__':
    unittest.main()
