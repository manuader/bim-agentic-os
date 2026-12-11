# Status (2026-12-11T04:19:20Z, relay419)
- LOCK FREE (relay419 released). main = 75a56752 (CI 48708062357 9/9 green on relay419-integration).
- Relay419 merged P9-17 (architectural columns; compiled, rules unit-tested, never run in Revit), P8-17 (IFC arches written as trimmed circles bounded by their arc; integration-tested (ifc), own fixtures only) and P10-130 (IDS attribute facets on property and quantity values converted by unit or refused; integration-tested (ifc)). Board 781/805 (97.0 %; new P8-18, P10-131).
- Phases (board rows): P1 ~97 % (84/87) · P2 ~98 % (82/84) · P3 ~98 % (91/93) · P4 ~99 % (77/78) · P5 ~98 % (78/80) · P6 ~97 % (94/97) · P7 ~98 % (93/95) · P8 ~89 % (16/18, 🔒 Blender) · P9 ~89 % (16/18) · P10 ~98 % (128/131). Rows are not coverage: about 46 of 112 Revit functions in the parity census are still unsupported.
- Owner: one -Catalogue run (now 174 steps, adds group columnas); decide on the 15 test-of-test follow-ups (OWNER-TODO relay412); ADR0010/ADR0011; N21 run 3.
- Next: P9-18, P8-18, P6-97, P10-131.
