"""IDS unit follow-ups 13 (P10-146), on stand-ins.

A ConversionOffset of zero given as a numpy float (np.float32(0.0), np.float16(-0.0)), a numpy integer or a Decimal
(Decimal(0), Decimal(-0)) is an offset of zero, as 0.0 is: the unit is converted by its factor, never refused as 'not
zero' (until P10-146 it was, since only Python numbers were read as zero; this changes results, see the fuzz against
main in docs/SESSION-2026-12-22-relay447-P8-34-P9-42-P10-146.md). A finite numpy or Decimal offset is written as a plain
number (-459.67), never as numpy or Decimal write it (np.float32(-459.67), Decimal('-459.67')). A number of more than 30
digits is shortened (10**400 is 'about 1e400'). The comment over the offset branch of _si_factor is split into short
sentences, and only this module pins it. numpy is not needed: stand-ins carry the module and class names numpy gives its
types, and real numpy values are checked too where numpy is installed."""
import ast
import inspect
import itertools
import math
import pathlib
import re
import unittest
from decimal import Decimal

import ids_unit_helpers as helpers
import test_ids_unit_followups4 as followups4
import test_ids_unit_followups8 as followups8
import test_ids_unit_followups10 as followups10
import test_ids_unit_followups12 as followups12

try:
    import numpy
except ImportError:  # not installed in every CI job, nor needed: the stand-ins below carry what the checker reads
    numpy = None

FACTOR = followups4.FACTOR
FAHRENHEIT = followups8.FAHRENHEIT
RANKINE = followups8.RANKINE
ZIP_ROWS = 256  # the most combinations a zip of written sequences is expanded to at one position (P10-155)
UNKNOWN = ast.Constant(None)  # an element that is not read, as a starred name in a set gives: never an alias (P10-159)
OFFSET_IF = "if unit.is_a('IfcConversionBasedUnitWithOffset') and not _zero_offset(unit):"
# The comment over the offset branch of _si_factor, in short sentences (P10-146).
OFFSET_COMMENT = ("The refusal names this unit. "
                  "This holds when a project unit of offset zero is given only through it (P10-142). "
                  "A missing, not-a-number, infinite, boolean or text offset is said in words (P10-143, P10-144). "
                  "A numpy or Decimal offset is worded as its Python counterpart (P10-145). "
                  "A finite one is written as a plain number, a long one shortened (P10-146).")

NumpyFloat32 = followups12.NumpyFloat32
NumpyFloat16 = followups12.numpy_type('float16', followups12._NumpyScalar)
NumpyInt64 = followups12.numpy_type('int64', followups12._NumpyScalar)
NumpyLongdouble = followups12.NumpyLongdouble
NumpyBool = followups12.NumpyBool


class _Plain(followups12._NumpyScalar):
    """A numpy float stand-in that also prints itself as numpy does with str() (-459.67), beside its repr."""

    def __init__(self, value, text, plain):
        super().__init__(value, text)
        self.plain = plain

    def __str__(self):
        return self.plain


PlainFloat32 = followups12.numpy_type('float32', _Plain)
PlainInt64 = followups12.numpy_type('int64', _Plain)


def stand_in_zeros():
    """Zero offsets of numpy and Decimal types."""
    return (NumpyFloat32(0.0, 'np.float32(0.0)'), NumpyFloat16(-0.0, 'np.float16(-0.0)'), NumpyInt64(0, 'np.int64(0)'),
            NumpyLongdouble(0.0, "np.longdouble('0.0')"), Decimal(0), Decimal(-0), Decimal('-0'), Decimal('0.000'),
            Decimal('0E+5'))


def numpy_zeros():
    if numpy is None:
        return ()
    return (numpy.float32(0.0), numpy.float16(-0.0), numpy.float64(-0.0), numpy.longdouble(0.0), numpy.int64(0),
            numpy.uint8(0))


def stand_in_numbers():
    """Finite non-zero offsets of numpy and Decimal types, and the words of the refusal."""
    return ((PlainFloat32(-459.67, 'np.float32(-459.67)', '-459.67'), '-459.67, not zero'),
            (PlainInt64(-5, 'np.int64(-5)', '-5'), '-5, not zero'),
            (Decimal('-459.67'), '-459.67, not zero'), (Decimal('1.50'), '1.50, not zero'), (Decimal(3), '3, not zero'),
            (Decimal('1e400'), '1E+400, not zero'), (Decimal('-1e400'), '-1E+400, not zero'))


def numpy_numbers():
    if numpy is None:
        return ()
    return ((numpy.float32(-459.67), '-459.67, not zero'), (numpy.float16(2.5), '2.5, not zero'),
            (numpy.float64(-459.67), '-459.67, not zero'), (numpy.int64(-5), '-5, not zero'),
            (numpy.uint8(3), '3, not zero'))


def reads_si_factor_source(text):
    """Whether a test's text reads the source of _si_factor: it holds the offset branch's `if`, a line calls getsource(
    and names _si_factor (P10-147), or its code calls getsource on _si_factor, also split across lines or through a name
    or an attribute bound to it, or imported as another name (P10-148), bound to it last before getsource reads it
    (P10-149), also through a chain of names (g = f) or past a rebinding that may not run, as one in a branch (P10-150),
    in a with body or after it in a loop body, and through tuple, starred, for and with targets and getattr(ids,
    '_si_factor') (P10-151), past a tuple target of another length than its value, through a starred written value, a
    match-case capture, attrgetter, vars, a __dict__, an f-string name, renamed imports and a for over enumerate, zip or
    a written dict (P10-152), an f-string conversion !s and a written dict with duplicate keys read as Python builds it
    (P10-153), an empty format spec and a nested f-string of constants (P10-154)."""
    if OFFSET_IF in text or any('getsource(' in line and '_si_factor' in line for line in text.splitlines()):
        return True
    try:
        tree = ast.parse(text)
    except SyntaxError:  # a text that is no Python has no calls to read: the two text checks above are all it gets
        return False
    # Out of scope, as no test writes them: getattr with a name that is not a plain string or an f-string of constants
    # (an f-string with a placeholder), an alias handed through a function, a container (rest[0] after *rest, = ...) or
    # another module, a tuple or list assignment from anything but a written tuple, list or set (a starred value in a
    # written tuple or list that is not a written tuple, list or set; P10-159, though a tuple or list is followed when
    # it is starred, directly or through starred tuples or lists, in a set: x, f = {*(*xs, SI)}, {*(*(*xs, SI),)};
    # P10-160, P10-161), a tuple bound to a name and unpacked later (for t in zip(...): h, f = t; P10-159), the
    # elements any starred value in a set other than a written tuple, list or set spreads: a name, call or dict
    # (P10-159) and a slice, comprehension or conditional (x, f = {*[SI][:1], 0}, f, = {*((SI,) if xs else ())};
    # P10-160), each read as never an alias, though Python may spread SI from it, a for over anything but a written
    # tuple, list or set, a written dict (its keys, values or items) or enumerate or zip of those (a for over any other
    # call, as dict(zip(...))), a with target other than contextlib.nullcontext(...), also imported as another name, a
    # capture inside a sequence, mapping or class pattern, an attrgetter bound to a name before it is called, a dict
    # read other than by subscript (vars(ids).get(...)), a callable bound to another name than by import
    # (n = contextlib.nullcontext), a binding inside a nested function (read as if it ran where it is written), an
    # f-string with a conversion other than !s or a format spec other than an empty one or s (f'{"_si_factor"!r}'
    # quotes it), and a getsource itself bound to another name (from inspect import getsource as gs; P10-153), a
    # non-empty format spec that gives the text back (f'{"_si_factor":10}'), a constant under unary minus as a dict key
    # (-1 and -1.0 are one key, but are not folded, so both pairs stay), and a property read between two name keys, or
    # a key's own __hash__ or __eq__, that rebinds the name (P10-154), and list, sorted, reversed, zip or enumerate
    # rebound (list = ..., def sorted, an import as zip, a for over enumerate), whose call is still read as the builtin
    # (P10-157), and a starred dict in a written tuple, list or set ({*{SI: 0}} spreads its keys; P10-158). Each needs
    # data flow, not a walk of one module.
    #
    # Bindings are read in the order of the text, the whole module as one scope (P10-149). A chain g = f carries an
    # alias. A rebinding in a branch, loop, try, match case, conditional expression, the right of and/or or a
    # comprehension may not run, so it keeps the alias, even when every branch rebinds; one that always runs ends it
    # (P10-150). So does one in a with body, which contextlib.suppress may cut short, and a loop body is read again
    # until it adds no alias, so a read before a binding in it sees what that binding gives on a second pass. A tuple,
    # list or starred target takes a written tuple or list slot by slot, all values read before any target, a for target
    # each element of a written tuple, list or set, and a with target the value given to contextlib.nullcontext
    # (P10-151). A tuple target of another length than its written value binds nothing, as Python raises, and a starred
    # written tuple or list in a value is spread. A match-case capture of the whole subject takes it. attrgetter of the
    # name called on an object, vars(...), globals() or a __dict__ subscripted by it, and an f-string of constants in
    # getattr are the function. nullcontext and attrgetter are also read under a name they are imported as. A for takes
    # the elements of a written dict, its keys, values or items, and of enumerate or zip of written sequences (P10-152).
    # Since P10-153 an f-string conversion !s of a constant text is that text, and a written dict keeps, of duplicate
    # keys (1 and True are one key), the first key with the last value; any other key (a call, subscript or attribute)
    # may differ, so its pairs stay apart. Since P10-154 an empty format spec gives the text as it is, so does a nested
    # f-string of constants, and a plain name written twice is one key only when nothing between its two places may run
    # code (conservatively: a call, subscript, operator, := or any part but a constant, a name or an attribute read
    # between them, as g() may rebind k, keeps both pairs). Equal constants are one key whatever runs between them. A
    # pair kept apart may still be merged by Python, which then holds fewer pairs, so a for or zip over such a dict lets
    # each position take any pair written at it or after it (zip((1, 2), {k: 0, g(): 0, k: 0, SI: 0}) may give SI).
    # Since P10-155 a zip past ZIP_ROWS combinations at one position gives each target leaf every option of its column,
    # never None. Since P10-156 a for over list(seq), sorted(seq), reversed(seq) and enumerate(seq, start) over written
    # sequences (sorted with key or reverse, the start given or by keyword) takes what seq may put at each position (any
    # of seq's elements for sorted), and the format spec s gives the text as it is. Still not followed: dict(zip(...)),
    # as any other call (a for over it takes no alias), and a format spec other than an empty one or s, even one that
    # gives the text back (f'{"_si_factor":10}'). Since P10-157 the options of each position are de-duplicated by node
    # identity, so nested sorted or reversed calls hold at most the elements written (7 deep over 9 names took minutes),
    # and a set display, which Python iterates in hash order, not in written order, may put any of its elements at any
    # position (zip((0,), {OTHER, SI}) may give SI), also through list() or sorted() of it. Since P10-158 options are
    # de-duplicated by structure: two tuples are one option when their parts are one node each or both a constant, so
    # the tuples enumerate, zip and a dict's items() build anew stay as few as the names written (sorted(enumerate(...))
    # 5 deep took 25 s), and a starred set in a written tuple, list or set is spread with no written order: from it on
    # each position may take any element from it on, as the set may also be shorter than written. And a tuple or starred
    # target assigned a set, or a written tuple or list that spreads one (x, f = {OTHER, SI}, *_, f = {OTHER, SI}), lets
    # each leaf take any element, and binds none when the set can never hold enough (x, f, g = {OTHER, SI} raises).
    # Since P10-159 the leaves before the first starred set take their exact element, as a for does (f, g = (SI,
    # *{OTHER}) gives g no alias), and Python raises when fewer leaves than those are written. And a starred name, call
    # or dict in a set (f, g = {*xs, SI}) spreads elements that are never an alias, so the set may also be longer than
    # written: each leaf may take any element written in it, and a zip over it pairs every position of the others.
    # Since P10-160 a starred written tuple or list inside a set is read as a set, since a set keeps no order: a starred
    # name in it is spread as one directly in the set (x, f = {*(*xs, SI)} may give f SI), also through starred tuples
    # or lists (P10-161: x, f = {*(*(*xs, SI),)} may give f SI).
    imports = [alias for node in ast.walk(tree) if isinstance(node, ast.ImportFrom) for alias in node.names
               if alias.asname]
    names = {alias.asname for alias in imports if alias.name == '_si_factor'}
    renamed = {alias.asname: alias.name for alias in imports if alias.name in ('nullcontext', 'attrgetter')}
    return _AliasReader(names, renamed).reads(tree)


class _AliasReader(ast.NodeVisitor):
    """Walks a module in the order its text runs: a value before the names it is assigned to, so that `f = getsource(f)`
    reads the f bound before it. A name or attribute is an alias of _si_factor from an assignment of _si_factor to it
    until another assignment to it (P10-149: f = ids._si_factor; f = ids._offset_words; getsource(f) reads no source of
    _si_factor). An assignment of an alias makes another (g = f), and one that may not run only ever adds an alias,
    never ends one (P10-150). A loop body is walked until it adds no alias, which ends since a part that may not run
    never removes one (P10-151). `renamed` maps a name a callable is imported as to its own name (from contextlib import
    nullcontext as nc; P10-152)."""

    def __init__(self, names, renamed=None):
        # depth: how many parts that may not run hold the node
        self.names, self.found, self.depth = set(names), False, 0
        self.renamed = dict(renamed or {})

    def reads(self, tree):
        self.visit(tree)
        return self.found

    def visit_Call(self, node):
        if node.args and self._callee(node.func) == 'getsource' and self._alias(node.args[0]):
            self.found = True
        self.generic_visit(node)

    def _alias(self, value):
        return value is not None and (self._names_si_factor(value) or ast.unparse(value) in self.names)

    def _callee(self, node):
        """The last name of `node`, a bare name read through the names imported as another (nc for nullcontext;
        P10-152)."""
        name = _attribute_or_name(node)
        return self.renamed.get(name, name) if isinstance(node, ast.Name) else name

    def _names_si_factor(self, node):
        """Whether `node` is _si_factor itself: self.ids._si_factor, ids_check._si_factor, _si_factor, getattr of an
        object and the name as a plain string, with or without a default (P10-151), or as an f-string of constants,
        attrgetter of the name (or a dotted path ending in it) called on an object, and vars(...), globals() or a
        __dict__ subscripted by it (P10-152)."""
        if isinstance(node, ast.Call) and self._callee(node.func) == 'getattr' and len(node.args) >= 2:
            return _text(node.args[1]) == '_si_factor'
        if (isinstance(node, ast.Call) and isinstance(node.func, ast.Call)
                and self._callee(node.func.func) == 'attrgetter'):
            getter = node.func
            name = _text(getter.args[0]) if len(getter.args) == 1 and not getter.keywords else None
            return len(node.args) == 1 and name is not None and name.split('.')[-1] == '_si_factor'
        if isinstance(node, ast.Subscript) and _text(node.slice) == '_si_factor':
            mapping = node.value
            if isinstance(mapping, ast.Attribute):
                return mapping.attr == '__dict__'
            return isinstance(mapping, ast.Call) and not mapping.keywords and (
                (self._callee(mapping.func) == 'vars' and len(mapping.args) == 1)
                or (self._callee(mapping.func) == 'globals' and not mapping.args))
        return _attribute_or_name(node) == '_si_factor'

    def _bind(self, targets, value):
        if value is None:  # an annotation alone binds nothing
            return
        self.visit(value)
        self._assign(targets, value)

    def _assign(self, targets, value):
        """Binds each target to `value` (None: a value that is no alias), every value read before any target is
        bound."""
        leaves = [leaf for target in targets for leaf in _leaves(target, value)]
        aliases = [any(self._alias(option) for option in part) if isinstance(part, list) else self._alias(part)
                   for _, part in leaves]  # a list: options any of which may be there (P10-158)
        for (target, _), alias in zip(leaves, aliases):
            self.visit(target)
            if alias:
                self.names.add(ast.unparse(target))
            elif not self.depth:
                self.names.discard(ast.unparse(target))

    def _maybe(self, *parts):
        """Visits parts that may not run: a binding in them adds an alias and ends none."""
        self.depth += 1
        for part in parts:
            for node in part if isinstance(part, list) else [part]:
                self.visit(node)
        self.depth -= 1

    def _loop(self, run):
        """Runs `run` as a loop body that may not run, again until it adds no alias: the passes after the first
        (P10-151)."""
        self.depth += 1
        while True:
            before = len(self.names)
            run()
            if len(self.names) == before:
                break
        self.depth -= 1

    def _for_target(self, target, iterable):
        """A for target takes each element of what `_elements` reads; of anything else, no alias."""
        elements = self._elements(iterable)
        for element in elements if elements is not None else [None]:
            self._assign([target], element)

    def _elements(self, iterable):
        """The elements a for over `iterable` takes, or None when they are not written out: every element `_column` may
        put at any position."""
        column = self._column(iterable)
        return None if column is None else [element for options in column for element in options]

    def _column(self, iterable):
        """What a for over `iterable` takes, position by position, or None when it is not written out: a list holding,
        for each position, every element that may be there; the real sequence is no longer than the list. A written
        tuple, list or set (a starred written one spread), the keys of a written dict and its keys(), values() or
        items(), and enumerate or zip of those (P10-152). A dict whose keys are not all known to differ may hold fewer
        pairs than written, so each position may hold any element written at it or after it, and zip pairs each position
        of one column with what may be at that position in the others (P10-154: zip((1, 2), {k: 0, g(): 0, k: 0, SI: 0})
        may give SI). Each position's real element is among its options: options may hold elements that are never there,
        never miss one that is. Past ZIP_ROWS combinations at a position a zip gives each target leaf every option of
        its column instead (P10-155, see _rows): then each leaf's real element is among the options of its column, not
        each real tuple among the rows given, which is enough only because a for target never ends an alias. Since
        P10-156 also list(seq), the same column; sorted(seq), with key or reverse, whose positions each may hold any
        element of seq; reversed(seq), whose position i may hold what seq may hold at any position up to its last but i,
        since seq may be shorter than its column; and enumerate(seq, start), as enumerate(seq) (an index is never an
        alias). Since P10-157 a set, which Python iterates in hash order, lets each position take any of its elements,
        and the options of each position are de-duplicated by node identity, so nested sorted(seq) or reversed(seq)
        calls hold no more options than seq has elements. Since P10-158 they are de-duplicated by structure (see
        _distinct), so the tuples enumerate, zip and items() build anew are as few as the shapes the written names can
        make, and a starred set in a written tuple, list or set lets each position from it on take any element from it
        on, the positions before it keeping theirs (see _loose). Since P10-159 a set that holds a starred name, call or
        dict ({*xs, SI}) may be longer than written: its column is an _Open one, whose later positions may hold any
        element written in the set or one that is never an alias; zip pads such a column to the others (to the
        longest when all are open), and enumerate, list, sorted and reversed of one stay open."""
        if isinstance(iterable, (ast.Tuple, ast.List, ast.Set)):
            loose = _loose(iterable.elts, isinstance(iterable, ast.Set))
            if loose is None:
                return None
            spread, unordered, unbounded = loose  # unordered: the first position a starred set spreads to (P10-158)
            if isinstance(iterable, ast.Set):
                unordered = 0  # P10-157: a set is not iterated in its written order
            if unordered is None:
                return [[element] for element in spread]
            rest = spread[unordered:]  # a set may be shorter than written, so what follows it may come sooner
            column = [[element] for element in spread[:unordered]] + [rest for _ in rest]
            return _open(column, rest + [UNKNOWN]) if unbounded else column  # P10-159: it may be longer, too
        if isinstance(iterable, ast.Dict):
            return _dict_column(iterable, 'keys')
        if not isinstance(iterable, ast.Call):
            return None
        function, arguments, keywords = iterable.func, iterable.args, [keyword.arg for keyword in iterable.keywords]
        if isinstance(function, ast.Attribute) and isinstance(function.value, ast.Dict) and not arguments + keywords:
            return _dict_column(function.value, function.attr)
        if not isinstance(function, ast.Name) or any(isinstance(argument, ast.Starred) for argument in arguments):
            return None
        allowed = {'enumerate': {'start'}, 'sorted': {'key', 'reverse'}}.get(function.id, set())
        if None in keywords or len(set(keywords)) < len(keywords) or not set(keywords) <= allowed:
            return None  # **kw, a keyword given twice or one the call does not take (P10-156)
        if function.id == 'enumerate' and (len(arguments) == 1 or (len(arguments) == 2 and not keywords)):
            inner = self._column(arguments[0])
            if inner is None:
                return None
            column = [[ast.Tuple(elts=[ast.Constant(index), element], ctx=ast.Load()) for element in options]
                      for index, options in enumerate(inner)]
            if not isinstance(inner, _Open):
                return column
            return _open(column, [ast.Tuple(elts=[UNKNOWN, element], ctx=ast.Load()) for element in inner.beyond])
        if function.id in ('list', 'sorted', 'reversed') and len(arguments) == 1:  # P10-156
            inner = self._column(arguments[0])
            if inner is None or function.id == 'list':
                return inner
            if isinstance(inner, _Open):  # P10-159: any element, written or not, may come at any position
                every = _distinct([element for options in inner for element in options] + inner.beyond)
                return _open([every for _ in inner], every)
            if function.id == 'sorted':
                every = _distinct(element for options in inner for element in options)
                return [every for _ in inner]
            return [_distinct(element for options in inner[:len(inner) - index] for element in options)
                    for index in range(len(inner))]
        if function.id == 'zip' and arguments:
            columns = [self._column(argument) for argument in arguments]
            if any(column is None for column in columns):
                return None
            closed = [len(column) for column in columns if not isinstance(column, _Open)]
            length = min(closed) if closed else max(len(column) for column in columns)
            padded = [column + [column.beyond] * (length - len(column)) if isinstance(column, _Open) else column
                      for column in columns]  # P10-159: a column that may be longer pairs every later position
            rows = [_rows(options) for options in zip(*padded)]
            return rows if closed else _open(rows, _rows([column.beyond for column in columns]))
        return None

    def visit_If(self, node):
        self.visit(node.test)
        self._maybe(node.body, node.orelse)

    def visit_IfExp(self, node):
        self.visit(node.test)
        self._maybe(node.body, node.orelse)

    def visit_While(self, node):
        self.visit(node.test)
        self._loop(lambda: self._maybe(node.body, node.test))
        self._maybe(node.orelse)

    def visit_For(self, node):
        self.visit(node.iter)
        self._loop(lambda: (self._for_target(node.target, node.iter), self._maybe(node.body)))
        self._maybe(node.orelse)

    visit_AsyncFor = visit_For

    def visit_With(self, node):
        for item in node.items:
            self.visit(item.context_expr)
            if item.optional_vars is not None:
                self._assign([item.optional_vars], self._entered(item.context_expr))
        self._maybe(node.body)  # contextlib.suppress may stop it at any statement (P10-151)

    visit_AsyncWith = visit_With

    def visit_Try(self, node):
        self._maybe(node.body, node.handlers, node.orelse)
        for statement in node.finalbody:  # runs whatever the rest does
            self.visit(statement)

    visit_TryStar = visit_Try

    def visit_Match(self, node):
        """A case may not run; a capture of the whole subject in it (case f, case ... as f, either side of |) takes the
        subject, one inside a sequence, mapping or class pattern a part of it, which is no alias (P10-152)."""
        self.visit(node.subject)
        self.depth += 1
        for case in node.cases:
            self.visit(case.pattern)
            for name in _captures(case.pattern):
                self._assign([ast.Name(id=name, ctx=ast.Store())], node.subject)
            self._maybe([case.guard] if case.guard is not None else [], case.body)
        self.depth -= 1

    def _entered(self, manager):
        """What a with statement binds for `manager`: the value given to contextlib.nullcontext, also imported as
        another name (P10-152), else None (no alias)."""
        if isinstance(manager, ast.Call) and self._callee(manager.func) == 'nullcontext':
            if manager.args:
                return manager.args[0]
            return next((keyword.value for keyword in manager.keywords if keyword.arg == 'enter_result'), None)
        return None

    def visit_BoolOp(self, node):
        self.visit(node.values[0])
        self._maybe(node.values[1:])

    def visit_ListComp(self, node):
        def run():
            for generator in node.generators:
                self.visit(generator.iter)
                self._for_target(generator.target, generator.iter)
                self._maybe(generator.ifs)
            self._maybe([node.key, node.value] if isinstance(node, ast.DictComp) else [node.elt])
        self._loop(run)

    visit_SetComp = visit_GeneratorExp = visit_DictComp = visit_ListComp

    def visit_Assign(self, node):
        self._bind(node.targets, node.value)

    def visit_AnnAssign(self, node):
        self._bind([node.target], node.value)

    def visit_NamedExpr(self, node):
        self._bind([node.target], node.value)


def _rows(options):
    """The tuples a zip may give at one position, from the options of each of its columns there: every combination of
    them while there are at most ZIP_ROWS, else (P10-155) as many tuples as the longest options hold, the i-th taking
    the i-th option of each column (its last once it has no more), so that each target leaf still takes every option of
    its column there. A for target never ends an alias, so a leaf that takes each option of its own column finds every
    alias that the combinations give it; only the combinations themselves are lost, which nothing reads. Never None: a
    for over a zip of written sequences stays followed however long, and 5 columns of 10 pairs a dict may shorten take
    milliseconds, not the seconds 10**5 combinations at their first position took. This rests on _rows being reached
    only through _column from _for_target, which runs at loop depth above 0, where an assignment never ends an alias:
    outside a loop the last option bound would end the alias an earlier one gave, and the rows given are not the real
    tuples. P10-156 pins that dependency from the code and on every plant (tests/ifc/test_ids_unit_followups23.py)."""
    if math.prod(len(choices) for choices in options) <= ZIP_ROWS:
        return [ast.Tuple(elts=list(row), ctx=ast.Load()) for row in itertools.product(*options)]
    return [ast.Tuple(elts=[choices[min(index, len(choices) - 1)] for choices in options], ctx=ast.Load())
            for index in range(max(len(choices) for choices in options))]


def _distinct(elements):
    """`elements` without repeats of one shape (see _shape), in their order: a node read twice binds what it binds once
    (P10-157), and so do two tuples whose parts are one node each or both a constant, as the tuples enumerate, zip and
    a dict's items() build anew for each option (P10-158: (0, a) and (1, a) bind a to the same leaf, and an index, as
    any constant, is never an alias)."""
    return list({_shape(element): element for element in elements}.values())


def _shape(node):
    """What binding `node` to a target depends on: a tuple by the shapes of its parts, any constant as one, any other
    node as itself (P10-158)."""
    if isinstance(node, ast.Tuple):
        return ('tuple',) + tuple(_shape(element) for element in node.elts)
    return ('constant',) if isinstance(node, ast.Constant) else id(node)


def _leaves(target, value):
    """The names, attributes and subscripts `target` binds, each with its part of `value` (None when no part is known):
    a tuple or list target takes a written tuple or list slot by slot, a starred one the rest as a list, which is no
    alias; of a written value of another length it binds none (P10-152). Since P10-158 a part may be a list of options,
    any of which may be there: a tuple or list target assigned a set, or a written tuple or list that spreads one (x, f
    = {a, SI}, *_, f = {a, SI}, f, g = *{a}, SI), lets each leaf take any element of it, as Python unpacks a set in hash
    order, and binds none when the set can never hold enough elements (x, f, g = {a, SI} raises). Since P10-159 the
    leaves before the first starred set take their exact element, as _column gives a for (f, g = (SI, *{a}) gives f SI
    only), those from it on any element from it on, a leaf after a starred target any element from the target's place or
    the first starred set on, whichever comes first, and none is bound when fewer leaves are written than the exact
    elements (f, = (SI, a, *{b}) raises). And a starred name, call or dict in a set (f, g = {*xs, SI}) adds elements
    that are never an alias, as many as it holds, so no length makes Python raise."""
    if isinstance(value, list):
        grouped = {}  # each leaf, by node, with every part any option gives it
        for option in value:
            for leaf, part in _leaves(target, option):
                grouped.setdefault(id(leaf), (leaf, []))[1].extend(part if isinstance(part, list) else [part])
        return list(grouped.values())
    if isinstance(target, ast.Starred):
        return _leaves(target.value, None)
    if not isinstance(target, (ast.Tuple, ast.List)):
        return [(target, value)]
    elements = target.elts
    stars = [index for index, element in enumerate(elements) if isinstance(element, ast.Starred)]
    parts = _spread(value.elts) if isinstance(value, (ast.Tuple, ast.List)) else None
    loose = None
    if parts is None and isinstance(value, (ast.Tuple, ast.List, ast.Set)):
        loose = _loose(value.elts, isinstance(value, ast.Set))
    if loose is not None:  # a set, or a starred set in a written tuple or list: from it on, any element at any leaf
        spread, unordered, unbounded = loose
        unordered = 0 if isinstance(value, ast.Set) else unordered
        if len(stars) > 1 or (not unbounded and len(elements) - len(stars) > len(spread)) or (
                not stars and len(elements) < unordered):
            return []  # Python raises: a set holds at most its written elements, and those before it are exact
        unknown = [UNKNOWN] if unbounded else []  # P10-159: elements a starred name in a set gives, never an alias
        leaves = []
        for index, element in enumerate(elements):
            if isinstance(element, ast.Starred):
                part = None
            elif stars and index > stars[0]:  # counted from the end: the value may be as short as the targets
                part = spread[min(stars[0], unordered):] + unknown
            else:
                part = spread[index] if index < unordered else spread[unordered:] + unknown
            leaves.extend(_leaves(element, part))
        return leaves
    if parts is not None and len(parts) != len(elements) and not (len(stars) == 1 and len(parts) >= len(elements) - 1):
        return []  # Python raises ValueError before binding any of them, so none is bound (P10-152)
    if parts is not None and not stars and len(parts) == len(elements):
        pairs = list(zip(elements, parts))
    elif parts is not None and len(stars) == 1 and len(parts) >= len(elements) - 1:
        star, after = stars[0], len(elements) - stars[0] - 1
        pairs = (list(zip(elements[:star], parts[:star])) + [(elements[star], None)]
                 + list(zip(elements[star + 1:], parts[len(parts) - after:])))
    else:
        pairs = [(element, None) for element in elements]
    return [leaf for element, part in pairs for leaf in _leaves(element, part)]


def _spread(elements):
    """The written elements of a tuple, list or set, a starred written tuple or list spread in place, or None when a
    starred element is anything else (P10-152: f, g = *(OTHER,), SI binds g to SI)."""
    spread = []
    for element in elements:
        if not isinstance(element, ast.Starred):
            spread.append(element)
        elif isinstance(element.value, (ast.Tuple, ast.List)):
            inner = _spread(element.value.elts)
            if inner is None:
                return None
            spread.extend(inner)
        else:
            return None
    return spread


def _loose(elements, in_set=False):
    """The written elements of a tuple, list or set (`in_set`), each starred written tuple, list or set spread in
    place, the first position a starred set spreads to (None when none does), and whether the sequence may hold more
    elements than written, or None when a starred element is anything else, as a starred dict (P10-158: (*{a, b}, c)
    gives [a, b, c], 0 and False, though the set may give b first and hold one element). Since P10-159 a starred name,
    call, dict or any other value directly in a set ({*xs, SI}) spreads elements that are not read: each is never an
    alias, they may be any number, and from there on the order is lost, as from a starred set. Since P10-160 a starred
    written tuple or list inside a set is read as a set, since a set keeps no order: a starred name in it ({*(*xs, SI)})
    is spread as one directly in the set, while in a written tuple or list it is still not read. Since P10-161 that
    also holds through starred tuples or lists ({*(*(*xs, SI),)}), as the in-a-set flag is carried down."""
    spread, unordered, unbounded = [], None, False
    for element in elements:
        if not isinstance(element, ast.Starred):
            spread.append(element)
            continue
        if not isinstance(element.value, (ast.Tuple, ast.List, ast.Set)):
            if not in_set:
                return None
            unordered = len(spread) if unordered is None else unordered
            unbounded = True
            continue
        in_a_set = in_set or isinstance(element.value, ast.Set)  # P10-160: inside a set no order is kept
        inner = _loose(element.value.elts, in_a_set)
        if inner is None:
            return None
        if unordered is None and (isinstance(element.value, ast.Set) or inner[1] is not None):
            unordered = len(spread) + (0 if isinstance(element.value, ast.Set) else inner[1])
        spread.extend(inner[0])
        unbounded = unbounded or inner[2]
    return spread, unordered, unbounded


class _Open(list):
    """A column (see _AliasReader._column) whose sequence may be longer than the list: each position past it may
    hold any option of `beyond` (P10-159)."""


def _open(column, beyond):
    """`column` as an _Open column whose later positions may hold any option of `beyond`."""
    column = _Open(column)
    column.beyond = _distinct(beyond)
    return column


def _dict_column(written, method):
    """The column (see _AliasReader._column) of a written dict's keys, values or items (`method`), or None."""
    built = _built(written)
    if built is None or method not in ('keys', 'values', 'items'):
        return None
    pairs, exact = built
    elements = [{'keys': key, 'values': value, 'items': ast.Tuple(elts=[key, value], ctx=ast.Load())}[method]
                for key, value in pairs]
    if exact:
        return [[element] for element in elements]
    # a merge Python makes shifts what follows it to the left
    return [elements[index:] for index in range(len(elements))]


def _built(written):
    """The (key, value) pairs of a written dict as Python builds it and whether they are exactly its pairs, or None when
    it spreads another (**x): of duplicate keys, the first key is kept with the last value (P10-153: {'a': SI, 'a':
    OTHER} holds OTHER only). Only keys known to be the same are merged: equal constants (1, True, 1.0) and one plain
    name written twice with nothing between its two places that may run code (P10-154: g() in {k: SI, g(): 0, k: OTHER}
    may rebind k, as may a :=). Any other key (next(it), x(), self.k[0], a property self.k, a name beside another key)
    may or may not equal another, so its pair is kept apart: the pairs then hold every key and value Python may keep,
    but Python may hold fewer of them, so they are not exact (P10-154: a zip over them must not take their positions as
    Python's)."""
    if None in written.keys:
        return None
    order = [part for key, value in zip(written.keys, written.values) for part in (key, value)]  # as Python reads them
    pairs, slots = [], {}  # slots: the pair of each key and, for a name, where it was last read
    for position, (key, value) in enumerate(zip(written.keys, written.values)):
        index = len(pairs)
        if isinstance(key, ast.Constant):
            try:
                index = slots.setdefault(('constant', key.value), (index, None))[0]
            except TypeError:  # only this branch hashes a key: a constant that cannot be compared is kept on its own
                index = len(pairs)
        elif isinstance(key, ast.Name):
            earlier = slots.get(('name', key.id))
            if earlier is not None and not any(_may_run_code(part) for part in order[earlier[1] + 1:2 * position]):
                index = earlier[0]
            slots[('name', key.id)] = (index, 2 * position)
        if index == len(pairs):
            pairs.append((key, value))
        else:
            pairs[index] = (pairs[index][0], value)
    exact = len(pairs) < 2 or all(isinstance(key, ast.Constant) for key, _ in pairs)  # unequal constants always differ
    return pairs, exact


def _may_run_code(node):
    """Whether reading `node` may run code that rebinds a name, conservatively: anything but constants, names and
    attribute reads (a property that rebinds one is not followed; P10-154)."""
    return any(not isinstance(part, (ast.Constant, ast.Name, ast.Attribute, ast.expr_context))
               for part in ast.walk(node))


def _captures(pattern):
    """The names a match pattern binds to the whole subject: case f, case ... as f, and those on every side of |
    (P10-152)."""
    if isinstance(pattern, ast.MatchAs) and pattern.name is not None:
        return [pattern.name] + (_captures(pattern.pattern) if pattern.pattern is not None else [])
    if isinstance(pattern, ast.MatchOr):
        return sorted({name for alternative in pattern.patterns for name in _captures(alternative)})
    return []


def _text(node):
    """The text of a plain string or of an f-string of constants (f'_si_factor', f'_si_{"factor"}'; P10-152), also
    converted by !s, which gives a text back as it is (f'{"_si_factor"!s}'; P10-153), formatted by an empty spec, which
    does too, or nested (f'{"_si_factor":}', f'{f"_si_factor"}'; P10-154), or formatted by the spec s, which gives a
    text as it is (f'{"_si_factor":s}'; P10-156), else None."""
    if isinstance(node, ast.Constant):
        return node.value if isinstance(node.value, str) else None
    if not isinstance(node, ast.JoinedStr):
        return None
    parts = []
    for part in node.values:
        if isinstance(part, ast.FormattedValue):
            if part.conversion not in (-1, ord('s')) or (part.format_spec is not None
                                                          and _text(part.format_spec) not in ('', 's')):
                return None
            part = part.value
        text = _text(part)
        if text is None:
            return None
        parts.append(text)
    return ''.join(parts)


def _attribute_or_name(node):
    """The last name of `node`: getsource for inspect.getsource or getsource, None for anything else."""
    return node.attr if isinstance(node, ast.Attribute) else node.id if isinstance(node, ast.Name) else None


def si_factor_source_readers(directory):
    """The names of the IDS tests in `directory` that read the source of _si_factor, sorted."""
    return sorted(path.name for path in pathlib.Path(directory).glob('test_ids*.py')
                  if reads_si_factor_source(path.read_text(encoding='utf-8')))


class StandIns(followups4.TemperatureStandIns, unittest.TestCase):
    """The rules of P10-146: they need no IfcOpenShell nor numpy, so they run everywhere."""

    refusals = followups10.StandIns.refusals

    def rankine(self, offset, component=None):
        return self.fahrenheit(component, entity=helpers.WITH_OFFSET, name=RANKINE, ConversionOffset=offset)

    def absolute(self, unit):
        """An absolute temperature 20 in the project unit `unit`: as a property, as an attribute; and a difference
        20."""
        units = self.units(unit)
        return (units.property_value(followups4.conversions._Entity(helpers.TEMPERATURE, wrappedValue=20.0), 'x'),
                self.delta(units, 20.0, entity='IfcLightSourceGoniometric', name='ColourTemperature'),
                self.delta(units, 20.0))

    def test_a_numpy_or_decimal_zero_offset_is_converted_by_its_factor_like_zero(self):
        """Directly, over another unit of offset zero, and as the factor's unit of one: 20 is 20 times the factor (or
        its square), as with 0.0, never refused."""
        for offset in stand_in_zeros() + numpy_zeros():
            for label, unit, scale in (('direct', self.rankine(offset), FACTOR),
                                       ('over 0.0', self.rankine(offset, self.rankine(0.0)), FACTOR * FACTOR),
                                       ('under 0.0', self.rankine(0.0, self.rankine(offset)), FACTOR * FACTOR)):
                with self.subTest(offset=repr(offset), type=type(offset).__name__, unit=label):
                    self.assertTrue(self.ids._zero_offset(unit))
                    self.assertEqual(scale, self.ids._si_factor(unit, helpers.TEMPERATURE_UNIT, 'KELVIN', 1, 'x'))
                    for value in self.absolute(unit):
                        self.assertAlmostEqual(20.0 * scale, value, delta=1e-12)
                    reference = self.absolute(self.rankine(0.0, self.rankine(0.0)) if label != 'direct'
                                              else self.rankine(0.0))
                    self.assertEqual(reference, self.absolute(unit))

    def test_a_numpy_or_decimal_zero_offset_is_never_refused_as_not_zero(self):
        for offset in stand_in_zeros() + numpy_zeros():
            with self.subTest(offset=repr(offset), type=type(offset).__name__):
                self.assertEqual(FACTOR, self.ids._si_factor(self.rankine(offset), helpers.TEMPERATURE_UNIT, 'KELVIN',
                                                             1, 'x'))
                self.assertIsNone(self.ids._no_absolute_zero(self.rankine(offset)))

    def test_a_numpy_boolean_false_and_a_decimal_nan_are_not_zero(self):
        """np.False_ equals 0 but is a boolean; a Decimal NaN, quiet or signalling, is not a number: both stay
        refused."""
        cases = [(NumpyBool(False, 'np.False_'), 'a boolean, not a number'), (False, 'a boolean, not a number'),
                 (Decimal('NaN'), 'not a number'), (Decimal('sNaN'), 'not a number'), ('0', 'a text, not a number')]
        if numpy is not None:
            cases.append((numpy.bool_(False), 'a boolean, not a number'))
        for offset, what in cases:
            with self.subTest(offset=repr(offset)):
                self.assertFalse(self.ids._zero_offset(self.rankine(offset)))
                for message in self.refusals(self.rankine(offset)):
                    self.assertIn(followups10.refused_for(RANKINE, what), message)

    def test_a_finite_numpy_or_decimal_offset_is_written_as_a_plain_number(self):
        """In the words and in the refusal, directly and nested: -459.67, never np.float32(-459.67) or
        Decimal('-459.67')."""
        for offset, words in stand_in_numbers() + numpy_numbers():
            with self.subTest(offset=repr(offset), type=type(offset).__name__):
                self.assertEqual(words, self.ids._offset_words(offset))
                inner = self.fahrenheit(entity=helpers.WITH_OFFSET, ConversionOffset=offset)
                for unit in (inner, self.rankine(0.0, inner)):
                    for message in self.refusals(unit):
                        self.assertIn(followups10.refused_for(FAHRENHEIT, words), message)
                        self.assertNotIn('np.', message)
                        self.assertNotIn('Decimal', message)
                        self.assertNotIn(RANKINE, message)

    def test_a_number_longer_than_30_digits_is_shortened(self):
        """10**400 is 'about 1e400', in the words and in the refusal; 30 digits are written out, 31 are not."""
        cases = ((10 ** 400, 'about 1e400'), (-10 ** 400, 'about -1e400'), (10 ** 5000 + 1, 'about 1e5000'),
                 (123456789 * 10 ** 40, 'about 1.23e48'), (10 ** 30, 'about 1e30'), (10 ** 29 + 1, str(10 ** 29 + 1)),
                 (-(10 ** 29 + 1), str(-(10 ** 29 + 1))), (Decimal(10 ** 400), 'about 1e400'),
                 (Decimal('0.1234567890123456789012345678901'), 'about 0.123'))
        for offset, number in cases:
            with self.subTest(digits=len(str(abs(offset)).replace('.', '')) if abs(offset) < 10 ** 4000 else 'many'):
                words = self.ids._offset_words(offset)
                self.assertEqual(f'{number}, not zero', words)
                self.assertLessEqual(len(words), 45)
                for message in self.refusals(self.fahrenheit(entity=helpers.WITH_OFFSET, ConversionOffset=offset)):
                    self.assertIn(followups10.refused_for(FAHRENHEIT, words), message)

    def test_python_offsets_keep_their_words(self):
        """The words of P10-143 to P10-145 for Python values are unchanged."""
        cases = ((None, 'missing'), (float('nan'), 'not a number'), (float('inf'), 'infinite'),
                 (float('-inf'), 'minus infinite'), (True, 'a boolean, not a number'), ('x', 'a text, not a number'),
                 (-459.67, '-459.67, not zero'), (1, '1, not zero'), (2.5, '2.5, not zero'),
                 (1e300, '1e+300, not zero'), (Decimal('Infinity'), 'infinite'),
                 (NumpyFloat32(float('nan'), 'np.float32(nan)'), 'not a number'))
        for offset, words in cases:
            with self.subTest(offset=repr(offset)):
                self.assertEqual(words, self.ids._offset_words(offset))

    def test_the_stand_ins_carry_the_names_numpy_gives(self):
        for cls, name in ((NumpyFloat16, 'float16'), (NumpyInt64, 'int64'), (PlainFloat32, 'float32'),
                          (PlainInt64, 'int64')):
            with self.subTest(name=name):
                self.assertEqual(('numpy', name), (cls.__module__, cls.__name__))
        if numpy is not None:
            self.assertEqual('-459.67', str(numpy.float32(-459.67)))
            self.assertEqual('np.float32(-459.67)', repr(numpy.float32(-459.67)))

    def test_the_offset_branch_comment_is_in_short_sentences(self):
        """The comment lines between the offset branch's `if` and its `raise`, joined, are exactly the short
        sentences."""
        source = inspect.getsource(self.ids._si_factor)
        lines = [line.strip() for line in source.splitlines()]
        start = lines.index(OFFSET_IF) + 1
        end = next(index for index in range(start, len(lines)) if lines[index].startswith('raise '))
        self.assertTrue(all(line.startswith('# ') for line in lines[start:end]), lines[start:end])
        self.assertEqual(OFFSET_COMMENT, ' '.join(line[2:] for line in lines[start:end]))
        sentences = [s for s in re.split(r'(?<=\.) ', OFFSET_COMMENT)]
        self.assertGreaterEqual(len(sentences), 4)
        for sentence in sentences:
            with self.subTest(sentence=sentence):
                self.assertLessEqual(len(re.sub(r' \(P10-[^)]*\)', '', sentence).split()), 15)
                self.assertNotIn(';', sentence)

    def test_only_this_module_pins_the_offset_branch_comment(self):
        """No other IDS test reads the comment over the offset branch, nor the source of _si_factor at all (follow-ups
        11 and 12 did until P10-146, follow-ups 10 until P10-147)."""
        here = pathlib.Path(__file__).resolve()
        self.assertEqual([here.name], si_factor_source_readers(here.parent))
        for module in (followups12, __import__('test_ids_unit_followups11')):
            with self.subTest(module=module.__name__):
                self.assertFalse(hasattr(module, 'OFFSET_COMMENT'))


if __name__ == '__main__':
    unittest.main()
