"""The exact-path timing pin of IDS unit follow-ups 16 (P8-75), read from its source with ast.

Shared CI runners (the macOS arm64 ifc-portable job above all) now and then stall one timed call: one call took 2.07 s and
another 2.43 s against the 2 s bound there (relay495, run 52839288294). A stall only adds time, so each exact-path case is
timed REPEATS (at least 3) times with time.perf_counter and the least of those samples is held to BOUND, which is unchanged:
2.0 s on macOS, 1.0 s elsewhere. The failure message gives every sample."""
import ast
import pathlib
import unittest

import test_ids_partof as partof

HERE = pathlib.Path(__file__).resolve().parent
SOURCE = HERE / 'test_ids_unit_followups16.py'
TEST = 'test_an_integer_on_the_exact_path_is_worded_under_a_second'


def module_constants(tree):
    return {target.id: node.value for node in tree.body if isinstance(node, ast.Assign)
            for target in node.targets if isinstance(target, ast.Name)}


def timed_test(tree):
    return next(node for node in ast.walk(tree) if isinstance(node, ast.FunctionDef) and node.name == TEST)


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


if __name__ == '__main__':
    unittest.main()
