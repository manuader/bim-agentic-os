"""IDS unit follow-ups 18 (P10-151), on stand-ins.

The follow-ups 13 guard on tests that read the source of _si_factor keeps an alias bound again inside a with body (under
contextlib.suppress, or any context manager, the body may stop before that binding), reads a loop body again until no new alias
appears, so that a read before a binding inside the loop sees the alias that binding makes on a second pass, and follows the
remaining alias forms: a tuple, list or starred assignment from a written tuple or list (slot by slot), a for target over a written
tuple, list or set (also in a comprehension), a with target over contextlib.nullcontext(...), and getattr(ids, '_si_factor').
What it still does not follow is named in the comment over the reader, and each such form is planted with its current result.
Red in CI run 51375154667 (c18bf13: with-body, second-pass and alias-form plants not followed, comment and docs not yet naming
them); green in run 51377233833 (f81174d, 10/10), and at the head of the branch in run 51387028125 (3214f1e, 10/10), after run
51386793454 (3ebaf7c) was red as two comprehension plants were caught by the guard's one-line text check."""
import inspect
import pathlib
import unittest

import test_ids_partof as partof
import test_ids_unit_followups4 as followups4
import test_ids_unit_followups13 as followups13
import test_ids_unit_followups17 as followups17

HERE = followups17.HERE
REPO = followups17.REPO
GET = followups17.GET
SI = followups17.SI
OTHER = followups17.OTHER
body = followups17.body


def async_body(*lines):
    return 'async ' + body(*lines)


# Each planted text and whether the guard must take it as reading the source of _si_factor.
WITH_BODY = {
    'suppress': (body('import contextlib', f'f = {SI}', 'with contextlib.suppress(ValueError):', '    raise ValueError',
                      f'    f = {OTHER}', f'source = {GET}(f)'), True),
    'suppress_imported': (body('from contextlib import suppress', f'f = {SI}', 'with suppress(Exception):',
                               '    self.fail()', f'    f = {OTHER}', f'{GET}(f)'), True),
    'any_context_manager': (body(f'f = {SI}', 'with self:', f'    f = {OTHER}', f'{GET}(f)'), True),
    'async_with': (async_body(f'f = {SI}', 'async with self:', f'    f = {OTHER}', f'{GET}(f)'), True),
    'chained_in_with': (body(f'f = {SI}', 'with self:', '    g = f', f'{GET}(g)'), True),
    'bound_in_with': (body(f'f = {OTHER}', 'with self:', f'    f = {SI}', f'{GET}(f)'), True),
    # A binding after the with body always runs and still ends the alias.
    'with_then_rebound': (body(f'f = {SI}', 'with self:', f'    f = {OTHER}', f'f = {OTHER}', f'{GET}(f)'), False),
    'never_bound_in_with': (body(f'f = {OTHER}', 'with self:', f'    f = {OTHER}', f'{GET}(f)'), False),
}
LOOP_SECOND_PASS = {
    'for': (body(f'f = {OTHER}', 'for _ in range(2):', f'    source = {GET}(f)', f'    f = {SI}'), True),
    'while': (body(f'f = {OTHER}', 'while self:', f'    {GET}(f)', f'    f = {SI}'), True),
    'while_test': (body(f'f = {OTHER}', f'while {GET}(f):', f'    f = {SI}'), True),
    'async_for': (async_body(f'f = {OTHER}', 'async for _ in self:', f'    {GET}(f)', f'    f = {SI}'), True),
    'chain_three_passes': (body(f'f = {OTHER}', 'for _ in range(4):', f'    {GET}(h)', '    h = g', '    g = f',
                                f'    f = {SI}'), True),
    'nested_loop': (body(f'f = {OTHER}', 'for _ in range(2):', '    for _ in range(2):', f'        {GET}(f)',
                         '    if self:', f'        f = {SI}'), True),
    'in_branch_of_loop': (body(f'f = {OTHER}', 'for _ in range(2):', '    if self:', f'        {GET}(f)', '    else:',
                               f'        f = {SI}'), True),
    'comprehension': (body(f'f = {OTHER}', f'x = [({GET}(f),', f'      f := {SI}) for _ in range(2)]'), True),
    # A loop that never binds _si_factor gives no second-pass alias, and a read after the loop is read as before.
    'loop_never_binds': (body(f'f = {OTHER}', 'for _ in range(2):', f'    {GET}(f)', f'    f = {OTHER}'), False),
    'loop_unrelated_name': (body(f'f = {OTHER}', 'for _ in range(2):', f'    {GET}(f)', f'    g = {SI}'), False),
}
ALIAS_FORMS = {
    # Tuple, list and starred assignment from a written tuple or list, slot by slot, all values read before any target.
    'tuple': (body(f'f, g = {SI}, {OTHER}', f'{GET}(f)'), True),
    'tuple_other_slot': (body(f'f, g = {SI}, {OTHER}', f'{GET}(g)'), False),
    'tuple_parenthesised': (body(f'(f, g) = ({OTHER}, {SI})', f'{GET}(g)'), True),
    'list_target': (body(f'[f, g] = [{OTHER}, {SI}]', f'{GET}(g)'), True),
    'nested_tuple': (body(f'f, (g, h) = {OTHER}, ({OTHER}, {SI})', f'{GET}(h)'), True),
    'tuple_chained': (body(f'f = {SI}', f'g, h = {OTHER}, f', f'{GET}(h)'), True),
    'tuple_attribute': (body(f'self.f, g = {SI}, {OTHER}', f'{GET}(self.f)'), True),
    'tuple_rebinds': (body(f'f = {SI}', f'f, g = {OTHER}, {SI}', f'{GET}(f)'), False),
    'swap': (body(f'f, g = {SI}, {OTHER}', 'f, g = g, f', f'{GET}(g)'), True),
    'swap_other': (body(f'f, g = {SI}, {OTHER}', 'f, g = g, f', f'{GET}(f)'), False),
    'multiple_targets': (body(f'f = g = {SI}', f'{GET}(g)'), True),
    'starred_first': (body(f'f, *rest = {SI}, {OTHER}, {OTHER}', f'{GET}(f)'), True),
    'starred_last': (body(f'*rest, f = {OTHER}, {OTHER}, {SI}', f'{GET}(f)'), True),
    'starred_middle': (body(f'f, *rest, g = {OTHER}, {OTHER}, {SI}', f'{GET}(g)'), True),
    'starred_other_slot': (body(f'*rest, f = {SI}, {OTHER}, {OTHER}', f'{GET}(f)'), False),
    'tuple_from_a_name_ends_it': (body(f'f = {SI}', 'f, g = self.pair', f'{GET}(f)'), False),
    'tuple_in_branch_keeps_it': (body(f'f = {SI}', 'if self:', f'    f, g = {OTHER}, {OTHER}', f'{GET}(f)'), True),
    # A for target over a written tuple, list or set takes each element; the loop may not run, so it only adds an alias.
    'for_target': (body(f'for f in ({SI},):', f'    {GET}(f)'), True),
    'for_target_after_loop': (body(f'for f in [{OTHER}, {SI}]:', '    pass', f'{GET}(f)'), True),
    'for_target_set': (body(f'for f in {{{SI}}}:', f'    {GET}(f)'), True),
    'for_tuple_target': (body(f'for f, g in [({OTHER}, {SI})]:', f'    {GET}(g)'), True),
    'for_target_chained': (body(f'f = {SI}', 'for g in (f,):', f'    {GET}(g)'), True),
    'for_target_other': (body(f'f = {OTHER}', f'for f in ({OTHER},):', '    pass', f'{GET}(f)'), False),
    'for_target_keeps_it': (body(f'f = {SI}', f'for f in ({OTHER},):', '    pass', f'{GET}(f)'), True),
    'comprehension_target': (body(f'x = [{GET}(f)', f'     for f in ({SI},)]'), True),
    'comprehension_target_other': (body(f'x = [{GET}(f) for f in ({OTHER},)]'), False),
    # A with target is what __enter__ gives: _si_factor only through contextlib.nullcontext; any other one ends the alias.
    'with_nullcontext': (body('import contextlib', f'with contextlib.nullcontext({SI}) as f:', f'    {GET}(f)'), True),
    'with_nullcontext_keyword': (body('from contextlib import nullcontext', f'with nullcontext(enter_result={SI}) as f:',
                                      '    pass', f'{GET}(f)'), True),
    'with_nullcontext_tuple': (body(f'with nullcontext(({OTHER}, {SI})) as (f, g):', f'    {GET}(g)'), True),
    'with_nullcontext_other': (body(f'with nullcontext({OTHER}) as f:', f'    {GET}(f)'), False),
    'with_target_ends_it': (body(f'f = {SI}', 'with open(self.path) as f:', '    pass', f'{GET}(f)'), False),
    # getattr with the name written as a plain string is the attribute itself, with or without a default.
    'getattr': (body("f = getattr(self.ids, '_si_factor')", f'{GET}(f)'), True),
    'getattr_split': (body(f'{GET}(', "    getattr(self.ids, '_si_factor'))"), True),
    'getattr_default': (body("f = getattr(ids_check, '_si_factor', None)", f'{GET}(f)'), True),
    'getattr_builtins': (body("f = builtins.getattr(self.ids, '_si_factor')", f'{GET}(f)'), True),
    'getattr_chained': (body("f = getattr(self.ids, '_si_factor')", 'g = f', f'{GET}(g)'), True),
    'getattr_other': (body("f = getattr(self.ids, '_offset_words')", f'{GET}(f)'), False),
    'getattr_rebound': (body("f = getattr(self.ids, '_si_factor')", f'f = {OTHER}', f'{GET}(f)'), False),
}
# Still not followed, as the comment over the reader says; each is planted with what the guard gives today.
NOT_FOLLOWED = {
    'getattr_computed_name': (body("f = getattr(self.ids, '_si_' + 'factor')", f'{GET}(f)'), False),
    'tuple_from_a_call': (body(f'f, g = tuple([{SI}, {OTHER}])', f'{GET}(f)'), False),
    'held_in_a_container': (body(f'*rest, = {SI}, {OTHER}', f'{GET}(rest[0])'), False),
    # list(...) here until P10-156, which follows it (follow-ups 23); iter(...) is still a call not followed.
    'for_over_a_call': (body(f'for f in iter(({SI},)):', f'    {GET}(f)'), False),
    'with_other_manager': (body(f'with self.hold({SI}) as f:', f'    {GET}(f)'), False),
}


class StandIns(followups4.TemperatureStandIns, partof.Reporting):
    """The rules of P10-151: they need no IfcOpenShell nor numpy, so they run everywhere; a failure is also a CI annotation."""

    planted = followups17.StandIns.planted

    def test_a_rebinding_in_a_with_body_keeps_the_alias(self):
        """contextlib.suppress may skip the rest of a with body, so a binding there may not run (until P10-151 it ended it)."""
        self.planted(WITH_BODY)

    def test_a_read_before_a_binding_in_a_loop_sees_the_second_pass(self):
        """A read of f before f = ids._si_factor in a loop body reads that function on the second pass, also through a chain."""
        self.planted(LOOP_SECOND_PASS)

    def test_no_plant_is_caught_by_the_text_check_alone(self):
        """A line that calls getsource on _si_factor is read as a reader before the code is walked: no plant may hold one."""
        for cases in (WITH_BODY, LOOP_SECOND_PASS, ALIAS_FORMS, NOT_FOLLOWED):
            for name, (text, _) in cases.items():
                with self.subTest(case=name):
                    self.assertFalse(any('getsource' + '(' in line and '_si_' + 'factor' in line for line in text.splitlines()), text)

    def test_tuple_starred_for_with_targets_and_getattr_are_followed(self):
        self.planted(ALIAS_FORMS)

    def test_what_is_not_followed_is_planted_with_its_current_result(self):
        self.planted(NOT_FOLLOWED)

    def test_the_real_tests_still_have_one_reader(self):
        self.assertFalse(followups13.reads_si_factor_source(pathlib.Path(__file__).read_text(encoding='utf-8')))
        self.assertEqual(['test_ids_unit_followups13.py'], followups13.si_factor_source_readers(HERE))

    def test_the_out_of_scope_comment_names_what_is_still_not_followed(self):
        """The comment names each form planted in NOT_FOLLOWED, and no longer the forms followed since P10-151."""
        reader = followups13.reads_si_factor_source  # kept off the line below, which the guard's text check reads
        lines = inspect.getsource(reader).splitlines()
        comment = ' '.join(line.strip()[2:] for line in lines if line.strip().startswith('# '))
        for words in ('getattr with a name that is not a plain string', 'a container', 'a nested function',
                      'a tuple or list assignment from anything but a written tuple, list or set',
                      'a for over anything but a written tuple, list or set', 'a with target other than contextlib.nullcontext',
                      'with body', 'second pass', 'P10-151'):
            with self.subTest(words=words):
                self.assertIn(words, comment)
        for words in ("getattr(ids, '_si_factor'), ", 'a tuple or starred assignment, a for or with target'):
            with self.subTest(gone=words):
                self.assertNotIn(words, comment)

    def test_the_ids_section_of_the_ifc_notes_names_the_new_forms(self):
        text = (REPO / 'docs' / 'ifc.md').read_text(encoding='utf-8')
        section = ' '.join(text[text.index('## IDS checks'):text.index('## IFC import to BIM-IR')].split())
        for words in ('P10-151', 'contextlib.suppress', 'second pass', "getattr(ids, '_si_factor')",
                      'tests/ifc/test_ids_unit_followups18.py'):
            with self.subTest(words=words):
                self.assertIn(words, section)


if __name__ == '__main__':
    unittest.main()
