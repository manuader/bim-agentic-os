"""P8-64: the followups21 docstring narrowed to the owner rule, a dotted alias counted, other lookups of `outcome` seen
as strays, the scoped getsource patch shown by behaviour, the named over-match planted.

- Docstring: the followups21 docstring said `calls` of followups20 counts `pin_problem` as "a name or an attribute"; it
  now says a plain name or an attribute of a followups module, as `calls` has done since P8-62.
- Dotted alias: `calls` took `followups<n>` for a followups module only when it was the whole owner, so
  `pkg.followups19.pin_problem(*PIN)` was not a use where `pkg.test_import_spline_join_followups19.pin_problem(*PIN)`
  was. It now reads the last part of a dotted owner for both names (planted: both count; `pkg.other.pin_problem` does
  not).
- Other lookups: `strays` of followups21 gave `<name>.outcome` and `getattr(<x>, 'outcome')` only. It now also gives
  `builtins.getattr(<x>, 'outcome')` (any getattr reached as an attribute), `vars(<x>)['outcome']` and
  `<x>.__dict__['outcome']` (planted: each, and each fails the followups21 home test when added to
  spline_join_checks.py). UNSEEN, pinned as not seen: `globals()['outcome']`, `<x>.__getattribute__('outcome')` and
  `operator.attrgetter('outcome')` (seen since P8-68, test_import_spline_join_followups25.py).
- Behaviour of the scoped patch: P8-62 pinned by ast that the fixed-line plant of followups21 patches
  inspect.getsource with `side_effect=fixed_source`. Here the plant runs with a spy in place of `fixed_source` that,
  on its first call, asks the patched inspect.getsource for the source of another function and of the budget pins test
  of followups19: the first is the real source, the second the fixed line (a patch that gives the fixed line for every
  object fails it).
- Over-match: the owner rule of `calls` takes any name `followups<n>` for a followups module by its name alone, so
  `followups99 = other` then `followups99.pin_problem(*PIN)` is counted (planted as counted; refused since P8-68, which
  reads the binding of the name).

Pure Python but for the modules test_import_spline_join_followups11.py imports; the geometry kernel is not used.
"""
import inspect
import unittest
from unittest import mock

import test_import_spline_join_followups16 as followups16
import test_import_spline_join_followups17 as followups17
import test_import_spline_join_followups19 as followups19
import test_import_spline_join_followups20 as followups20
import test_import_spline_join_followups21 as followups21

NAME = 'test_import_spline_join_followups23.py'
CHECK = followups19.SplineJoinFollowUps19.test_followups16_gives_the_budget_pins_line_number
DOTTED = {  # a dotted owner whose last part names a followups module, counted
    'dotted alias': 'problem = pkg.followups19.pin_problem(*PIN)\n',
    'dotted module': 'problem = pkg.test_import_spline_join_followups19.pin_problem(*PIN)\n',
}
NOT_OWNED = {  # a dotted owner whose last part is another name, not counted
    'dotted other': 'problem = pkg.other.pin_problem(*PIN)\n',
    'alias first': 'problem = followups19.other.pin_problem(*PIN)\n',
    'alias in a name': 'problem = pkg.my_followups19.pin_problem(*PIN)\n',
}
OVER_MATCH = 'followups99 = other\nproblem = followups99.pin_problem(*PIN)\n'  # refused by its binding (P8-68)
LOOKUPS = {  # lookups of outcome that strays() gives
    'builtins.getattr': ("import builtins\n\n\ndef test(self):\n    result = builtins.getattr(m, 'outcome')(case)\n",
                         [(5, "builtins.getattr(m, 'outcome')")]),
    'vars': ("def test(self):\n    result = vars(m)['outcome'](case)\n", [(2, "vars(m)['outcome']")]),
    '__dict__': ("def test(self):\n    result = m.__dict__['outcome'](case)\n", [(2, "m.__dict__['outcome']")]),
}
UNSEEN = {  # lookups of outcome that strays() did not give before P8-68 (the docstring names them)
    'globals': "result = globals()['outcome'](case)\n",
    '__getattribute__': "result = m.__getattribute__('outcome')(case)\n",
    'attrgetter': "result = operator.attrgetter('outcome')(m)(case)\n",
}
FINE = {  # lookups of another name, or of outcome in a plain dict
    'vars other': "result = vars(m)['refused']\n",
    '__dict__ other': "result = m.__dict__['refused']\n",
    'builtins.getattr other': "result = builtins.getattr(m, 'refused')\n",
    'plain dict': "result = found['outcome']\n",
}


def planted(extra):
    """The sources of followups21 with `extra` added to the end of spline_join_checks."""
    texts = dict(followups21.sources())
    texts['spline_join_checks'] += '\n' + extra
    return texts


def other():
    """A function whose source the scoped patch must leave real."""
    return 'other'


class SplineJoinFollowUps23(unittest.TestCase):
    maxDiff = None

    def test_the_followups21_docstring_names_the_owner_rule(self):
        doc = ' '.join(followups21.__doc__.split())
        self.assertIn('`pin_problem` counts as a plain name or an attribute of a followups module', doc)
        self.assertNotIn('(a name or an attribute)', doc)

    def test_a_dotted_alias_counts_like_a_dotted_module(self):
        for name, text in DOTTED.items():
            self.assertTrue(followups20.calls(text, 'pin_problem'), name)
        for name, text in NOT_OWNED.items():
            self.assertFalse(followups20.calls(text, 'pin_problem'), name)
        doc = ' '.join(followups20.calls.__doc__.split())
        self.assertIn('`pkg.followups19.pin_problem`', doc)

    def test_strays_see_other_lookups_of_outcome(self):
        for name, (text, found) in LOOKUPS.items():
            self.assertEqual(found, followups21.strays(text), name)
        for name, text in FINE.items():
            self.assertEqual([], followups21.strays(text), name)
        check = followups21.SplineJoinFollowUps21('test_outcome_has_a_home_the_check_sees')
        for name, (text, found) in LOOKUPS.items():
            with mock.patch.object(followups21, 'sources', return_value=planted(text)):
                result = followups16.outcome(check)
            self.assertEqual(1, len(result.failures), (name, result.errors))
            self.assertIn(found[0][1], result.failures[0][1], name)
        doc = ' '.join(__doc__.split())
        for text in ("`globals()['outcome']`", "`<x>.__getattribute__('outcome')`", "`operator.attrgetter('outcome')`"):
            self.assertIn(text, doc)

    def test_the_scoped_patch_gives_the_real_source_while_the_plant_runs(self):
        seen = {}
        scoped = followups21.fixed_source

        def spy(obj):
            if not seen:
                seen['busy'] = True  # the calls below come back here through the patched getsource
                seen['other'] = inspect.getsource(other)
                seen['check'] = inspect.getsource(CHECK)
            return scoped(obj)

        plant = followups21.SplineJoinFollowUps21('test_followups20_fails_on_a_fixed_line_with_the_name_in_a_comment')
        with mock.patch.object(followups21, 'fixed_source', side_effect=spy):
            result = followups16.outcome(plant)
        self.assertEqual([], result.failures + result.errors)
        self.assertIn('other', seen, 'the plant did not call fixed_source')
        self.assertEqual(followups21.GETSOURCE(other), seen['other'])
        self.assertEqual(followups21.FIXED, seen['check'])
        self.assertIs(followups21.GETSOURCE, inspect.getsource)

    def test_the_named_over_match_is_refused_by_its_binding(self):
        self.assertFalse(followups20.calls(OVER_MATCH, 'pin_problem'))
        doc = ' '.join(followups20.calls.__doc__.split())
        self.assertIn('over-match', doc)
        self.assertIn('by its name alone', doc)

    def test_the_docs_say_so(self):
        self.assertIn(NAME, followups17.WIDE)
        text = followups16.paragraph(NAME, followups16.docs_text())
        for phrase in ('(P8-64)', 'a plain name or an attribute of a followups module', '`pkg.followups19.pin_problem`',
                       "`builtins.getattr(m, 'outcome')`", "`vars(m)['outcome']`", "`m.__dict__['outcome']`",
                       "`globals()['outcome']`", 'spy', '`followups99 = other`'):
            self.assertIn(phrase, text)


if __name__ == '__main__':
    unittest.main()
