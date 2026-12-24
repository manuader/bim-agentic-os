"""An independent count of the crossings of an outline with a spline (P8-31); pure Python, no IfcOpenShell, not a test
module (discovery reads only test_*.py).

The review of P8-29 judged `_crossings` against outlines moved by tiny random amounts in exact fractions: an outline
whose spline only touches or runs along its other segments can be moved so that nothing crosses it, while a real
crossing stays whatever the move. This keeps that oracle as a helper:

- `curve(form, params)`: points of a B-spline (`spline` forms of the tests: control points, degree, multiplicities,
  knots, weights None) evaluated by de Boor in exact fractions at `params`, so points of a straight part along h 0 are
  exactly on it.
- `count(points, flags, spline_only=True)`: proper crossings (each segment with its ends strictly on both sides of the
  other) between segments of the closed polygon `points` that are not next to each other; with `spline_only`, only
  pairs where one at least has its flag (a segment of the spline), as `_crossings` checked before P8-33 (it now checks
  every pair). Exact arithmetic.
- `fewest(points, flags, trials, seed, spline_only=True)`: the fewest of those crossings over `trials` moves, each
  vertex moved independently by its own random amount, at most 1e-9 of the size along each axis (seeded by `seed`);
  0 as soon as one move removes all. The moves are blind: nothing moves a touching pair apart on purpose (a vertex of
  the line on a vertex or a segment of the spline goes to either side at random), so a touch is cleared only when the
  trials happen to find a move that clears it, and an outline folding along itself several times may need more trials
  than are given. An outline is a crossing for the oracle when no move does (with enough trials on an outline of few
  vertices); a proper crossing stays whatever the move.
- `untangles(points)` (P8-34): fold-aware and exact, no random moves. True when some move of the vertices, however
  small, leaves the closed polygon with no crossing at all, every pair counted (it is weakly simple), False when every
  move leaves one: it settles the outlines running back along themselves that `fewest` leaves unsettled.
  Its strip system follows the literature on weakly simple polygons (cited in its docstring); its agreement with
  small moves is checked by tests, not proved; its solver is iterative (P8-36).
"""
from fractions import Fraction
import itertools
import random

BUDGET_SPENT = 'untangles: budget spent'  # the message of the ValueError past a budget (P8-43)


def _basis_point(points, degree, knots, t):
    """de Boor: the point of the clamped spline at t (exact when its inputs are)."""
    n = len(points) - 1
    k = max(i for i in range(degree, n + 1) if knots[i] <= t) if t < knots[n + 1] else n
    d = [points[j + k - degree] for j in range(degree + 1)]
    for r in range(1, degree + 1):
        for j in range(degree, r - 1, -1):
            i = j + k - degree
            alpha = (t - knots[i]) / (knots[i + degree + 1 - r] - knots[i])
            d[j] = tuple((1 - alpha) * a + alpha * b for a, b in zip(d[j - 1], d[j]))
    return d[degree]


def curve(form, params):
    control, degree, multiplicities, values, weights = form
    if weights is not None:
        raise ValueError('only non-rational splines')
    knots = [Fraction(v) for v, m in zip(values, multiplicities) for _ in range(m)]
    points = [tuple(Fraction(c) for c in p) for p in control]
    return [_basis_point(points, degree, knots, Fraction(t)) for t in params]


def _cross(a, b, c, d):
    def turn(p, q, r):
        return (q[0] - p[0]) * (r[1] - p[1]) - (q[1] - p[1]) * (r[0] - p[0])

    return turn(a, b, c) * turn(a, b, d) < 0 and turn(c, d, a) * turn(c, d, b) < 0


def count(points, flags, spline_only=True):
    n = len(points)
    found = 0
    for i in range(n):
        for j in range(i + 2, n):
            if (i == 0 and j == n - 1) or (spline_only and not (flags[i] or flags[j])):
                continue
            found += _cross(points[i], points[(i + 1) % n], points[j], points[(j + 1) % n])
    return found


def fewest(points, flags, trials, seed, spline_only=True):
    points = [tuple(Fraction(c) for c in p) for p in points]
    xs, ys = [p[0] for p in points], [p[1] for p in points]
    size = max(max(xs) - min(xs), max(ys) - min(ys))
    rng, scale = random.Random(seed), 10 ** 6
    best = None
    for _ in range(trials):
        moved = []
        for p in points:
            move = [Fraction(rng.randint(-scale, scale), scale) * size / 10 ** 9 for _ in range(2)]
            moved.append((p[0] + move[0], p[1] + move[1]))
        got = count(moved, flags, spline_only)
        best = got if best is None else min(best, got)
        if best == 0:
            break
    return best


def _turn(p, q, r):
    return (q[0] - p[0]) * (r[1] - p[1]) - (q[1] - p[1]) * (r[0] - p[0])


def _inside(p, a, b):
    """p lies on the segment ab, strictly between its ends."""
    return p != a and p != b and _turn(a, b, p) == 0 and min(a[0], b[0]) <= p[0] <= max(a[0], b[0]) and min(a[1], b[1]) <= p[1] <= max(a[1], b[1])


def _around(v, w):
    """A key that sorts the directions from v counterclockwise from the east (exact)."""
    dx, dy = w[0] - v[0], w[1] - v[1]
    return (0 if dy > 0 or (dy == 0 and dx > 0) else 1, _Slope(dx, dy))


class _Slope:
    def __init__(self, dx, dy):
        self.d = (dx, dy)

    def __lt__(self, other):
        return self.d[0] * other.d[1] - self.d[1] * other.d[0] > 0


def _walk(points):
    """The closed polygon `points` cut at every vertex lying on one of its segments: the vertices it passes in turn,
    or None when two of its segments cross properly (exact)."""
    pts = []
    for p in points:
        p = tuple(Fraction(c) for c in p)
        if not pts or p != pts[-1]:
            pts.append(p)
    while len(pts) > 1 and pts[0] == pts[-1]:
        pts.pop()
    n = len(pts)
    segments = [(pts[i], pts[(i + 1) % n]) for i in range(n)]
    if any(_cross(*segments[i], *segments[j]) for i in range(n) for j in range(i + 1, n)):
        return None
    walk = []
    for a, b in segments:
        walk.append(a)
        walk += sorted({p for p in pts if _inside(p, a, b)}, key=lambda p: (p[0] - a[0]) * (b[0] - a[0]) + (p[1] - a[1]) * (b[1] - a[1]))
    return walk


def _satisfiable(clauses, variables, budget):
    """DPLL with unit propagation: whether some assignment of `variables` (1 to it) meets every clause (lists of
    literals, -v for not v); ValueError past `budget` decisions. The search is iterative, its open decisions kept on a
    list (P8-36): it recursed once per decision before, so an outline needing more decisions than the recursion limit
    (about 1000) raised RecursionError."""
    watch = {}
    for c in clauses:
        for lit in c:
            watch.setdefault(-lit, []).append(c)
    value, trail, decisions = {}, [], [0]

    def assign(lit):
        queue = [lit]
        while queue:
            lit = queue.pop()
            got = value.get(abs(lit))
            if got is not None:
                if got != (lit > 0):
                    return False
                continue
            value[abs(lit)] = lit > 0
            trail.append(abs(lit))
            for c in watch.get(lit, ()):  # clauses holding -lit, now false there
                free, met = None, False
                for other in c:
                    v = value.get(abs(other))
                    if v is None:
                        if free is not None:
                            free = 0
                            break
                        free = other
                    elif v == (other > 0):
                        met = True
                        break
                if met or free == 0:
                    continue
                if free is None:
                    return False
                queue.append(free)
        return True

    def undo(mark):
        while len(trail) > mark:
            del value[trail.pop()]

    def solve():
        stack = []  # the open decisions: (variable, trail mark before it, whether its second value is set)
        while True:
            open_ = next((v for v in range(1, variables + 1) if v not in value), None)
            if open_ is None:
                return True
            decisions[0] += 1
            if decisions[0] > budget:
                raise ValueError(BUDGET_SPENT)
            mark = len(trail)
            if assign(open_):
                stack.append((open_, mark, False))
                continue
            undo(mark)
            if assign(-open_):
                stack.append((open_, mark, True))
                continue
            undo(mark)
            while True:  # both values fail: back to the latest decision whose second value is not yet tried
                if not stack:
                    return False
                var, mark, second = stack.pop()
                undo(mark)
                if not second:
                    if assign(-var):
                        stack.append((var, mark, True))
                        break
                    undo(mark)

    for c in clauses:
        if not c:
            return False
        if len(c) == 1 and not assign(c[0]):
            return False
    return solve()


def untangles(points, budget=10 ** 5):
    """Fold-aware and exact (P8-34): True when some move of the vertices, however small, leaves the closed polygon
    `points` with no crossing at all (it is weakly simple), False when every move leaves one (it crosses).

    Every pair of segments counts, as `count(..., spline_only=False)`. A proper crossing stays whatever the move: False.
    Otherwise every vertex that lies on another segment cuts it, so the polygon walks a plane graph whose edges it may
    pass several times (running along itself, folding back, a spur). A small move draws the passes of an edge as
    parallel strands in one order all along it and joins them in a small disc round each vertex of the graph; the drawing
    has no crossing exactly when, round every vertex, no two of those joins interleave. Whether some order of the strands
    of every edge does it is decided exactly (each pair of strands of an edge left or right of each other, a boolean;
    the orders consistent and no two joins interleaving, clauses; DPLL), so nothing depends on random trials, unlike
    `fewest`. `budget` bounds the decisions (ValueError past it).

    Weakly simple polygons and the strip system read here (the walk drawn in a thin neighbourhood of a plane graph, a
    disc round each vertex and a strip along each edge) come from the literature: Chang, Erickson and Xu, Detecting
    weakly simple polygons (SODA 2015), and Akitaya, Aloupis, Erickson and Tóth, Recognizing weakly simple polygons
    (SoCG 2016; Discrete Comput. Geom. 2017), who decide it in polynomial time. This is not their algorithm: it is a
    small exponential search (clauses and DPLL) for the test outlines, and that its strand orders agree with small moves
    of the vertices (an order with no interleaving join exactly when some move leaves no crossing) is checked by tests,
    not proved: it agrees with the blind `fewest` wherever that one settles an outline, on the 12000 outlines of the
    P8-33 fuzz and the fresh fuzz of test_import_spline_join_followups10.py, and on outlines judged by hand."""
    walk = _walk(points)
    if walk is None:
        return False
    m = len(walk)
    steps = [(walk[i], walk[(i + 1) % m]) for i in range(m)]
    strands = {}  # edge (its ends in sorted order) -> the steps along it
    for i, (a, b) in enumerate(steps):
        strands.setdefault(tuple(sorted((a, b))), []).append(i)
    edge_of = {i: tuple(sorted(s)) for i, s in enumerate(steps)}
    nodes = {}  # vertex -> its edges, counterclockwise from the east
    for edge in strands:
        for v, w in (edge, edge[::-1]):
            nodes.setdefault(v, []).append(edge)
    for v, edges in nodes.items():
        edges.sort(key=lambda e: _around(v, e[1] if e[0] == v else e[0]))
    pair = {}  # (edge, s, t) with s < t -> variable: strand s is left of strand t going along edge from its first end
    for e, ss in strands.items():
        for s, t in itertools.combinations(sorted(ss), 2):
            pair[(e, s, t)] = len(pair) + 1
    clauses = []
    for e, ss in strands.items():  # left of is an order
        for s, t, u in itertools.combinations(sorted(ss), 3):
            a, b, c = pair[(e, s, t)], pair[(e, t, u)], pair[(e, s, u)]
            clauses += [[-a, -b, c], [a, b, -c]]

    def left(e, s, t):
        """(variable, sign): strand s left of t on edge e is variable == sign."""
        return (pair[(e, s, t)], True) if s < t else (pair[(e, t, s)], False)

    for v, edges in nodes.items():
        rank = {e: k for k, e in enumerate(edges)}
        joins = [(i, (i + 1) % m) for i in range(m) if steps[i][1] == v]
        for (p, q), (r, s) in itertools.combinations(joins, 2):
            slots = (p, q, r, s)
            # The variables comparing slots on the same edge.
            used = sorted({left(edge_of[x], x, y)[0] for x, y in itertools.combinations(slots, 2) if edge_of[x] == edge_of[y] and x != y})
            for bits in itertools.product((False, True), repeat=len(used)):
                truth = dict(zip(used, bits))

                def before(x, y):
                    """Slot x comes before slot y counterclockwise round v, cut at the east."""
                    ex, ey = edge_of[x], edge_of[y]
                    if ex != ey:
                        return rank[ex] < rank[ey]
                    var, sign = left(ex, x, y)
                    is_left = truth[var] == sign
                    # Counterclockwise round the first end of the edge the strands come right to left.
                    return is_left != (v == ex[0])

                inside = lambda z: before(p, z) != before(q, z) and z not in (p, q)  # noqa: E731
                if inside(r) != inside(s):
                    clauses.append([-u if b else u for u, b in zip(used, bits)])
    return _satisfiable(clauses, len(pair), budget)
