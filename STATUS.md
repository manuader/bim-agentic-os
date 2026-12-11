# Status (2026-12-11T07:46:56Z, relay420)
- LOCK FREE (relay420 released). main = da5c0797 (CI 48734523287 9/9 green on relay420-integration).
- Relay420 merged P9-18 (drafting views and callouts; compiled, rules unit-tested, never run in Revit), P6-97 (DXF ELLIPSE and elliptical arcs; unit-tested, checked against ezdxf 1.4.2) and P10-131 (IDS plain-number attributes converted by schema measure type, map lengths by MapUnit; integration-tested (ifc)). Board 784/810 (96.8 %; new P6-98, P9-19, P9-20, P9-21, P10-132).
- Phases (board rows): P1 ~97 % (84/87) · P2 ~98 % (82/84) · P3 ~98 % (91/93) · P4 ~99 % (77/78) · P5 ~98 % (78/80) · P6 ~97 % (95/98) · P7 ~98 % (93/95) · P8 ~89 % (16/18, 🔒 Blender) · P9 ~81 % (17/21) · P10 ~98 % (129/132). Rows are not coverage: about 45 of 114 Revit functions in the parity census are still unsupported.
- Owner: one -Catalogue run (now 182 steps, adds group llamadas); decide on the 15 test-of-test follow-ups (OWNER-TODO relay412); ADR0010/ADR0011; N21 run 3.
- Next: P9-19, P8-18, P6-98, P10-132.
