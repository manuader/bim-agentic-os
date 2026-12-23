"""IDS unit follow-ups 15 (P10-148), on stand-ins.

An integer offset of millions of digits is worded in under a second: 10**(3*10**6) and 2**(10**7) took about 1.4 s on CI with
P10-147, which divided by a power of ten as long as the integer. Its wording is the same as P10-147's for every integer: this
module holds the fuzz against a copy of the P10-147 code (powers of ten, 2**b edges, ties, carries, negatives and random integers
up to 20000 digits), and docs/ifc.md records the larger local fuzz. The follow-ups 13 guard also finds a reader of the source of
_si_factor split across lines and one through an alias. Follow-ups 14 points to this module for its fuzz, not to session notes."""
import math
import pathlib
import random
import re
import tempfile
import time
import unittest
from decimal import Decimal

import ids_unit_helpers as helpers
import test_ids_partof as partof
import test_ids_unit_followups4 as followups4
import test_ids_unit_followups13 as followups13
import test_ids_unit_followups14 as followups14

HERE = pathlib.Path(__file__).resolve().parent
REPO = HERE.parent.parent
# Built once, outside the timed calls; their words were pinned from the P10-147 code.
HUGE = {'10**(3*10**6)': (lambda: 10 ** (3 * 10 ** 6), 'about 1e3000000'),
        '2**(10**7)': (lambda: 2 ** (10 ** 7), 'about 9.05e3010299')}
# Readers of the source of _si_factor that follow-ups 13 missed until P10-148, written so that this text is no such reader.
GET = 'inspect.' + 'getsource'
SPLIT_READER = f'def test(self):\n    source = {GET}(\n        self.ids._si_factor)\n'
ALIAS_READER = f'def test(self):\n    f = self.ids._si_factor\n    source = {GET}(f)\n'
ATTRIBUTE_ALIAS_READER = f'def test(self):\n    self.f = ids_check._si_factor\n    return {GET}(\n        self.f)\n'
OTHER_ALIAS = f'def test(self):\n    f = self.ids._offset_words\n    g = self.ids._si_factor\n    source = {GET}(f)\n'


def p10_147_leading_digits(integer):
    """The P10-147 _leading_digits, copied: six to eight leading digits from a full divmod by 10**shift, then a sticky 1."""
    magnitude = abs(integer)
    shift = max(int(math.log10(magnitude)) - 6, 0)
    head, rest = divmod(magnitude, 10 ** shift)
    sticky = '1' if rest else ''
    return Decimal(f"{'-' if integer < 0 else ''}{head}{sticky}E{shift - len(sticky)}")


def p10_147_plain_number(integer):
    """The P10-147 _plain_number of an integer, copied: the reference the fuzz compares the current words with."""
    wide = integer.bit_length() > 100
    exact = p10_147_leading_digits(integer) if wide else Decimal(integer)
    if not wide and len(exact.as_tuple().digits) <= 30:
        return str(exact)
    mantissa, exponent = format(exact, '.2e').split('e')
    mantissa, exponent = mantissa.rstrip('0').rstrip('.') if '.' in mantissa else mantissa, int(exponent)
    if -5 < exponent < 3:
        return f"about {format(Decimal(f'{mantissa}e{exponent}'), 'f')}"
    return f'about {mantissa}e{exponent}'


def digits(integer):
    """How many digits an integer has, without str(), which refuses more than 4300 of them."""
    count = int(math.log10(abs(integer))) + 1 if integer else 1
    return count + 1 if abs(integer) >= 10 ** count else count - 1 if abs(integer) < 10 ** (count - 1) else count


def fuzz_cases(seed=148, largest=20000):
    """Integers where three leading digits are hardest to get right: powers of ten and their neighbours, 2**b and its
    neighbours, exact ties and their neighbours (1.225e…, 1.235e…), carries (9.995e…), runs of 4s and 9s past the third digit,
    and random integers of 1 to `largest` digits, each also negated."""
    rng = random.Random(seed)
    exponents = sorted({*range(25, 70), *(rng.randrange(70, largest) for _ in range(40)), largest - 4})
    cases = []
    for e in exponents:
        power = 10 ** e
        cases += [power, power - 1, power + 1]
        for head in (1225, 1235, 9995, 9994, 1005, 1015, 5555):
            tie = head * power // 1000
            cases += [tie, tie - 1, tie + 1]
        nines = (125 * 10 ** 50 - 1) * 10 ** (e - 53) + rng.randrange(10 ** (e - 53)) if e > 60 else power // 3
        cases += [125 * power // 1000 - 1, 125 * power // 1000 + 1, nines]  # 1249…9, 1250…01, 1249 and fifty 9s, then any
    for bits in sorted({*range(95, 260), *(rng.randrange(260, int(largest * 3.33)) for _ in range(60))}):
        cases += [2 ** bits, 2 ** bits - 1, 2 ** bits + 1]
    for _ in range(400):
        digits = rng.choice((rng.randrange(1, 60), rng.randrange(60, 2000), rng.randrange(2000, largest)))
        cases.append(rng.randrange(10 ** (digits - 1), 10 ** digits))
    return [case for integer in cases for case in (integer, -integer)]


class StandIns(followups4.TemperatureStandIns, partof.Reporting):
    """The rules of P10-148: they need no IfcOpenShell nor numpy, so they run everywhere; a failure is also a CI annotation."""

    def test_an_integer_of_millions_of_digits_is_worded_well_under_a_second(self):
        """Only _plain_number and _offset_words are timed, each call on its own; the integers are built before. Each must take
        under a quarter of a second, a margin under the 1 s asked: the P10-147 code took 0.72 to 1.04 s per call on CI (ubuntu
        ifc and windows ifc-portable jobs, runs 51213405720 and 51216144924), so 1 s alone would not tell it apart; the P10-148 code took at most
        0.0002 s per call on the same jobs (run 51218422795). The timings are printed as a CI notice."""
        timings = []
        for name, (build, number) in HUGE.items():
            integer = build()
            for offset, words, call in ((integer, number, self.ids._plain_number),
                                        (-integer, number.replace('about ', 'about -'), self.ids._plain_number),
                                        (integer, f'{number}, not zero', self.ids._offset_words)):
                with self.subTest(integer=name, call=call.__name__, negative=offset < 0):
                    start = time.perf_counter()
                    worded = call(offset)
                    elapsed = time.perf_counter() - start
                    timings.append(f'{call.__name__}({"-" if offset < 0 else ""}{name}) {elapsed:.4f} s')
                    self.assertEqual(words, worded)
                    self.assertLess(elapsed, 0.25)
        print(f"\n::notice title=IDS P10-148 timings::{'; '.join(timings)}", flush=True)

    def test_the_words_of_an_integer_are_those_of_p10_147(self):
        """The fuzz: every case is worded exactly as the P10-147 code words it, and as the digits give (follow-ups 14)."""
        cases = fuzz_cases()
        mismatches = [case for case in cases if self.ids._plain_number(case) != p10_147_plain_number(case)]
        self.assertGreater(len(cases), 3000)
        self.assertEqual([], [f'{digits(case)} digits' for case in mismatches[:5]], f'{len(mismatches)} of {len(cases)}')
        for integer in cases[::7]:
            if 30 < digits(integer) <= 4000:  # the digits oracle reads str(), which refuses more than 4300 digits
                with self.subTest(digits=digits(integer), negative=integer < 0):
                    self.assertEqual(followups14.leading_three(integer), self.ids._plain_number(integer))

    def test_the_guard_finds_a_reader_split_across_lines_or_through_an_alias(self):
        """A getsource call with its argument on the next line, a name or an attribute bound to _si_factor and read later, are found;
        an alias of another function read beside an unread alias of _si_factor is not."""
        planted = {'test_ids_planted_split.py': SPLIT_READER, 'test_ids_planted_alias.py': ALIAS_READER,
                   'test_ids_planted_attribute.py': ATTRIBUTE_ALIAS_READER, 'test_ids_planted_other.py': OTHER_ALIAS}
        with tempfile.TemporaryDirectory() as directory:
            for name, text in planted.items():
                (pathlib.Path(directory) / name).write_text(text, encoding='utf-8')
            self.assertEqual(['test_ids_planted_alias.py', 'test_ids_planted_attribute.py', 'test_ids_planted_split.py'],
                             followups13.si_factor_source_readers(directory))
        self.assertFalse(followups13.reads_si_factor_source(pathlib.Path(__file__).read_text(encoding='utf-8')))
        self.assertEqual(['test_ids_unit_followups13.py'], followups13.si_factor_source_readers(HERE))

    def test_follow_ups_14_points_to_a_file_in_the_repo_for_its_fuzz(self):
        doc = ' '.join(followups14.__doc__.split())
        self.assertNotIn('session notes', doc)
        paths = re.findall(r'[\w./-]+\.(?:py|md)\b', doc)
        self.assertIn('tests/ifc/test_ids_unit_followups15.py', paths)
        for path in paths:
            with self.subTest(path=path):
                self.assertTrue((REPO / path).is_file())

    def test_the_ids_section_of_the_ifc_notes_records_the_fuzz(self):
        text = (REPO / 'docs' / 'ifc.md').read_text(encoding='utf-8')
        section = text[text.index('## IDS checks'):text.index('## IFC import to BIM-IR')]
        self.assertIn('P10-148', section)
        self.assertIn('tests/ifc/test_ids_unit_followups15.py', section)


if __name__ == '__main__':
    unittest.main()
