# Status (2026-12-10T00:17:54Z, relay412)
- LOCK FREE (relay412 released). main = 193cae1b (CI 48434480265 9/9 green first attempt).
- Relay412 merged P9-10 (floor height offset and slope, ceilings; compiled + unit-tested rules, never run in Revit) and P8-10 (IFC doors/windows with horizontally extruded openings; integration-tested (ifc), own fixtures only). Board 761/784 (97.1 %).
- Phases (board rows): P1 ~97 % (84/87) · P2 ~98 % (82/84) · P3 ~98 % (91/93) · P4 ~99 % (77/78) · P5 ~98 % (78/80) · P6 ~98 % (93/95) · P7 ~98 % (93/95) · P8 90 % (9/10, 🔒 Blender) · P9 ~69 % (9/13) · P10 ~98 % (123/125). Rows are not coverage: 50 of 109 Revit functions in the parity census are still unsupported.
- Owner: decide whether to drop the 15 test-of-test follow-ups (OWNER-TODO relay412); ADR0010/ADR0011, one -Catalogue run, N21 run 3 (unchanged).
- Next: P9-13, then P9-11, P9-12; next phase 8 batch.
