"""The timing pins of IDS unit follow-ups 16 (exact path P8-75, far from a boundary P8-76), read from their source with ast.

Shared CI runners (the macOS arm64 ifc-portable job above all) now and then stall one timed call: one call took 2.07 s and
another 2.43 s against the 2 s bound there (relay495, run 52839288294). A stall only adds time, so each exact-path case is
timed REPEATS (at least 3) times with time.perf_counter and the least of those samples is held to BOUND, which is unchanged:
2.0 s on macOS, 1.0 s elsewhere. The failure message gives every sample. Since P8-76 the far-from-boundary pin (2**(10**7)
under every rounding and sign) is held the same way: each case is timed REPEATS times in a `for _ in range(REPEATS)` loop, the
words are checked on every call, and the least sample is held to 0.25 s, which is unchanged."""
import ast
import pathlib
import unittest

import test_ids_partof as partof

HERE = pathlib.Path(__file__).resolve().parent
SOURCE = HERE / 'test_ids_unit_followups16.py'
TEST = 'test_an_integer_on_the_exact_path_is_worded_under_a_second'
FAR = 'test_an_integer_far_from_a_boundary_is_read_fast_under_any_rounding'


def module_constants(tree):
    return {target.id: node.value for node in tree.body if isinstance(node, ast.Assign)
            for target in node.targets if isinstance(target, ast.Name)}


def timed_test(tree, name=TEST):
    return next(node for node in ast.walk(tree) if isinstance(node, ast.FunctionDef) and node.name == name)


def calls(node, name):
    """Calls of an attribute or a name `name` under `node`."""
    found = []
    for call in ast.walk(node):
        if isinstance(call, ast.Call):
            function = call.func
            if (isinstance(function, ast.Attribute) and function.attr == name) or (isinstance(function, ast.Name) and function.id == name):
                found.append(call)
    return found


class TimingPin(partof.Reporting):
    def setUp(self):
        self.tree = ast.parse(SOURCE.read_text(encoding='utf-8'))
        self.constants = module_constants(self.tree)
        self.test = timed_test(self.tree)

    def test_the_bound_is_unchanged(self):
        self.assertEqual("2.0 if sys.platform == 'darwin' else 1.0", ast.unparse(self.constants['BOUND']))

    def test_each_case_is_timed_at_least_three_times(self):
        repeats = self.constants.get('REPEATS')
        self.assertIsInstance(repeats, ast.Constant, 'REPEATS is a module constant')
        self.assertIsInstance(repeats.value, int)
        self.assertGreaterEqual(repeats.value, 3)
        loops = [node for node in ast.walk(self.test) if isinstance(node, ast.For) and ast.unparse(node.iter) == 'range(REPEATS)']
        self.assertEqual(1, len(loops), 'one loop over range(REPEATS)')
        self.assertEqual(2, len(calls(loops[0], 'perf_counter')), 'the start and the end of each call are read in the loop')
        self.assertEqual(1, len(calls(loops[0], '_plain_number')), 'the call itself is in the loop')
        self.assertEqual(2, len(calls(self.test, 'perf_counter')), 'no call is timed outside the loop')

    def test_the_least_sample_is_held_to_the_bound_and_every_sample_is_reported(self):
        pins = [call for call in calls(self.test, 'assertLess') if len(call.args) >= 2 and ast.unparse(call.args[1]) == 'BOUND']
        self.assertEqual(1, len(pins), 'one assertLess against BOUND')
        pin = pins[0]
        held = ast.unparse(pin.args[0])
        if held != 'min(samples)':  # or a name bound to min(samples)
            bound = [node for node in ast.walk(self.test) if isinstance(node, ast.Assign) and ast.unparse(node.value) == 'min(samples)'
                     and [ast.unparse(target) for target in node.targets] == [held]]
            self.assertEqual(1, len(bound), f'{held} is min(samples)')
        message = pin.args[2] if len(pin.args) > 2 else next((k.value for k in pin.keywords if k.arg == 'msg'), None)
        self.assertIsNotNone(message, 'the pin has a failure message')
        self.assertIn('samples', {node.id for node in ast.walk(message) if isinstance(node, ast.Name)}, 'it reports every sample')
        appends = [call for call in calls(self.test, 'append') if ast.unparse(call.func.value) == 'samples']
        self.assertEqual(1, len(appends), 'each sample is appended to samples')


class FarTimingPin(partof.Reporting):
    """The far-from-boundary pin (P8-76): least of REPEATS samples held to 0.25 s, words checked on every call."""

    def setUp(self):
        self.tree = ast.parse(SOURCE.read_text(encoding='utf-8'))
        self.test = timed_test(self.tree, FAR)

    def repeat_loops(self):
        return [node for node in ast.walk(self.test) if isinstance(node, ast.For) and ast.unparse(node.iter) == 'range(REPEATS)'
                and isinstance(node.target, ast.Name) and node.target.id == '_']

    def test_each_case_is_timed_repeats_times(self):
        loops = self.repeat_loops()
        self.assertEqual(1, len(loops), 'one `for _ in range(REPEATS)` loop')
        self.assertEqual(2, len(calls(loops[0], 'perf_counter')), 'the start and the end of each call are read in the loop')
        self.assertEqual(1, len(calls(loops[0], '_plain_number')), 'the call itself is in the loop')
        self.assertEqual(1, len(calls(loops[0], 'assertEqual')), 'the words are checked on every call')
        self.assertEqual(2, len(calls(self.test, 'perf_counter')), 'no call is timed outside the loop')
        self.assertEqual(1, len(calls(self.test, '_plain_number')), 'no call is made outside the loop')

    def test_the_least_sample_is_held_to_a_quarter_second_and_every_sample_is_reported(self):
        lesses = calls(self.test, 'assertLess')
        self.assertEqual(1, len(lesses), 'one assertLess')
        pin = lesses[0]
        self.assertGreaterEqual(len(pin.args), 2)
        bound = pin.args[1]
        self.assertIsInstance(bound, ast.Constant, 'the bound is a literal')
        self.assertEqual('0.25', ast.unparse(bound), 'the 0.25 s bound is unchanged')
        held = ast.unparse(pin.args[0])
        if held != 'min(samples)':  # or a name bound to min(samples)
            named = [node for node in ast.walk(self.test) if isinstance(node, ast.Assign) and ast.unparse(node.value) == 'min(samples)'
                     and [ast.unparse(target) for target in node.targets] == [held]]
            self.assertEqual(1, len(named), f'{held} is min(samples)')
        self.assertFalse(any(pin is call for loop in self.repeat_loops() for call in calls(loop, 'assertLess')),
                         'the bound is held after the repeats, not on each call')
        message = pin.args[2] if len(pin.args) > 2 else next((k.value for k in pin.keywords if k.arg == 'msg'), None)
        self.assertIsNotNone(message, 'the pin has a failure message')
        self.assertIn('samples', {node.id for node in ast.walk(message) if isinstance(node, ast.Name)}, 'it reports every sample')
        appends = [call for call in calls(self.test, 'append') if ast.unparse(call.func.value) == 'samples']
        self.assertEqual(1, len(appends), 'each sample is appended to samples')
        self.assertTrue(all(any(append is call for call in calls(loop, 'append')) for loop in self.repeat_loops() for append in appends),
                        'samples are appended in the repeat loop')


if __name__ == '__main__':
    unittest.main()
