# Status (2026-12-10T20:34:35Z, relay417)
- LOCK FREE (relay417 released). main = 11d3b20a (CI 48629158071 9/9 green on relay417-integration).
- Relay417 merged P9-15 (duplicate a view; compiled, rules unit-tested, never run in Revit), P8-15 (IFC openings past the wall edge and Reference-only openings; integration-tested (ifc), own fixtures only) and P10-129 (IDS own units, USERDEFINED, nested properties, data types; integration-tested (ifc), not checked against the official text). Board 775/800 (96.9 %; five new rows loaded).
- Phases (board rows): P1 ~97 % (84/87) · P2 ~98 % (82/84) · P3 ~98 % (91/93) · P4 ~99 % (77/78) · P5 ~98 % (78/80) · P6 ~98 % (93/95) · P7 ~98 % (93/95) · P8 ~88 % (14/16, 🔒 Blender) · P9 ~78 % (14/18) · P10 ~98 % (127/130). Rows are not coverage: 47 of 111 Revit functions in the parity census are still unsupported.
- Owner: one -Catalogue run (now 154 steps, covers floors, ceilings, room separators, shafts, PDF, elevations and duplicated views); decide on the 15 test-of-test follow-ups (OWNER-TODO relay412); ADR0010/ADR0011; N21 run 3.
- Next: one of P9-16/P9-17/P9-18, P8-16, P10-130.
