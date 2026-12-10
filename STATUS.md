# Status (2026-12-10T05:00:27Z, relay414)
- LOCK FREE (relay414 released). main = 64647357 (CI 48473101649 9/9 green first attempt).
- Relay414 merged P9-11 (room separators and shafts in Revit; compiled, rules unit-tested, never run in Revit), P8-12 (IFC walls extruded through their thickness; integration-tested (ifc), own fixtures only) and P10-126 (IDS bounds, text lengths, material facet; integration-tested (ifc), not checked against the official IDS text). Board 766/788 (97.2 %).
- Phases (board rows): P1 ~97 % (84/87) · P2 ~98 % (82/84) · P3 ~98 % (91/93) · P4 ~99 % (77/78) · P5 ~98 % (78/80) · P6 ~98 % (93/95) · P7 ~98 % (93/95) · P8 ~92 % (11/12, 🔒 Blender) · P9 ~85 % (11/13) · P10 ~98 % (124/127). Rows are not coverage: 49 of 110 Revit functions in the parity census are still unsupported.
- Owner: one -Catalogue run (now covers floors, ceilings, room separators and shafts); decide on the 15 test-of-test follow-ups (OWNER-TODO relay412); ADR0010/ADR0011; N21 run 3.
- Next: P9-12, P10-127, then a new phase 8 batch.
