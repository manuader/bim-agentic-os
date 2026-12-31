"""IDS unit follow-ups 16 (P10-149), on stand-ins.

An integer of more than 200 bits is worded under the caller's decimal rounding, as format() rounds: half to even by default, up
under ROUND_CEILING. Under a rounding that is not to the nearest (ROUND_DOWN, ROUND_CEILING and the like) it is read from its top
200 bits as under half to even unless its digits after the third are within one in 10**50 of a three-digit boundary (as 10**k
is); until P10-149 every such integer took the exact path. The exact path, taken by those and by integers within one in 10**50
of a half (1.225e…), divides by a power of five instead of a power of ten: about half a second at 3,000,000 digits (over a
second on the macOS CI runner). Its words are those of the P10-148 code under all eight roundings: this module holds the fuzz
against that code, read from the pinned excerpt ids_check_p10_148_excerpt.txt (P10-150; a hand copy until then), and docs/ifc.md
records the larger local fuzz. The follow-ups 13 guard reads alias assignments in order: a name bound to _si_factor and then to
another function is no reader. Follow-ups 13 points to the session file that holds its fuzz, not to session notes."""
import decimal
import math
import pathlib
import random
import re
import sys
import tempfile
import time
import unittest
from decimal import Context, Decimal, getcontext, localcontext

import test_ids_partof as partof
import test_ids_unit_followups4 as followups4
import test_ids_unit_followups13 as followups13
import test_ids_unit_followups15 as followups15

HERE = pathlib.Path(__file__).resolve().parent
REPO = HERE.parent.parent
ROUNDINGS = (decimal.ROUND_HALF_EVEN, decimal.ROUND_HALF_UP, decimal.ROUND_HALF_DOWN, decimal.ROUND_DOWN, decimal.ROUND_UP,
             decimal.ROUND_CEILING, decimal.ROUND_FLOOR, decimal.ROUND_05UP)
# Integers that take the exact path, with their words under the rounding they are timed in; built in the test, outside the timed calls.
EXACT = (('10**(3*10**6)', 0, 0, decimal.ROUND_DOWN, 'about 1e3000000'),  # a three-digit boundary itself
         ('10**(3*10**6)', 0, 0, decimal.ROUND_CEILING, 'about 1e3000000'),
         ('10**(3*10**6)-1', 0, -1, decimal.ROUND_DOWN, 'about 9.99e2999999'),
         ('-10**(3*10**6)', 0, 0, decimal.ROUND_CEILING, 'about -1e3000000'),
         ('1225*10**(3*10**6-3)', 1, 0, decimal.ROUND_HALF_EVEN, 'about 1.22e3000000'),  # a tie
         ('1225*10**(3*10**6-3)+1', 1, 1, decimal.ROUND_HALF_EVEN, 'about 1.23e3000000'))
BOUND = 2.0 if sys.platform == 'darwin' else 1.0  # seconds per exact-path call at 3,000,000 digits; see the test
REPEATS = 3  # each exact-path case is timed this many times and the least is held to BOUND (P8-75): a stall only adds time
GET = 'inspect.' + 'getsource'
# Alias assignments read in order: only the last binding of a name before getsource reads it counts (P10-149).
REBOUND = f'def test(self):\n    f = self.ids._si_factor\n    f = self.ids._offset_words\n    source = {GET}(f)\n'
REBOUND_ATTRIBUTE = f'def test(self):\n    self.f = ids_check._si_factor\n    self.f = ids_check._plain_number\n    return {GET}(self.f)\n'
BOUND_LAST = f'def test(self):\n    f = self.ids._offset_words\n    f = self.ids._si_factor\n    source = {GET}(f)\n'
READ_BEFORE = f'def test(self):\n    f = self.ids._si_factor\n    source = {GET}(f)\n    f = self.ids._offset_words\n'
SELF_READ = f'def test(self):\n    f = self.ids._si_factor\n    f = {GET}(f)\n'
SESSION = 'docs/SESSION-2026-12-22-relay447-P8-34-P9-42-P10-146.md'
# Lines 840 to 887 of runtimes/ifc/ids_check.py at commit c3b0c0a (P10-148), byte for byte; follow-ups 17 pins them.
EXCERPT = HERE / 'ids_check_p10_148_excerpt.txt'


def p10_148_reference(path=EXCERPT):
    """The P10-148 _plain_number and _leading_digits, compiled from the pinned excerpt of ids_check.py with the names it reads
    from that module (P10-150: until then they were copied here by hand)."""
    namespace = {'Context': Context, 'Decimal': Decimal, 'MAX_EMAX': decimal.MAX_EMAX, 'MIN_EMIN': decimal.MIN_EMIN,
                 'getcontext': getcontext, 'localcontext': localcontext, 'math': math,
                 **{name: getattr(decimal, name) for name in ('ROUND_HALF_DOWN', 'ROUND_HALF_EVEN', 'ROUND_HALF_UP')}}
    exec(compile(path.read_text(encoding='utf-8'), str(path), 'exec'), namespace)
    return namespace['_leading_digits'], namespace['_plain_number']


p10_148_leading_digits, p10_148_plain_number = p10_148_reference()


def boundary_cases(seed=149):
    """Integers whose fourth digit on are all 0s or all 9s for 50 digits and more, the ones a directed rounding finds hardest:
    three-digit boundaries and their neighbours, also a 1 far below the fiftieth digit, each also negated."""
    rng = random.Random(seed)
    cases = []
    for e in sorted({*range(62, 140), *(rng.randrange(140, 20000) for _ in range(30))}):
        for head in (100, 123, 999, 500, 125, 995, rng.randrange(100, 1000)):
            boundary = head * 10 ** (e - 2)
            far = 10 ** rng.randrange(0, e - 55)
            cases += [boundary, boundary - 1, boundary + 1, boundary - far, boundary + far]
    return [case for integer in cases for case in (integer, -integer)]


class StandIns(followups4.TemperatureStandIns, partof.Reporting):
    """The rules of P10-149: they need no IfcOpenShell nor numpy, so they run everywhere; a failure is also a CI annotation."""

    def test_an_integer_on_the_exact_path_is_worded_under_a_second(self):
        """A three-digit boundary under ROUND_DOWN and ROUND_CEILING and a tie under half to even take the exact path; each call
        of _plain_number alone is timed and must take under 1 s, except on macOS. The P10-148 code took 1.2 to 1.6 s per such call
        on CI (it built 10**shift; run 51271021894), the P10-149 code 0.52 s on the ubuntu ifc job and 0.54 to 0.64 s on the
        windows ifc-portable job, but 1.08 to 1.45 s on the macOS arm64 ifc-portable job (runs 51271475871, 51275851304 and
        51321207824), where the 1 s bound is not checked: 5**shift itself takes that long there, and only a 2 s bound is held. Each
        case is timed REPEATS times and the least of them is held to the bound (P8-75: a stalled shared macOS runner took 2.07 and
        2.43 s for one call), so only a call that is slow every time fails. The timings are printed as a CI notice."""
        power = 10 ** (3 * 10 ** 6)
        bases = (power, 1225 * power // 1000)
        timings = []
        for name, base, add, rounding, words in EXACT:
            integer = -bases[base] if name.startswith('-') else bases[base] + add
            with self.subTest(integer=name, rounding=rounding), localcontext() as context:
                context.rounding = rounding
                samples = []
                for _ in range(REPEATS):
                    start = time.perf_counter()
                    worded = self.ids._plain_number(integer)
                    samples.append(time.perf_counter() - start)
                    self.assertEqual(words, worded)
                elapsed = min(samples)
                timings.append(f"{name} {rounding} {elapsed:.3f} s (least of {', '.join(f'{sample:.3f}' for sample in samples)})")
                self.assertLess(elapsed, BOUND, f'least of {REPEATS} timed calls; samples {[round(sample, 3) for sample in samples]} s')
        print(f"\n::notice title=IDS P10-149 exact-path timings::{'; '.join(timings)}", flush=True)

    def test_an_integer_far_from_a_boundary_is_read_fast_under_any_rounding(self):
        """2**(10**7) (9.0498…e3010299) is far from every three-digit boundary and half: it takes milliseconds under every
        rounding, not the exact path (the P10-148 code took 0.7 to 1.2 s under each rounding but the three to the nearest). Each
        case is timed REPEATS times and the least of them is held to 0.25 s (P8-76, as P8-75 for the exact path)."""
        integer = 2 ** (10 ** 7)
        up = (decimal.ROUND_HALF_EVEN, decimal.ROUND_HALF_UP, decimal.ROUND_HALF_DOWN, decimal.ROUND_UP, decimal.ROUND_CEILING)
        samples = []  # P8-77 mutation: hoisted, not reset per case
        for rounding in ROUNDINGS:
            for sign in (1, -1):
                away = rounding in up if sign > 0 else rounding in up[:4] + (decimal.ROUND_FLOOR,)
                words = f"about {'-' if sign < 0 else ''}{'9.05' if away else '9.04'}e3010299"
                with self.subTest(rounding=rounding, negative=sign < 0), localcontext() as context:
                    context.rounding = rounding
                    signed = sign * integer
                    for _ in range(REPEATS):
                        start = time.perf_counter()
                        worded = self.ids._plain_number(signed)
                        samples.append(time.perf_counter() - start)
                        self.assertEqual(words, worded)
                    self.assertLess(min(samples), 0.25,
                                    f'least of {REPEATS} timed calls; samples {[round(sample, 3) for sample in samples]} s')

    def test_format_takes_the_callers_rounding_on_an_integer_over_200_bits(self):
        """1234…e303 of over 1000 bits: 1.23 under half to even, 1.24 under ROUND_CEILING (and minus 1.23 for its negative),
        as format() rounds its leading digits in the caller's context; ROUND_FLOOR mirrors it."""
        integer = 1234 * 10 ** 300 + 56789
        self.assertGreater(integer.bit_length(), 200)
        cases = ((decimal.ROUND_HALF_EVEN, integer, 'about 1.23e303'), (decimal.ROUND_CEILING, integer, 'about 1.24e303'),
                 (decimal.ROUND_CEILING, -integer, 'about -1.23e303'), (decimal.ROUND_FLOOR, -integer, 'about -1.24e303'),
                 (decimal.ROUND_FLOOR, integer, 'about 1.23e303'))
        for rounding, number, words in cases:
            with self.subTest(rounding=rounding, negative=number < 0), localcontext() as context:
                context.rounding = rounding
                self.assertEqual(words, self.ids._plain_number(number))
                self.assertEqual(f'{words}, not zero', self.ids._offset_words(number))
                self.assertEqual(rounding, getcontext().rounding)  # the caller's context is left as it was

    def test_the_words_of_an_integer_are_those_of_p10_148_under_every_rounding(self):
        """The fuzz: every case of follow-ups 15 and every boundary case is worded exactly as the P10-148 code words it, under
        each of the eight roundings."""
        cases = followups15.fuzz_cases(seed=149, largest=6000) + boundary_cases()
        self.assertGreater(len(cases), 14000)
        for rounding in ROUNDINGS:
            with self.subTest(rounding=rounding), localcontext() as context:
                context.rounding = rounding
                mismatches = [case for case in cases if self.ids._plain_number(case) != p10_148_plain_number(case)]
                self.assertEqual([], [f'{followups15.digits(case)} digits' for case in mismatches[:5]],
                                 f'{len(mismatches)} of {len(cases)}')

    def test_the_guard_reads_alias_assignments_in_order(self):
        """A name or attribute bound to _si_factor and then to another function before getsource reads it is no reader; bound
        to _si_factor last, or read before it is bound again, it is one."""
        planted = {'test_ids_planted_rebound.py': REBOUND, 'test_ids_planted_rebound_attribute.py': REBOUND_ATTRIBUTE,
                   'test_ids_planted_bound_last.py': BOUND_LAST, 'test_ids_planted_read_before.py': READ_BEFORE,
                   'test_ids_planted_self_read.py': SELF_READ}
        with tempfile.TemporaryDirectory() as directory:
            for name, text in planted.items():
                (pathlib.Path(directory) / name).write_text(text, encoding='utf-8')
            self.assertEqual(['test_ids_planted_bound_last.py', 'test_ids_planted_read_before.py', 'test_ids_planted_self_read.py'],
                             followups13.si_factor_source_readers(directory))
        self.assertFalse(followups13.reads_si_factor_source(pathlib.Path(__file__).read_text(encoding='utf-8')))
        self.assertEqual(['test_ids_unit_followups13.py'], followups13.si_factor_source_readers(HERE))

    def test_follow_ups_13_points_to_a_file_in_the_repo_for_its_fuzz(self):
        doc = ' '.join(followups13.__doc__.split())
        self.assertNotIn('session notes', doc)
        paths = re.findall(r'[\w./-]+\.(?:py|md)\b', doc)
        self.assertIn(SESSION, paths)
        for path in paths:
            with self.subTest(path=path):
                self.assertTrue((REPO / path).is_file())

    def test_the_ids_section_of_the_ifc_notes_states_the_exact_path(self):
        text = (REPO / 'docs' / 'ifc.md').read_text(encoding='utf-8')
        section = ' '.join(text[text.index('## IDS checks'):text.index('## IFC import to BIM-IR')].split())
        self.assertIn('P10-149', section)
        self.assertIn('tests/ifc/test_ids_unit_followups16.py', section)
        self.assertIn('ROUND_CEILING', section)
        self.assertIn('one in 10**50 of a half', section)


if __name__ == '__main__':
    unittest.main()
