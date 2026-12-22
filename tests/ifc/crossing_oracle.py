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
  pairs where one at least has its flag (a segment of the spline), as `_crossings` checks. Exact arithmetic.
- `fewest(points, flags, trials, seed, spline_only=True, lifts=None)`: the fewest of those crossings over `trials`
  moves, each vertex moved by its own random amount of at most 1e-9 of the size (a vertex of the line on a vertex of
  the spline, or one the line comes back onto, is moved apart from it), plus `lifts[i]` (a plan vector, exact) when given; 0 as soon as one move removes all.
  An outline is a crossing for the oracle when no move does (with enough trials on an outline of few vertices).
"""
from fractions import Fraction
import random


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


def fewest(points, flags, trials, seed, spline_only=True, lifts=None):
    points = [tuple(Fraction(c) for c in p) for p in points]
    xs, ys = [p[0] for p in points], [p[1] for p in points]
    size = max(max(xs) - min(xs), max(ys) - min(ys))
    rng, scale = random.Random(seed), 10 ** 6
    best = None
    for _ in range(trials):
        moved = []
        for i, p in enumerate(points):
            move = [Fraction(rng.randint(-scale, scale), scale) * size / 10 ** 9 for _ in range(2)]
            lift = lifts[i] if lifts else (0, 0)
            moved.append((p[0] + move[0] + Fraction(lift[0]), p[1] + move[1] + Fraction(lift[1])))
        got = count(moved, flags, spline_only)
        best = got if best is None else min(best, got)
        if best == 0:
            break
    return best
