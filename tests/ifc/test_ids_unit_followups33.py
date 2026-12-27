"""IDS unit follow-ups 33 (P10-166), on stand-ins.

The follow-ups 32 guard that the follow-ups 31 tokenize-stop check is not skipped loads that module as Python 3.11,
3.12 and 3.13 would (sys.version_info stood in) and runs the check on each, so a skip written for one version only, as
a planted skipUnless, fails the guard on every Python, 3.12 and later included. The follow-ups 32 checks on shape() and
READ_ON read no source text: they run the code (no getsource call is given shape() or that check, written out
exactly; P10-167). The 3.11 read-on branch against a real 3.11 tokenize and the digest-origin test run only locally
(CI runs Python 3.12 on a shallow checkout). The comment_block docstring points at key_lines' rules instead of
repeating them, and the follow-ups 31 docstring says the 3.11 result is pinned."""
import ast
import inspect
import pathlib
import sys
import tempfile
import unittest

import test_ids_partof as partof
import test_ids_unit_followups4 as followups4
import test_ids_unit_followups13 as followups13
import test_ids_unit_followups17 as followups17
import test_ids_unit_followups27 as followups27
import test_ids_unit_followups31 as followups31
import test_ids_unit_followups32 as followups32
from test_ids_unit_followups32 import CHECK, FOLLOWED

HERE = followups17.HERE
REPO = followups17.REPO
COLUMNS = 120
# The versions the guard loads a test as; those of them from 3.12 on.
VERSIONS = [(3, 11), (3, 12), (3, 13)]
LATER = [(3, 12), (3, 13)]
# Skips written into a stand-in test, and the versions each one skips on.
SKIPS = {
    'no_skip': ([], []),
    'skip_unless_3_11': (["    @unittest.skipUnless(sys.version_info < (3, 12), 'reads on')"], LATER),
    'skip_if_3_11': (["    @unittest.skipIf(sys.version_info < (3, 12), 'reads on')"], [(3, 11)]),
    'skip_in_the_body': ([], LATER),
}
# What a getsource call reading shape() or the tokenize-stop check is given, written out exactly (P10-167).
TARGETS = {'shape', 'followups31.shape', CHECK, f'StandIns.{CHECK}', f'followups31.StandIns.{CHECK}',
           'getattr(followups31.StandIns, CHECK)', f"getattr(followups31.StandIns, '{CHECK}')"}
# The words of key_lines' rules that comment_block's docstring no longer repeats.
RULE_WORDS = ('a string token of code starting its line', "followed by ':'")


def stand_in(directory, name, decorators, body='pass'):
    """A test module in `directory` whose one test carries `decorators` and runs `body`."""
    path = pathlib.Path(directory) / f'{name}.py'
    path.write_text('\n'.join(['import sys', 'import unittest', '', '', 'class StandIns(unittest.TestCase):', '',
                               *decorators, '    def test_it(self):', f'        {body}', '']), encoding='utf-8')
    return path


# Scopes as Python has them; a comprehension is taken as part of the scope around it (P10-169).
SCOPES = (ast.Module, ast.FunctionDef, ast.AsyncFunctionDef, ast.Lambda, ast.ClassDef)
# inspect's readers of source, and what their names mean when nothing binds them.
READERS = {'inspect.getsource', 'inspect.getsourcelines'}
UNBOUND = {'getsource': 'inspect.getsource', 'getsourcelines': 'inspect.getsourcelines'}


def opaque(name):
    """What a name imported or defined by def or class means: itself, or nothing when it would pass for inspect."""
    return '' if name in ('inspect', *UNBOUND) else name


# What a name bound to no value read here (an argument, `except E as shape`, a capture) means: nothing (P10-171).
UNKNOWN = ''


class Default:
    """The default of an argument: an expression read in the scope around the function (P10-171)."""

    def __init__(self, expr):
        self.expr = expr


def defaults(arguments):
    """Each argument of `arguments` with the default it holds, None for one without."""
    positional = [*arguments.posonlyargs, *arguments.args]
    given = [None] * (len(positional) - len(arguments.defaults)) + list(arguments.defaults)
    return [*zip(positional, given), (arguments.vararg, None), *zip(arguments.kwonlyargs, arguments.kw_defaults),
            (arguments.kwarg, None)]


def local_annotations(tree):
    """The annotations of variables in a function body of `tree` (`def a(): x: int = 1`), which Python never evaluates,
    future import or not (P10-172); those in a class body, even one inside a function, are evaluated."""
    found, stack = [], [(tree, False)]
    while stack:
        node, local = stack.pop()
        if local and isinstance(node, ast.AnnAssign):
            found.append(node.annotation)
        inner = isinstance(node, (ast.FunctionDef, ast.AsyncFunctionDef)) if isinstance(node, SCOPES) else local
        stack.extend((child, inner) for child in ast.iter_child_nodes(node))
    return {id(part) for part in found}


def annotations(tree):
    """The argument, return and variable annotations of `tree` when it starts `from __future__ import annotations`,
    which leaves them unevaluated (P10-171), with the local_annotations, never evaluated, in any case (P10-172)."""
    future = any(isinstance(node, ast.ImportFrom) and node.module == '__future__'
                 and any(alias.name == 'annotations' for alias in node.names) for node in tree.body)
    found = []
    for node in ast.walk(tree) if future else ():
        if isinstance(node, ast.arg) or isinstance(node, ast.AnnAssign):
            found.append(node.annotation)
        elif isinstance(node, (ast.FunctionDef, ast.AsyncFunctionDef)):
            found.append(node.returns)
    return {id(part) for part in found if part is not None} | local_annotations(tree)


def outer_parts(scope):
    """The parts of a nested `scope` read in the scope around it: decorators, bases and class keywords (`metaclass=`),
    defaults, and argument and return annotations (P10-170), positional-only ones included (planted in P10-171)."""
    arguments = getattr(scope, 'args', None)
    every = [*arguments.posonlyargs, *arguments.args, arguments.vararg, *arguments.kwonlyargs, arguments.kwarg] \
        if arguments else []
    parts = [*getattr(scope, 'decorator_list', []), *getattr(scope, 'bases', []),
             *(word.value for word in getattr(scope, 'keywords', [])),
             *(arguments.defaults if arguments else []), *(arguments.kw_defaults if arguments else []),
             *(argument.annotation for argument in every if argument is not None), getattr(scope, 'returns', None)]
    return [part for part in parts if part is not None]


def own_nodes(scope, hidden=frozenset()):
    """The nodes of `scope` outside the scopes nested in it, with a nested scope's outer_parts and without its own,
    and outside the `hidden` ones (unevaluated annotations)."""
    skipped = {id(part) for part in outer_parts(scope)} if isinstance(scope, SCOPES[1:]) else set()
    skipped |= hidden
    stack = [node for node in ast.iter_child_nodes(scope) if id(node) not in skipped]
    while stack:
        node = stack.pop()
        if id(node) in skipped:
            continue
        yield node
        stack.extend(outer_parts(node) if isinstance(node, SCOPES) else ast.iter_child_nodes(node))


def unevaluated_walruses(scope, hidden):
    """The names bound by a walrus in the annotation of a variable in a function body of `scope` (`def a(): x: (f :=
    shape) = 1`): the walrus never runs, yet Python still makes its target a local name of the function, of no value
    (P10-173); a walrus in a lambda there is left to the lambda, while a walrus in a comprehension there binds in the
    function, as Python does (both planted in P10-174), also one in a comprehension's if clause (planted in
    P10-175)."""
    names, stack = [], [node.annotation for node in own_nodes(scope, hidden)
                        if isinstance(node, ast.AnnAssign) and id(node.annotation) in hidden]
    while stack:
        node = stack.pop()
        if isinstance(node, ast.NamedExpr):
            names.append(node.target.id)
        if not isinstance(node, ast.Lambda):
            stack.extend(ast.iter_child_nodes(node))
    return names


def bindings(scope, hidden=frozenset()):
    """What each name of `scope` is bound to: expressions read in that scope, or strings already resolved."""
    bound = {}

    def bind(target, value):
        if isinstance(target, ast.Name):
            bound.setdefault(target.id, []).append(value if value is not None else UNKNOWN)
        elif isinstance(target, (ast.Tuple, ast.List)) and isinstance(value, (ast.Tuple, ast.List)) \
                and len(target.elts) == len(value.elts) \
                and not any(isinstance(item, ast.Starred) for item in [*target.elts, *value.elts]):
            for item, part in zip(target.elts, value.elts):
                bind(item, part)
        else:
            for name in ast.walk(target):
                if isinstance(name, ast.Name):
                    bind(name, None)

    if not isinstance(scope, (ast.Module, ast.ClassDef)):
        for argument, default in defaults(scope.args):
            if argument is not None:
                bound.setdefault(argument.arg, []).append(UNKNOWN)
                if default is not None:
                    bound[argument.arg].append(Default(default))
    for node in own_nodes(scope, hidden):
        if isinstance(node, ast.Import):
            for alias in node.names:
                local = alias.asname or alias.name.split('.')[0]
                bound.setdefault(local, []).append('inspect' if alias.name == 'inspect' else opaque(local))
        elif isinstance(node, ast.ImportFrom):
            for alias in node.names:
                local = alias.asname or alias.name
                bound.setdefault(local, []).append(
                    f'inspect.{alias.name}' if node.module == 'inspect' else opaque(local))
        elif isinstance(node, ast.Assign):
            for target in node.targets:
                bind(target, node.value)
        elif isinstance(node, (ast.AnnAssign, ast.NamedExpr)) and node.value is not None:
            bind(node.target, node.value)
        elif isinstance(node, (ast.For, ast.AsyncFor, ast.comprehension)):
            if isinstance(node.iter, (ast.Tuple, ast.List, ast.Set)):
                for item in node.iter.elts:
                    bind(node.target, item)
            else:
                bind(node.target, None)
        elif isinstance(node, (ast.FunctionDef, ast.AsyncFunctionDef, ast.ClassDef)):
            bound.setdefault(node.name, []).append(opaque(node.name))
        elif isinstance(node, ast.ExceptHandler) and node.name:
            bound.setdefault(node.name, []).append(UNKNOWN)
        elif isinstance(node, (ast.MatchAs, ast.MatchStar)) and node.name:
            bound.setdefault(node.name, []).append(UNKNOWN)
        elif isinstance(node, ast.MatchMapping) and node.rest:
            bound.setdefault(node.rest, []).append(UNKNOWN)
    for name in unevaluated_walruses(scope, hidden):
        bound.setdefault(name, []).append(UNKNOWN)
    for node in own_nodes(scope, hidden):
        if isinstance(node, ast.Name) and isinstance(node.ctx, ast.Store) and node.id not in bound:
            bound[node.id] = [UNKNOWN]
    return bound


def visible(name, scope, bound, parents):
    """The scope whose binding of `name` a read in `scope` sees: its own, then those of the scopes around it, skipping
    any class body but the reading one, so the defaults and decorators of a function in a class body, read in that
    class body, see its names while the function's own body does not (planted in P10-172); None when none binds it."""
    here = scope
    while here is not None:
        if name in bound[here] and (here is scope or not isinstance(here, ast.ClassDef)):
            return here
        here = parents.get(here)
    return None


def source_reads(tree):
    """The getsource and getsourcelines calls of `tree` that read shape() or the tokenize-stop check: those given
    exactly one of TARGETS, not any call whose text holds 'check' (P10-167). The target may be given as `object=` or
    through a name bound to a target (`f = followups31.shape`, chains included), and getsource may be reached through
    `import inspect as i` or `from inspect import getsource as gs` (P10-168). Since P10-169 a name may also be bound by
    tuple unpacking of a tuple or list written out, by a walrus or as a for target over a tuple, list or set written
    out, inspect or its readers may be bound by assignment (`i = inspect`, `gs = inspect.getsource`), and names are
    looked up per scope as Python does: a function sees its own names, then those of the functions around it, then
    the module's, never a class body's, so an alias imported in one function does not count in another. Since P10-170
    a name bound by `except E as f`, `with ... as f` or a match capture is the function's own, so it shadows a target
    of a scope around it, and the decorators, defaults, bases and argument and return annotations of a function or
    class are read in the scope around it, as Python evaluates them. Since P10-171 that holds for the annotation of a
    positional-only argument and for class keywords such as `metaclass=` too (planted), a name bound to no value in a
    scope (an argument without a default, `except E as shape`, a with or match capture, a for target over a call) is
    that scope's own unknown value and never a target, even when it is called after one, a defaulted argument (of a
    function or lambda, positional-only, positional or keyword-only) holds any value passed in and its default read in
    the scope around the function, a name imported or defined by def or class still passes for what it is called, and
    argument, return and variable annotations, with any call or walrus
    in them, are skipped under `from __future__ import annotations`, which leaves them unevaluated. The defaults and
    decorators of a function in a class body were already read in that class body before P10-172, so `class C: f =
    shape; def a(self, g=f): inspect.getsource(g)` is found, while its own body skips the class body; P10-172 planted
    both. Since P10-172 Python never evaluates the annotation of a variable in a function body, so it is skipped
    without the future import too (planted), and a def or class bearing a target's name still passes for the target
    (planted). Since P10-173 a walrus in the annotation of a variable in a function body, which never runs, binds its
    target as a local name of that function of no value, as Python does, so an outer target of that name is not read
    (planted). Python 3.14 (PEP 649) defers every annotation, as the future import does, and the check models Python
    3.11 to 3.13 (CI runs Python 3.12), so annotations count as evaluated there. Known limits: a comprehension is taken
    as part of the scope around it, global and nonlocal statements are not followed, a scope's bindings count wherever
    they stand in it (any of them may be the one read), a name bound by starred unpacking or over anything but a
    tuple, list or set written out is bound to no target, and the scopes of type parameters (Python 3.12) are not
    modelled."""
    parents, scopes, hidden = {}, [tree], annotations(tree)
    for scope in scopes:
        for node in own_nodes(scope, hidden):
            if isinstance(node, SCOPES):
                parents[node] = scope
                scopes.append(node)
    bound = {scope: bindings(scope, hidden) for scope in scopes}

    def resolve(expr, scope, seen=frozenset()):
        if isinstance(expr, str):
            return {expr}
        if isinstance(expr, ast.Name):
            where = visible(expr.id, scope, bound, parents)
            if where is None:
                return {UNBOUND.get(expr.id, expr.id)}
            if (expr.id, where) in seen:
                return set()
            return {meaning for value in bound[where][expr.id]
                    for meaning in (resolve(value.expr, parents[where], seen | {(expr.id, where)})
                                    if isinstance(value, Default) else
                                    resolve(value, where, seen | {(expr.id, where)}))}
        if isinstance(expr, ast.Attribute):
            return {f'{base}.{expr.attr}' for base in resolve(expr.value, scope, seen) if base}
        return {ast.unparse(expr)}

    calls = {node: scope for scope in scopes for node in own_nodes(scope, hidden) if isinstance(node, ast.Call)}
    return [ast.unparse(node) for node in ast.walk(tree) if node in calls
            and resolve(node.func, calls[node]) & READERS
            and any(resolve(value, calls[node]) & TARGETS
                    for value in [*node.args, *(word.value for word in node.keywords if word.arg == 'object')])]


def planted_followed(directory, decorator):
    """Follow-ups 31 with `decorator` written over its tokenize-stop check."""
    lines = FOLLOWED.read_text(encoding='utf-8').splitlines()
    index = lines.index(f'    def {CHECK}(self):')
    path = pathlib.Path(directory) / 'planted_followups31.py'
    path.write_text('\n'.join(lines[:index] + [decorator] + lines[index:]) + '\n', encoding='utf-8')
    return path


class StandIns(followups4.TemperatureStandIns, partof.Reporting):
    """The rules of P10-166: they need no IfcOpenShell nor numpy, so they run everywhere; a failure is also a CI
    annotation."""

    def test_a_skip_on_any_python_is_seen_on_every_python(self):
        self.assertEqual(VERSIONS, [version for version in followups32.VERSIONS if version <= (3, 13)])
        with tempfile.TemporaryDirectory() as directory:
            for name, (decorators, versions) in SKIPS.items():
                body = "self.skipTest('3.12') if sys.version_info >= (3, 12) else None" \
                    if name == 'skip_in_the_body' else 'pass'
                with self.subTest(case=name):
                    path = stand_in(directory, name, decorators, body)
                    self.assertEqual(versions, followups32.skipped_on(path, 'StandIns', 'test_it'))

    def test_a_planted_skip_unless_fails_the_guard_on_3_12_and_later(self):
        self.assertEqual([], followups32.skipped_on(FOLLOWED, 'StandIns', CHECK))
        with tempfile.TemporaryDirectory() as directory:
            for decorator, versions in (("    @unittest.skipUnless(sys.version_info < (3, 12), '3.11')", LATER),
                                        ("    @unittest.skipUnless(sys.version_info >= (3, 12), '3.12')", [(3, 11)])):
                with self.subTest(decorator=decorator.strip()):
                    path = planted_followed(directory, decorator)
                    self.assertEqual(versions, followups32.skipped_on(path, 'StandIns', CHECK))

    def test_the_guard_uses_the_every_python_reader(self):
        guard = followups32.StandIns.test_the_tokenize_stop_check_runs_on_every_python
        names = {node.attr if isinstance(node, ast.Attribute) else node.id
                 for node in ast.walk(ast.parse(inspect.getsource(guard).strip()))
                 if isinstance(node, (ast.Name, ast.Attribute))}
        self.assertIn('skipped_on', names)

    def test_the_read_on_branch_runs_on_a_stand_in_3_11(self):
        keys = {name: keys for name, (_, keys) in followups31.KEYS.items()}
        self.assertEqual([], followups32.read_on_failures((3, 11), followups31.READ_ON))
        self.assertEqual([], followups32.read_on_failures((3, 12), keys))
        self.assertNotEqual([], followups32.read_on_failures((3, 11), keys))
        self.assertNotEqual([], followups32.read_on_failures((3, 12), followups31.READ_ON))

    def test_follow_ups_32_reads_no_source_of_shape_or_the_tokenize_stop_check(self):
        tree = ast.parse((HERE / 'test_ids_unit_followups32.py').read_text(encoding='utf-8'))
        self.assertEqual([], source_reads(tree))

    def test_the_local_only_checks_are_named(self):
        doc = ' '.join(inspect.getdoc(followups32).split())
        text = (REPO / 'docs' / 'ifc.md').read_text(encoding='utf-8')
        section = ' '.join(text[text.index('## IDS checks'):text.index('## IFC import to BIM-IR')].split())
        for where, words in (('followups32', doc), ('docs/ifc.md', section)):
            for phrase in ('the 3.11 read-on branch against a real 3.11 tokenize and the digest-origin test run only '
                           'locally', 'CI runs Python 3.12 on a shallow checkout'):
                with self.subTest(where=where, phrase=phrase):
                    self.assertIn(phrase, words)

    def test_the_comment_block_docstring_points_at_key_lines(self):
        doc = ' '.join(inspect.getdoc(followups27.comment_block).split())
        self.assertIn("key_lines' rules", doc)
        for words in RULE_WORDS:
            with self.subTest(words=words):
                self.assertNotIn(words, doc)

    def test_the_follow_ups_31_docstring_says_the_3_11_result_is_pinned(self):
        doc = ' '.join(inspect.getdoc(followups31).split())
        self.assertIn('the 3.11 result is pinned', doc)
        self.assertNotIn('3.11 read on)', doc)

    def test_every_line_of_follow_ups_33_wraps_at_120_columns(self):
        for name in ('test_ids_unit_followups33.py', 'test_ids_unit_followups32.py'):
            lines = (HERE / name).read_text(encoding='utf-8').splitlines()
            with self.subTest(file=name):
                self.assertEqual([], [index + 1 for index, line in enumerate(lines) if len(line) > COLUMNS])

    def test_the_real_tests_still_have_one_reader(self):
        here = (HERE / 'test_ids_unit_followups33.py').read_text(encoding='utf-8')
        self.assertFalse(followups13.reads_si_factor_source(here))
        self.assertEqual(['test_ids_unit_followups13.py'], followups13.si_factor_source_readers(HERE))

    def test_the_ids_section_of_the_ifc_notes_names_the_new_checks(self):
        text = (REPO / 'docs' / 'ifc.md').read_text(encoding='utf-8')
        section = ' '.join(text[text.index('## IDS checks'):text.index('## IFC import to BIM-IR')].split())
        for words in ('P10-166', 'loaded as Python 3.11, 3.12 and 3.13 would',
                      'a skip written for one version only fails the guard on every Python',
                      "the comment_block docstring points at key_lines' rules",
                      'tests/ifc/test_ids_unit_followups33.py'):
            with self.subTest(words=words):
                self.assertIn(words, section)


if __name__ == '__main__':
    unittest.main()
