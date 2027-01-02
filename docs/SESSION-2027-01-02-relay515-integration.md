# Session 2027-01-02 relay515 — integration of relay513/514 branches

Cloud scheduled relay (session_014pxpsQ7NhW8BQxn7pa1oES). Lock found TAKEN by relay514 with heartbeat 2027-01-02T00:53:48Z (~2 h stale) and taken over at 02:5xZ. Relay513 and relay514 had each started three workers and then ended (about 2 h in) before review, integration or lock release, so this relay started no new workers and only integrated.

## Integrated (all ✅ unit-tested, heads green 10/10, each with a red run)
- P2-93 relay513-P2-93 573e14a8 (red 53216901667, green 53219157498)
- P4-88 relay513-P4-88 a51820cb (red 53216597194, green 53218856984)
- P3-102 relay513-P3-102 dae18672 (red 53220987058, green 53221127078; 1 failed attempt recorded in ATTEMPTS)
- P5-89 relay514-P5-89 a614fae7 (red 53231071452, green 53233166907)
- P6-123 relay514-P6-123 b55d07eb (red 53230325116, green 53233601875)
- P8-81 relay514-P8-81 f1f92a81 (red 53226093333, green 53228483953; product change runtimes/ifc/ifc_import.py)

Six --no-ff merges on relay515-integration, no conflicts (tests/mcp/Program.cs auto-merged; each stdio test registered right before the in-process pins it mirrors). Worker details for the relay513 rows: SESSION-2027-01-01-relay513-P2-93-P3-102-P4-88.md (from branch relay513-notes).

## Independent review (read-only, round 1): all six APPROVED, 0 blockers
Nits (not fixed, candidates for the next rows):
- P3-102: test comment says store files compared by names, bytes and mtimes; committed runs drop mtimes (only refused runs compare them); `Keyless(lastAfter)` rebuilt per check.
- P6-123: expected angle computed with the product's own formula (consistency, not an independent value).
- P8-81: docs/ifc.md gives the chord crossing (0.941124, 0.235281); exact crossing (16/17, 4/17); could say "approximately". Python tests not run by the reviewer (no ifcopenshell locally); CI ifc/ifc-portable green.

## Lesson
Relays that run workers in the foreground for ~2 h die without releasing. Keep a heartbeat push ≤ 30 min and integrate as soon as workers are green; when time is short, integrate existing green branches before starting new ones.
