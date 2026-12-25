"""IDS unit follow-ups 19 (P10-152), on stand-ins.

The follow-ups 13 guard on tests that read the source of _si_factor is planted on starred and mismatched targets (a starred target
holds a list, never an alias; a tuple target of another length than its written value binds nothing, as Python raises), spreads a
starred written tuple or list in a value (f, g = *(OTHER,), SI binds g to _si_factor), and follows the remaining alias forms: a
match-case capture of the whole subject, operator.attrgetter('_si_factor')(ids), vars(ids)['_si_factor'], ids.__dict__['_si_factor']
and globals()['_si_factor'], contextlib.nullcontext and operator.attrgetter imported as another name, an f-string of constants as
the name in getattr, and a for over enumerate or zip of written sequences or over a written dict (its keys, values or items).
What it still does not follow is named in the comment over the reader, and each such form is planted with its current result.
Red run 51447407085 failed on these plants before the guard followed them; green run 51447891363 (c6be947d) is the head merged."""
import inspect
import pathlib
import unittest

import test_ids_partof as partof
import test_ids_unit_followups4 as followups4
import test_ids_unit_followups13 as followups13
import test_ids_unit_followups17 as followups17
import test_ids_unit_followups18 as followups18

HERE = followups17.HERE
REPO = followups17.REPO
GET = followups17.GET
SI = followups17.SI
OTHER = followups17.OTHER
NAME = '_si_factor'
body = followups17.body

# Each planted text and whether the guard must take it as reading the source of _si_factor.
TARGETS = {
    # A starred target takes a list of the rest: never the function itself.
    'starred_rest': (body(f'*rest, f = {SI}, {OTHER}, {OTHER}', f'{GET}(rest)'), False),
    'starred_rest_middle': (body(f'f, *rest, g = {OTHER}, {SI}, {OTHER}', f'{GET}(rest)'), False),
    # A tuple target of another length than its written value raises ValueError, so binds nothing.
    'mismatched_longer_value': (body(f'f, g = {SI}, {OTHER}, {OTHER}', f'{GET}(f)'), False),
    'mismatched_shorter_value': (body(f'f, g, h = {SI}, {OTHER}', f'{GET}(f)'), False),
    'mismatched_keeps_earlier_alias': (body(f'f = {SI}', f'f, g = {OTHER}, {OTHER}, {OTHER}', f'{GET}(f)'), True),
    # A starred written tuple or list in a value is spread slot by slot (P10-152).
    'starred_value': (body(f'f, g = *({OTHER},), {SI}', f'{GET}(g)'), True),
    'starred_value_list': (body(f'f, g = *[{SI}], {OTHER}', f'{GET}(f)'), True),
    'starred_value_other_slot': (body(f'f, g = *({OTHER},), {SI}', f'{GET}(f)'), False),
    'starred_value_mismatched': (body(f'f, g = *({OTHER}, {OTHER}), {SI}', f'{GET}(g)'), False),
    'starred_value_and_target': (body(f'f, *rest = *({SI}, {OTHER}), {OTHER}', f'{GET}(f)'), True),
    'starred_value_for': (body(f'for f in (*({SI},), {OTHER}):', f'    {GET}(f)'), True),
}
ALIAS_FORMS = {
    # A capture of the whole subject in a match case; the case may not run, so it only adds an alias.
    'match_capture': (body(f'match {SI}:', '    case f:', f'        {GET}(f)'), True),
    'match_capture_as': (body(f'match {SI}:', '    case object() as f:', '        pass', f'{GET}(f)'), True),
    'match_capture_or': (body(f'match {SI}:', '    case (None as f) | f:', f'        {GET}(f)'), True),
    'match_capture_chained': (body(f'f = {SI}', 'match f:', '    case g if g:', f'        {GET}(g)'), True),
    'match_capture_other': (body(f'match {OTHER}:', '    case f:', f'        {GET}(f)'), False),
    'match_wildcard': (body(f'match {SI}:', '    case _:', f'        {GET}(_)'), False),
    # operator.attrgetter of the plain name (or a dotted path ending in it), called on an object.
    'attrgetter': (body('import operator', f"f = operator.attrgetter('{NAME}')(self.ids)", f'{GET}(f)'), True),
    'attrgetter_dotted': (body(f"f = operator.attrgetter('ids.{NAME}')(self)", f'{GET}(f)'), True),
    'attrgetter_imported_as': (body('from operator import attrgetter as ag', f"f = ag('{NAME}')(self.ids)", f'{GET}(f)'), True),
    'attrgetter_other': (body("f = operator.attrgetter('_offset_words')(self.ids)", f'{GET}(f)'), False),
    'attrgetter_two_names': (body(f"f = operator.attrgetter('{NAME}', 'x')(self.ids)", f'{GET}(f)'), False),
    # A subscript of vars(...), globals() or a __dict__ by the plain name.
    'vars': (body(f"f = vars(self.ids)['{NAME}']", f'{GET}(f)'), True),
    'dunder_dict': (body(f"f = self.ids.__dict__['{NAME}']", f'{GET}(f)'), True),
    'globals': (body(f"f = globals()['{NAME}']", f'{GET}(f)'), True),
    'vars_split': (body(f'{GET}(', f"    vars(ids_check)['{NAME}'])"), True),
    'vars_other': (body("f = vars(self.ids)['_offset_words']", f'{GET}(f)'), False),
    'dunder_dict_rebound': (body(f"f = self.ids.__dict__['{NAME}']", f'f = {OTHER}', f'{GET}(f)'), False),
    # contextlib.nullcontext imported as another name.
    'nullcontext_as': (body('from contextlib import nullcontext as nc', f'with nc({SI}) as f:', f'    {GET}(f)'), True),
    'nullcontext_as_keyword': (body('from contextlib import nullcontext as nc', f'with nc(enter_result={SI}) as f:',
                                    '    pass', f'{GET}(f)'), True),
    'nullcontext_as_other': (body('from contextlib import nullcontext as nc', f'with nc({OTHER}) as f:', f'    {GET}(f)'), False),
    'other_name_as_nc': (body('from contextlib import suppress as nc', f'with nc({SI}) as f:', f'    {GET}(f)'), False),
    # An f-string of constants as the name in getattr.
    'getattr_fstring': (body(f"f = getattr(self.ids, f'{NAME}')", f'{GET}(f)'), True),
    'getattr_fstring_constant_part': (body("f = getattr(self.ids, f'_si_{\"factor\"}')", f'{GET}(f)'), True),
    'getattr_fstring_other': (body("f = getattr(self.ids, f'_offset_words')", f'{GET}(f)'), False),
    # A for over enumerate or zip of written sequences, or over a written dict, its keys, values or items.
    'for_enumerate': (body(f'for i, f in enumerate(({OTHER}, {SI})):', f'    {GET}(f)'), True),
    'for_enumerate_index': (body(f'for f, g in enumerate(({SI},)):', f'    {GET}(f)'), False),
    'for_zip': (body(f'for f, g in zip(({OTHER},), [{SI}]):', f'    {GET}(g)'), True),
    'for_zip_other_slot': (body(f'for f, g in zip(({OTHER},), [{SI}]):', f'    {GET}(f)'), False),
    'for_zip_shortest': (body(f'for f, g in zip(({OTHER},), [{OTHER}, {SI}]):', f'    {GET}(g)'), False),
    'for_dict': (body(f'for f in {{{SI}: 1}}:', f'    {GET}(f)'), True),
    'for_dict_keys': (body(f'for f in {{{SI}: 1}}.keys():', f'    {GET}(f)'), True),
    'for_dict_values': (body(f"for f in {{'a': {SI}}}.values():", f'    {GET}(f)'), True),
    'for_dict_items': (body(f"for k, f in {{'a': {SI}}}.items():", f'    {GET}(f)'), True),
    'for_dict_values_other': (body(f"for f in {{{SI}: {OTHER}}}.values():", f'    {GET}(f)'), False),
    'for_enumerate_dict_items': (body(f"for i, (k, f) in enumerate({{'a': {SI}}}.items()):", f'    {GET}(f)'), True),
    'comprehension_zip': (body(f'x = [{GET}(g)', f'     for f, g in zip(({OTHER},), ({SI},))]'), True),
}
# Still not followed, as the comment over the reader says; each is planted with what the guard gives today.
NOT_FOLLOWED = {
    'match_capture_in_sequence': (body(f'match ({SI},):', '    case [f]:', f'        {GET}(f)'), False),
    'attrgetter_bound_first': (body(f"getter = operator.attrgetter('{NAME}')", f'{GET}(getter(self.ids))'), False),
    'vars_get': (body(f"f = vars(self.ids).get('{NAME}')", f'{GET}(f)'), False),
    'getattr_fstring_placeholder': (body("name = 'factor'", "f = getattr(self.ids, f'_si_{name}')", f'{GET}(f)'), False),
    'starred_value_from_a_name': (body(f'f, g = *self.pair, {SI}', f'{GET}(g)'), False),
    # reversed() of a written tuple is followed since P10-156 (follow-ups 23); of a name it is still not.
    'for_reversed': (body(f'x = ({SI},)', 'for f in reversed(x):', f'    {GET}(f)'), False),
    'nullcontext_module_alias': (body('import contextlib as c', 'n = c.nullcontext', f'with n({SI}) as f:', f'    {GET}(f)'), False),
}


class StandIns(followups4.TemperatureStandIns, partof.Reporting):
    """The rules of P10-152: they need no IfcOpenShell nor numpy, so they run everywhere; a failure is also a CI annotation."""

    planted = followups17.StandIns.planted

    def test_starred_and_mismatched_targets_and_starred_values(self):
        self.planted(TARGETS)

    def test_match_attrgetter_vars_dict_nullcontext_fstring_and_for_forms_are_followed(self):
        self.planted(ALIAS_FORMS)

    def test_what_is_not_followed_is_planted_with_its_current_result(self):
        self.planted(NOT_FOLLOWED)

    def test_no_plant_is_caught_by_the_text_check_alone(self):
        """A line that calls getsource on _si_factor is read as a reader before the code is walked: no plant may hold one."""
        for cases in (TARGETS, ALIAS_FORMS, NOT_FOLLOWED):
            for name, (text, _) in cases.items():
                with self.subTest(case=name):
                    compile(text, name, 'exec')
                    self.assertFalse(any('getsource' + '(' in line and NAME in line for line in text.splitlines()), text)

    def test_the_real_tests_still_have_one_reader(self):
        self.assertFalse(followups13.reads_si_factor_source(pathlib.Path(__file__).read_text(encoding='utf-8')))
        self.assertEqual(['test_ids_unit_followups13.py'], followups13.si_factor_source_readers(HERE))

    def test_the_out_of_scope_comment_names_what_is_still_not_followed(self):
        """The comment names each form planted in NOT_FOLLOWED and P10-152, and keeps the wording follow-ups 18 pins."""
        reader = followups13.reads_si_factor_source  # kept off the line below, which the guard's text check reads
        lines = inspect.getsource(reader).splitlines()
        comment = ' '.join(line.strip()[2:] for line in lines if line.strip().startswith('# '))
        for words in ('a capture inside a sequence, mapping or class pattern', 'an attrgetter bound to a name before it is called',
                      'a dict read other than by subscript', 'an f-string with a placeholder',
                      'a starred value in a written tuple or list that is not a written tuple, list or set', 'a for over any other call',
                      'a callable bound to another name than by import', 'P10-152'):
            with self.subTest(words=words):
                self.assertIn(words, comment)

    def test_the_follow_ups_18_docstring_cites_its_head_green_run(self):
        """Run 51387028125 (3214f1e) is the last green run of the P10-151 branch, the head that was merged."""
        self.assertIn('51387028125 (3214f1e', followups18.__doc__)

    def test_the_ids_section_of_the_ifc_notes_names_the_new_forms(self):
        text = (REPO / 'docs' / 'ifc.md').read_text(encoding='utf-8')
        section = ' '.join(text[text.index('## IDS checks'):text.index('## IFC import to BIM-IR')].split())
        for words in ('P10-152', 'match-case capture', 'operator.attrgetter', 'vars(ids)', '__dict__', 'enumerate', 'zip',
                      'tests/ifc/test_ids_unit_followups19.py'):
            with self.subTest(words=words):
                self.assertIn(words, section)


if __name__ == '__main__':
    unittest.main()
