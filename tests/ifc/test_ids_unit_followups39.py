"""IDS unit follow-ups 39 (P10-172), on stand-ins.

The defaults and decorators of a function in a class body were already read in that class body before P10-172, so
`class C: f = shape; def a(self, g=f): inspect.getsource(g)` is found, while the function's own body still skips the
class body; P10-172 only planted both on the scope lookup. Python never evaluates the annotation of a variable in a
function body (`def a(): x: inspect.getsource(f) = 1`), so such an annotation is skipped without the future import
(planted), unlike one at module level or in a class body. A def or class bearing a target's name still passes for the
target (planted: binding it to no value fails). Python 3.14 (PEP 649) defers every annotation; the check models 3.11
to 3.13 and CI runs Python 3.12. Since P10-176 holds() matches key phrases at word boundaries, refusing one after a
negation (one of the three words before it in its sentence since P10-177), and the prose checks are phrases that carry
their facts and occur once. Since P10-178 a quoted negation (`'not'`) counts as one, and e.g., i.e., cf. and vs.
end no sentence."""
import ast
import re
import unittest
from unittest import mock

import test_ids_partof as partof
import test_ids_unit_followups4 as followups4
import test_ids_unit_followups13 as followups13
import test_ids_unit_followups17 as followups17
import test_ids_unit_followups33 as followups33

HERE = followups17.HERE
REPO = followups17.REPO
COLUMNS = 120
READ = 'inspect.getsource(f)'
FUTURE = 'from __future__ import annotations\n'
# Parts of a function in a class body read in that class body: defaults and decorators naming a class-scope name.
CLASS_PARTS = (
    ('import inspect\nclass C:\n    f = shape\n    def a(self, g=f):\n        return inspect.getsource(g)',
     'inspect.getsource(g)'),
    ('import inspect\nclass C:\n    f = shape\n    def a(self, *, g=f):\n        return inspect.getsource(g)',
     'inspect.getsource(g)'),
    ('import inspect\nclass C:\n    f = shape\n    b = lambda self, g=f: inspect.getsource(g)', 'inspect.getsource(g)'),
    ('import inspect\ndef o():\n    class C:\n        f = shape\n        def a(self, g=f):\n'
     '            return inspect.getsource(g)', 'inspect.getsource(g)'),
    ('import inspect\nclass C:\n    f = shape\n    @inspect.getsource(f)\n    def a(self):\n        pass', READ),
)
# A class-scope name read in the body of a function of that class: Python skips the class body, so nothing is read.
CLASS_BODIES = (
    'import inspect\nclass C:\n    f = shape\n    def a(self):\n        return inspect.getsource(f)',
    'import inspect\nclass C:\n    f = shape\n    def a(self, g=1):\n        return inspect.getsource(f)',
    'import inspect\nclass C:\n    f = shape\n    b = lambda self: inspect.getsource(f)',
)
# Annotations of variables in a function body, never evaluated: their calls and walruses read nothing.
LOCAL = (
    'import inspect\nf = shape\ndef a():\n    x: inspect.getsource(f) = 1',
    'import inspect\nf = shape\ndef a():\n    x: inspect.getsource(f)',
    'import inspect\nf = shape\nasync def a():\n    x: inspect.getsource(f)',
    'import inspect\nf = shape\ndef a(self):\n    self.x: inspect.getsource(f) = 1',
    'import inspect\nf = shape\nclass C:\n    def a(self):\n        x: inspect.getsource(f)',
    'import inspect\nf = shape\ndef a():\n    def b():\n        x: inspect.getsource(f)',
    'import inspect\ndef a():\n    x: (f := shape) = 1\n    return inspect.getsource(f)',
)
# Annotations Python evaluates, and values of annotated variables in a function body: each is found.
EVALUATED = (
    'import inspect\nf = shape\nx: inspect.getsource(f)',
    'import inspect\nf = shape\nclass C:\n    x: inspect.getsource(f)',
    'import inspect\nf = shape\ndef a():\n    class C:\n        x: inspect.getsource(f)',
    'import inspect\nf = shape\ndef a():\n    x: int = inspect.getsource(f)',
    'import inspect\nf = shape\ndef a():\n    def b(x: inspect.getsource(f)):\n        pass',
    'import inspect\nf = shape\ndef a():\n    def b() -> inspect.getsource(f):\n        pass',
)
# A def or class bearing a target's name: it passes for the target.
DEFINED = (
    'import inspect\ndef shape():\n    pass\ninspect.getsource(shape)',
    'import inspect\nasync def shape():\n    pass\ninspect.getsource(shape)',
    'import inspect\nclass shape:\n    pass\ninspect.getsource(shape)',
    'import inspect\ndef a():\n    def shape():\n        pass\n    return inspect.getsource(shape)',
    'import inspect\nclass C:\n    class shape:\n        pass\n    inspect.getsource(shape)',
)

# Phrases of the prose checks that carry their facts, each occurring once in its text (P10-176).
DOCS = (
    ('source_reads', ('a function in a class body', 'read in that class body',
                      'never evaluates the annotation of a variable in a function body',
                      "a def or class bearing a target's name", 'Python 3.14 (PEP 649) defers every annotation',
                      'models Python 3.11 to 3.13', 'CI runs Python 3.12')),
    ('local_annotations', ('function body', 'never evaluates')),
    ('visible', ('any class body', 'that class body')),
)
NOTES = ('a function in a class body', 'read in that class body',
         'never evaluates the annotation of a variable in a function body', "a def or class bearing a target's name",
         'Python 3.14 (PEP 649) defers every annotation', 'models Python 3.11 to 3.13', 'and CI runs Python 3.12')
# A key phrase with one of these words, or a word ending in n't, among the WINDOW words before it in its sentence is
# denied, not held (P10-177); quotes around a word are dropped (P10-178).
NEGATIONS = ('no', 'nor', 'not', 'never', 'neither', 'cannot')
WINDOW = 3
# Abbreviations whose period ends no sentence (P10-178) and that take no window slot (P10-179); any other period
# before a space ends a sentence.
ABBREVIATIONS = ('e.g.', 'i.e.', 'cf.', 'vs.')
QUOTES = "'\u2019"


def denies(word):
    """Whether lower-case `word` is a negation: one of NEGATIONS or a contraction such as isn't (P10-177)."""
    return word in NEGATIONS or word.replace('\u2019', "'").endswith("n't")


def sentence(text):
    """The last sentence of `text`: what follows its last period, semicolon, exclamation or question mark before a
    space, ABBREVIATIONS dropped first (P10-178: `NOT, e.g. at module level` is one sentence; P10-179: so they take
    no window slot)."""
    for abbreviation in ABBREVIATIONS:
        text = re.sub(r'(?<!\w)' + re.escape(abbreviation), ' ', text, flags=re.IGNORECASE)
    return re.split(r'[.;!?](?=\s)', text)[-1]


def places(text, phrase):
    """For each place of `phrase` at word boundaries in folded `text`, the WINDOW words before it in its sentence in
    lower case, fewer near the start of the sentence (P10-177: not only the word right before it), each without the
    quotes around it (P10-178: `'not'` is not); bare quotes take no slot."""
    text = ' '.join(text.split())
    return [tuple([word for word in (word.lower().strip(QUOTES) for word in re.findall(r"[\w'\u2019]+",
                                                                                       sentence(text[:match.start()])))
                   if word][-WINDOW:])
            for match in re.finditer(r'(?<!\w)' + re.escape(phrase) + r'(?!\w)', text)]


def holds(text, phrases):
    """Whether `text` holds each of the key `phrases` at word boundaries, and no place of it has a negation among the
    few words before it (P10-177: a phrase once denied and once plain is not held)."""
    return all(places(text, phrase) and not any(denies(word) for words in places(text, phrase) for word in words)
               for phrase in phrases)


def found(module):
    """What the follow-ups 33 check finds in `module`."""
    return followups33.source_reads(ast.parse(module))


def blind(name, scope, bound, parents):
    """A scope lookup that never sees a class body, the reading one included: a planted regression."""
    here = scope
    while here is not None:
        if name in bound[here] and not isinstance(here, ast.ClassDef):
            return here
        here = parents.get(here)
    return None


def seeing(name, scope, bound, parents):
    """A scope lookup that sees every class body around the reading scope: a planted regression."""
    here = scope
    while here is not None:
        if name in bound[here]:
            return here
        here = parents.get(here)
    return None


def unknown_definitions():
    """bindings with a def or class bound to no value instead of its own name: a planted regression."""
    real = followups33.bindings

    def bindings(scope, hidden=frozenset()):
        bound = real(scope, hidden)
        names = {node.name for node in followups33.own_nodes(scope, hidden)
                 if isinstance(node, (ast.FunctionDef, ast.AsyncFunctionDef, ast.ClassDef))}
        return {name: [followups33.UNKNOWN if name in names and value == name else value for value in values]
                for name, values in bound.items()}
    return bindings


def section():
    """The IDS section of docs/ifc.md, its whitespace folded."""
    text = (REPO / 'docs' / 'ifc.md').read_text(encoding='utf-8')
    return ' '.join(text[text.index('## IDS checks'):text.index('## IFC import to BIM-IR')].split())


class StandIns(followups4.TemperatureStandIns, partof.Reporting):
    """The rules of P10-172: they need no IfcOpenShell nor numpy, so they run everywhere; a failure is also a CI
    annotation."""

    def test_a_default_in_a_class_body_reads_the_class_scope(self):
        for module, call in CLASS_PARTS:
            with self.subTest(module=module):
                self.assertEqual([call], found(module))
                with mock.patch.object(followups33, 'visible', blind):
                    self.assertEqual([], found(module))
        for module in CLASS_BODIES:
            with self.subTest(module=module):
                self.assertEqual([], found(module))
                with mock.patch.object(followups33, 'visible', seeing):
                    self.assertEqual([READ], found(module))

    def test_an_annotation_in_a_function_body_is_never_read(self):
        for module in LOCAL:
            with self.subTest(module=module):
                self.assertEqual([], found(module))
                self.assertEqual([], found(FUTURE + module))
                with mock.patch.object(followups33, 'local_annotations', lambda tree: set()):
                    self.assertEqual([READ], found(module))
        for module in EVALUATED:
            with self.subTest(module=module):
                self.assertEqual([READ], found(module))

    def test_a_def_or_class_bearing_a_target_name_still_counts(self):
        for module in DEFINED:
            with self.subTest(module=module):
                self.assertEqual(['inspect.getsource(shape)'], found(module))
                with mock.patch.object(followups33, 'bindings', unknown_definitions()):
                    self.assertEqual([], found(module))

    def test_follow_ups_32_still_reads_no_source(self):
        tree = ast.parse((HERE / 'test_ids_unit_followups32.py').read_text(encoding='utf-8'))
        self.assertEqual([], followups33.source_reads(tree))

    def test_the_docstrings_name_the_new_rules(self):
        for name, phrases in DOCS:
            for words in phrases:
                with self.subTest(function=name, words=words):
                    self.assertTrue(holds(getattr(followups33, name).__doc__, (words,)))

    def test_every_line_of_follow_ups_39_and_33_wraps_at_120_columns(self):
        for name in ('test_ids_unit_followups39.py', 'test_ids_unit_followups33.py'):
            lines = (HERE / name).read_text(encoding='utf-8').splitlines()
            with self.subTest(file=name):
                self.assertEqual([], [index + 1 for index, line in enumerate(lines) if len(line) > COLUMNS])

    def test_the_real_tests_still_have_one_reader(self):
        here = (HERE / 'test_ids_unit_followups39.py').read_text(encoding='utf-8')
        self.assertFalse(followups13.reads_si_factor_source(here))
        self.assertEqual(['test_ids_unit_followups13.py'], followups13.si_factor_source_readers(HERE))

    def test_the_ids_section_of_the_ifc_notes_names_the_new_checks(self):
        text = section()
        for words in ('P10-172', 'tests/ifc/test_ids_unit_followups39.py'):
            with self.subTest(words=words):
                self.assertIn(words, text)
        for words in NOTES:
            with self.subTest(words=words):
                self.assertTrue(holds(text, (words,)))


if __name__ == '__main__':
    unittest.main()
