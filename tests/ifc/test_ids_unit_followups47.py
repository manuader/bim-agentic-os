"""IDS unit follow-ups 47 (P10-180), on stand-ins.

The follow-ups 39 docstring's quoted negation counts as one, a key phrase that fails on counts as none or two
(planted). The follow-ups 42 docstring names Normalised, and the class it names must spell a `builtins.isinstance`
call `isinstance` and change nothing else, so a rename to another class fails (planted). The P10-177 alias phrase of
the IDS notes names `from builtins import isinstance as i`, so another alias swapped in fails (planted). A LONGEST
that follow-ups 46 LENGTHS cannot spell raises an AssertionError, never a KeyError (planted). The known limits of
builtin_isinstance are cut to their fact, and a subject swap still fails (planted)."""
import ast
import re
import unittest
from unittest import mock

import test_ids_partof as partof
import test_ids_unit_followups4 as followups4
import test_ids_unit_followups13 as followups13
import test_ids_unit_followups17 as followups17
import test_ids_unit_followups39 as followups39
import test_ids_unit_followups41 as followups41
import test_ids_unit_followups42 as followups42
import test_ids_unit_followups45 as followups45
import test_ids_unit_followups46 as followups46

HERE = followups17.HERE
COLUMNS = 120
# The follow-ups 39 docstring's quoted negation given another count: its key phrases fail on each.
COUNTS = (('counts as one', 'counts as none'), ('counts as one', 'counts as two'))
# The class the follow-ups 42 docstring names in parentheses, and other names put there: its key phrases fail on each.
NORMALISED = '`isinstance` (Normalised)'
RENAMES = (('(Normalised)', '(Guarded)'), ('(Normalised)', '(Respelt)'))
# The alias the P10-177 alias phrase names, and other aliases swapped in: the P10-177 key phrases fail on each.
ALIAS = '(`from builtins import isinstance as i`)'
OTHER_ALIASES = ('(`import builtins as b`)', '(`from builtins import isinstance as j`)',
                 '(`from numpy import isinstance as i`)')
# LONGEST values follow-ups 46 LENGTHS cannot spell.
UNSPELT = (0, 9, 16)
# The old known-limits phrase of builtin_isinstance, a rewording that keeps its fact and the old phrase fails on.
OLD_LIMIT = 'an alias bound by assignment (`i = isinstance`) or by getattr is not followed'
LIMIT_REWORDING = ('an alias bound by assignment', 'a name bound by assignment')
# Each known limit given another subject: the cut phrases still fail on them.
LIMIT_SUBJECTS = (('bound by assignment (`i', 'bound by import (`i'), ('or by getattr is', 'or by setattr is'),
                  ('`from builtins import isinstance as i` is', '`from numpy import isinstance as i` is'),
                  ('a shadowed isinstance is', 'a shadowed len is'))
# The messages of the cut test for an old text not found once and a swap still held, so a plant can expect them rather
# than unittest's own texts (P10-182).
LIMIT_NOT_ONCE = 'the old text of a limit swap is not found once'
LIMIT_HELD = 'a limit swap is still held'
# The P10-180 module docstring of follow-ups 47 and the facts of it turned around or given another number.
DOCSTRING47 = ("The follow-ups 39 docstring's quoted negation counts as one", 'fails on counts as none or two',
               'The follow-ups 42 docstring names Normalised', 'so a rename to another class fails',
               'names `from builtins import isinstance as i`', 'so another alias swapped in fails',
               'cannot spell raises an AssertionError', 'never a KeyError',
               'The known limits of builtin_isinstance are cut to their fact', 'and a subject swap still fails')
DOCSTRING47_SWAPS = (('39 docstring', '40 docstring'), ('negation counts as one', 'negation counts as two'),
                     ('fails on counts as none', 'passes on counts as none'),
                     ('docstring names Normalised', 'docstring names Guarded'),
                     ('another class fails', 'another class passes'),
                     ('names `from builtins import isinstance as i`', 'names `import builtins as b`'),
                     ('swapped in fails', 'swapped in passes'),
                     ('raises an AssertionError', 'raises a KeyError'), ('never a KeyError', 'or a KeyError'),
                     ('cut to their fact', 'cut below their fact'), ('still fails', 'now passes'))


def notes():
    """Key phrases of the P10-180 paragraph of the IDS notes, each carrying its fact."""
    return ('Since P10-180 the follow-ups 39 docstring', 'quoted negation counts as one',
            'so counts as none or two fails', 'the follow-ups 42 docstring names Normalised',
            'so a rename to another class fails',
            'the P10-177 alias phrase names `from builtins import isinstance as i`', 'so another alias fails',
            'a LONGEST that LENGTHS cannot spell raises an AssertionError', 'never a KeyError',
            'the known limits of builtin_isinstance are cut to their fact',
            f'{followups46.length(followups46.LONGEST)} words or fewer each', 'and a subject swap still fails',
            'all planted in `tests/ifc/test_ids_unit_followups47.py`')


# The facts of the P10-180 paragraph turned around or given another number.
NOTES_SWAPS = (('Since P10-180 the follow-ups 39', 'Since P10-180 the follow-ups 40'),
               ('negation counts as one', 'negation counts as none'),
               ('negation counts as one', 'negation counts as two'), ('or two fails', 'or two passes'),
               ('docstring names Normalised', 'docstring names Guarded'),
               ('another class fails', 'another class passes'),
               ('alias phrase names `from builtins import isinstance as i`',
                'alias phrase names `import builtins as b`'),
               ('so another alias fails', 'so another alias passes'),
               ('raises an AssertionError', 'raises a KeyError'), ('never a KeyError', 'or a KeyError'),
               ('cut to their fact', 'cut below their fact'), ('twelve words or fewer', 'fifteen words or fewer'),
               ('a subject swap still fails', 'a subject swap now passes'),
               ('all planted in `tests/ifc/test_ids_unit_followups47.py`',
                'none planted in `tests/ifc/test_ids_unit_followups47.py`'))


def normalises(doc):
    """Whether the class folded `doc` names in parentheses after `isinstance` spells a `builtins.isinstance` call
    `isinstance` and changes nothing else, an `i(...)` call the default spelling does not name included (P10-181), and
    a `j(...)` call too (P10-182)."""
    named = re.search(r'`isinstance` \((\w+)\)', doc)
    kind = named and getattr(followups42, named.group(1), None)
    if not (isinstance(kind, type) and issubclass(kind, ast.NodeTransformer)):
        return False
    written = 'builtins.isinstance(node, kinds) and numpy.isinstance(node, kinds)'
    return ast.dump(ast.parse('isinstance(node, kinds) and numpy.isinstance(node, kinds)')) \
        == ast.dump(kind().visit(ast.parse(written))) \
        and all(ast.dump(ast.parse(unchanged)) == ast.dump(kind().visit(ast.parse(unchanged)))
                for unchanged in ('i(node, kinds)', 'j(node, kinds)'))


class StandIns(followups4.TemperatureStandIns, partof.Reporting):
    """The rules of P10-180: they need no IfcOpenShell nor numpy, so they run everywhere; a failure is also a CI
    annotation."""

    def test_the_follow_ups_39_docstring_counts_a_quoted_negation_as_one(self):
        doc = followups41.folded(followups39.__doc__)
        self.assertTrue(followups41.holds(doc, followups45.DOCSTRING))
        self.assertTrue(any(phrase.endswith('counts as one') for phrase in followups45.DOCSTRING))
        for old, new in COUNTS:
            with self.subTest(old=old, new=new):
                self.assertEqual(1, doc.count(old))
                self.assertFalse(followups41.holds(doc.replace(old, new), followups45.DOCSTRING))

    def test_the_follow_ups_42_docstring_names_the_class_that_normalises(self):
        doc = followups41.folded(followups42.__doc__)
        self.assertIn(NORMALISED, followups46.DOCSTRING42)
        self.assertTrue(followups41.holds(doc, followups46.DOCSTRING42))
        self.assertTrue(normalises(doc))
        for old, new in RENAMES:
            with self.subTest(old=old, new=new):
                self.assertEqual(1, doc.count(old))
                self.assertFalse(followups41.holds(doc.replace(old, new), followups46.DOCSTRING42))
                self.assertFalse(normalises(doc.replace(old, new)))
        # The class itself renamed, or another class under its name: the docstring no longer names it.
        with mock.patch.object(followups42, 'Normalised', followups42.Guarded):
            self.assertFalse(normalises(doc))
        with mock.patch.dict(followups42.__dict__):
            followups42.__dict__['Respelt'] = followups42.__dict__.pop('Normalised')
            self.assertFalse(normalises(doc))

    def test_the_p10_177_alias_phrase_names_its_alias(self):
        text = followups39.section()
        self.assertEqual(1, text.count(ALIAS))
        self.assertTrue(any(ALIAS in phrase and phrase.startswith('an alias of isinstance')
                            for phrase in followups45.paragraph()))
        self.assertTrue(followups41.holds(text, followups45.paragraph()))
        for other in OTHER_ALIASES:
            with self.subTest(other=other):
                self.assertFalse(followups41.holds(text.replace(ALIAS, other), followups45.paragraph()))
        self.assertIn((ALIAS, OTHER_ALIASES[0]), followups45.SWAPS)

    def test_a_longest_lengths_cannot_spell_is_a_clear_assertion(self):
        for longest in UNSPELT:
            with self.subTest(longest=longest):
                with mock.patch.object(followups46, 'LONGEST', longest):
                    with self.assertRaisesRegex(AssertionError, f'LENGTHS spells no {longest}:'):
                        followups46.notes()
                    name = 'test_the_p10_179_paragraph_holds_its_key_phrases_once'
                    with self.assertRaisesRegex(AssertionError, f'LENGTHS spells no {longest}:'):
                        getattr(followups46.StandIns(name), name)()
        self.assertEqual('twelve', followups46.length(12))

    def test_the_known_limits_are_cut_to_their_fact(self):
        doc = followups41.folded(followups42.builtin_isinstance.__doc__)
        self.assertTrue(followups41.holds(doc, followups45.LIMITS))
        self.assertNotIn(OLD_LIMIT, followups45.LIMITS)
        for phrase in followups45.LIMITS:
            with self.subTest(phrase=phrase):
                self.assertLessEqual(len(phrase.split()), followups46.LONGEST)
                self.assertEqual(1, len(followups39.places(doc, phrase)))
        old, new = LIMIT_REWORDING
        self.assertEqual(1, doc.count(old))
        reworded = doc.replace(old, new)
        self.assertTrue(followups41.holds(reworded, followups45.LIMITS))
        self.assertFalse(followups41.holds(reworded, (OLD_LIMIT,)))
        for old, new in (*followups45.LIMITS_SWAPS, *LIMIT_SUBJECTS):
            for text in (doc, reworded):
                with self.subTest(old=old, new=new, reworded=text is reworded):
                    self.assertEqual(1, text.count(old), f'{LIMIT_NOT_ONCE}: {old!r}')
                    self.assertFalse(followups41.holds(text.replace(old, new), followups45.LIMITS),
                                     f'{LIMIT_HELD}: {old!r} to {new!r}')

    def test_the_follow_ups_47_docstring_holds_its_key_phrases(self):
        doc = followups41.folded(__doc__)
        for phrase in DOCSTRING47:
            with self.subTest(phrase=phrase):
                self.assertEqual(1, len(followups39.places(doc, phrase)))
                self.assertTrue(followups41.holds(doc, (phrase,)))
        for old, new in DOCSTRING47_SWAPS:
            with self.subTest(old=old, new=new):
                self.assertEqual(1, doc.count(old))
                self.assertFalse(followups41.holds(doc.replace(old, new), DOCSTRING47))

    def test_the_p10_180_paragraph_holds_its_key_phrases_once(self):
        text = followups39.section()
        for phrase in notes():
            with self.subTest(phrase=phrase):
                self.assertEqual(1, len(followups39.places(text, phrase)))
                self.assertTrue(followups41.holds(text, (phrase,)))

    def test_the_p10_180_paragraph_fails_on_an_inverted_or_changed_number_text(self):
        text = followups39.section()
        for old, new in NOTES_SWAPS:
            with self.subTest(old=old, new=new):
                self.assertEqual(1, text.count(old))
                self.assertFalse(followups41.holds(text.replace(old, new), notes()))
        for value in (11, 13):
            with self.subTest(longest=value):
                with mock.patch.object(followups46, 'LONGEST', value):
                    self.assertFalse(followups41.holds(text, notes()))

    def test_every_line_of_follow_ups_47_wraps_at_120_columns(self):
        for name in ('test_ids_unit_followups47.py', 'test_ids_unit_followups46.py', 'test_ids_unit_followups45.py',
                     'test_ids_unit_followups42.py', 'test_ids_unit_followups39.py'):
            lines = (HERE / name).read_text(encoding='utf-8').splitlines()
            with self.subTest(file=name):
                self.assertEqual([], [index + 1 for index, line in enumerate(lines) if len(line) > COLUMNS])

    def test_the_real_tests_still_have_one_reader(self):
        here = (HERE / 'test_ids_unit_followups47.py').read_text(encoding='utf-8')
        self.assertFalse(followups13.reads_si_factor_source(here))
        self.assertEqual(['test_ids_unit_followups13.py'], followups13.si_factor_source_readers(HERE))

    def test_the_ids_section_of_the_ifc_notes_names_the_new_checks(self):
        text = followups39.section()
        for words in ('P10-180', 'tests/ifc/test_ids_unit_followups47.py'):
            with self.subTest(words=words):
                self.assertIn(words, text)


if __name__ == '__main__':
    unittest.main()
