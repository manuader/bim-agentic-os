"""Checks shared by the spline join tests (P8-24 to P8-27); not a test module (discovery reads only test_*.py).

- `refused(self, cases, cause)`: a test method; each outline of `cases` (name -> outline), placed at s 2, h 1 beside a
  wall in IFC4 in m and in mm, leaves its window OUTSIDE with its extent not known for `cause`. The test class needs
  the `model`, `beside`, `read`, `details` and `assertOutcomes` of `SplineTrims`.
- `watching()`: (what was seen, a patch of math.atan2) that notes every direction taken towards a vertex on the one it is
  read from (atan2(0, 0)); the read is done within the patch and `seen` checked empty after it.
"""
import math
from unittest import mock

from test_import_arched_openings import across
from test_import_clipped_openings import OUTSIDE


def refused(self, cases, cause):
    for scale in (1, 1000):
        m = self.model('IFC4', scale)
        made = {name: self.beside(m, [across(m, m.polygon(outline(m)), 2, 1)]) for name, outline in cases.items()}
        report, outcome = self.read(m)
        self.assertOutcomes(dict.fromkeys(made, OUTSIDE), {name: outcome(window) for name, window in made.items()})
        for name, window in made.items():
            detail = self.details(report)[window.GlobalId]
            extent = detail.partition('its extent is not known')
            self.assertTrue(extent[1] and cause in extent[2], (scale, name, detail))


def watching():
    """math.atan2 watched for a direction taken towards a vertex on the one it is read from."""
    seen, real = [], math.atan2

    def watched(y, x):
        if y == 0 and x == 0:
            seen.append((y, x))
        return real(y, x)

    return seen, mock.patch.object(math, 'atan2', watched)
