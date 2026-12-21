"""Checks shared by the spline join tests (P8-24 to P8-28); not a test module (discovery reads only test_*.py).

- `refused(self, cases, cause)`: a test method; each outline of `cases` (name -> outline), placed at s 2, h 1 beside a
  wall in IFC4 in m and in mm, leaves its window OUTSIDE with its extent not known for `cause`; every window that
  does not is told with its outcome and full detail. The test class needs the `model`, `beside`, `read` and `details`
  of `SplineTrims`.
- `watching()`: (what was seen, a patch of math.atan2) that notes every direction taken towards a vertex on the one it is
  read from (atan2(0, 0)); the read is done within the patch and `seen` checked empty after it.
- `ARCH`, `FAR`, `STUBS`: the outline of P8-26 whose first piece is a stub back onto its last end.
"""
import math
from unittest import mock

from test_import_arched_openings import across
from test_import_clipped_openings import OUTSIDE

ARCH = ([(0, 0), (5, 2), (10, 0)], 2, [3, 3], [0, 1], None)  # a quadratic spline from (0, 0) to (10, 0)
FAR = (10.02, -0.02)  # where the last line starts: 28 mm off the end of the spline, past 0.25 % of the size
STUBS = [(0.01, -0.01), (0.02, 0.0), (-0.01, 0.01)]  # where the first line, a stub onto (0, 0), starts


def refused(self, cases, cause):
    for scale in (1, 1000):
        m = self.model('IFC4', scale)
        made = {name: self.beside(m, [across(m, m.polygon(outline(m)), 2, 1)]) for name, outline in cases.items()}
        report, outcome = self.read(m)
        details, wrong = self.details(report), []
        for name, window in made.items():
            got, detail = outcome(window), details.get(window.GlobalId, 'none')
            extent = detail.partition('its extent is not known')
            if got != OUTSIDE or not (extent[1] and cause in extent[2]):
                wrong.append(f'{name}: not refused for {cause!r}; outcome: {got}; detail: {detail}')
        if wrong:
            self.fail(f'IFC4, {scale} units to a metre:\n' + '\n'.join(wrong))


def watching():
    """math.atan2 watched for a direction taken towards a vertex on the one it is read from. Must not be nested: math.atan2
    is one global and is taken as it is at the call, so an inner watch would wrap the outer one and note in both."""
    seen, real = [], math.atan2

    def watched(y, x):
        if y == 0 and x == 0:
            seen.append((y, x))
        return real(y, x)

    return seen, mock.patch.object(math, 'atan2', watched)
