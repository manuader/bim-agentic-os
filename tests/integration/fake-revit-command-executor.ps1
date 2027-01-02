# Test double for the C03 add-in executor, used only by test-catalogue-session.ps1 (in process) and
# fake-revit-command-pipe.ps1 (behind a real named pipe). It answers catalogue envelopes (v1 and every command the P1-06
# one-run owner sequence sends: v2, views, query.snapshot, query.elements/inspect, structure, documentation,
# element.set_parameter/delete) with the response shape of RevitCommandResponse.ToJson and the readback member names
# of the add-in executor, keeps receipts by operation_id (replay on the same request text, conflict on a different
# one; dry runs store none), keeps a small element table so references, dependents, snapshots and the journal.read
# wire answer (Invoke-FakeRevitWire) are consistent, and records every operation_id it receives. Faults (hashtable):
# ReplayNotFlagged, ReplayNewElement, WrongRadius (v1); FailCommands = @(names) answer transaction_failed;
# RoofSlopeOff reports a different roof slope; SnapshotUnstable makes every snapshot differ; SingleLevel leaves the
# model with one level; NoStructuralTypes = @(categories) lists none of those structural types; P1-11:
# DirectShapeBoxOff widens every DirectShape box by 5 mm, RoofExtrusionMirrored extrudes roofs to the plane's right,
# RotateWrongWay turns clockwise, SaveCopyHashOff reports a wrong copy sha256, SaveCopyFailsAfterSave re-points the
# document to the copy and then answers transaction_failed; P1-14: SaveAsHashOff reports a wrong sha256 for the new
# file, SaveAsFailsAfterSave re-points the document to the new file and then answers transaction_failed,
# P9-13: FloorOffsetIgnored and CeilingOffsetIgnored read a requested height offset back as 0, FloorSlopeUnit =
# 'degrees' | 'radians' slopes the floor as if Revit took the rise/run number in that unit, CeilingReferenceOff lists
# ceiling types without their family in the reference, NoCeilingTypes lists none;
# P9-11: SeparatorsNotBounding leaves a room inside a separator loop unbounded (23 m2, as any other room),
# SeparatorLineLost reports one line less than requested, ShaftOffsetsIgnored reads both shaft offsets back as 0,
# ShaftCutsNothing leaves the floors inside a shaft whole;
# P9-12: view.export_pdf writes a small text PDF (one page per view) into a new <bim>/exports/<utc> folder next to the
# document's native-runs; PdfPageLost drops its last page, PdfPagesUnknown reports no page count, PdfHashOff a wrong
# sha256, PdfModelChanged a changed model, PdfElsewhere writes next to the document, PdfViewsSwapped lists views reversed,
# PdfReportsUnsaved always reports unsaved changes before the export, PdfDirtiesDocument leaves unsaved changes: refused as
# the add-in does, so only when there were none before (writes set them, save_copy and save_as clear them);
# P9-14: view.create_elevation; NoElevationTypes lists no elevation view type, ElevationSideMismatch refuses a side that
# looks another way as the add-in does, ElevationSidesSwapped reads north and south back swapped, ElevationMarkerFixed
# reads every marker at (100000,1500), ElevationScaleIgnored every scale as 100, ElevationNamesIgnored keeps Revit's names,
# ElevationTypeOff another type;
# P9-15: view.duplicate copies the source's dimensions and tags with_detailing only; DuplicateAnnotationsLost never copies
# them, DuplicateAnnotationsKept always, DuplicateNotDependent reports no primary view, DuplicateAlwaysDependent the source
# as primary view, DuplicateNamesIgnored keeps Revit's names, DuplicateAlwaysPlan reads every view as a floor plan,
# DuplicateModeUnchecked lets a 3D view have a dependent;
# P9-16: text_note.create, detail_line.create and filled_region.create in a plan ([x, y]) or a section ([x, y, z] moved
# onto its plane); the text read back has its lines separated by `r, as Revit keeps them; DetailTextNewline keeps `n,
# DetailBreakLost joins the lines of a text, DetailViewFixed reads every item in the plan of documentacion,
# DetailPointNotProjected leaves section points where they were asked, DetailLineLost reports one line less,
# DetailRegionMoved moves a region 5 mm, DetailTypeIgnored takes the default type whatever is asked, DetailViewUnchecked
# draws in a 3D view, DetailPointUnchecked takes [x, y] in a section;
# P9-17: family_instance.place (architectural columns with category column read back their top level and offset) and
# column_category_mismatch for a structural column type asked as an architectural one and the reverse; ColumnRotationIgnored
# reads every rotation as 0, ColumnOffsetsIgnored both offsets as 0, ColumnTopIgnored the base level as top level,
# ColumnCategoryOff the structural column category, ColumnCategoryUnchecked places a column of the other category,
# NoColumnTypes lists no architectural column type;
# P9-18: view.create_drafting and view.create_callout (a plan's crop as asked; a section's corners moved onto its line, the
# section's own type or a listed Detail type); DraftingScaleIgnored reads every drafting scale as 100, CalloutCropOff moves
# every crop 10 mm, CalloutNotProjected leaves section corners where they were asked, CalloutParentOff reads another parent
# name, CalloutDetailAsSection reports a detail callout as a section, CalloutParentUnchecked makes a callout of a 3D view,
# NoDetailTypes lists no Detail view family type;
# P9-19: query.family_symbols slab_edge (two slab edge types) and slab_edge.create (an edge by its index in the floor's
# outline or by its two plan ends either way, read back on the floor's top at its level, as the floor runs; each edge
# carries index_note, P9-37: null beside an index, else why it has none);
# SlabEdgeIndexShifted takes index i as edge i + 1, SlabEdgeOffsetIgnored reads both profile offsets as 0,
# SlabEdgeHostOff reads no host floor, SlabEdgeTypeOff reads the other slab edge type, SlabEdgeUnchecked makes a slab
# edge along any line on any element, NoSlabEdgeTypes lists no slab edge type;
# P9-21: element.array (linear or radial copies of walls member by member, grouped or not; a grouped array puts its
# sources and copies in groups of their own, so a later array of a source is element_in_group; a hosted element without its
# host in a radial or grouped array is element_not_arrayable); ArrayLinearOff puts linear copy k at k + 1 steps,
# ArrayRadialWrongWay turns radial copies clockwise, ArrayGroupMissing reads no array element, ArrayUnchecked arrays a
# hosted element without its host;
# P9-20: query.family_symbols railing (two railing types) and railing.create (lines and centre arcs read back as asked, a
# floor type refused as type_not_railing, a host that is not a floor as host_not_floor); RailingPathOff moves every path
# point 1 mm east, RailingOffsetIgnored reads the base offset as 0, RailingTypeOff reads the other railing type,
# RailingHostOff reads no host, RailingUnchecked makes a railing of any type on any host, NoRailingTypes lists no railing type,
# RailingHostUnrequested reads a host on a railing asked without one, RailingOffsetReadOnly keeps a hosted railing's base
# offset read-only at 0 (a different offset sent is transaction_failed, none sent or 0 passes);
# P9-24: railing.create reads Revit's Flipped as asked and the path not reversed, refuses a host floor on another level
# (host_level_mismatch); railing.create_on_host places two railings on a stair or ramp (host_not_stair_or_ramp
# otherwise) and lists the railings the host already had; RailingFlipIgnored reads every railing unflipped,
# RailingOnHostOff reads the placed railings without a host, RailingTypeOff and RailingUnchecked apply to both commands;
# P9-24 review: a stair or ramp that already has railings is refused host_has_railings (RailingUnchecked places them
# anyway), RailingOnHostOverlap lists a placed railing among the existing ones, RailingPathReversed gives every path back
# reversed with Flipped toggled (side kept) and RailingPathReversedUnflipped without (side lost), both answering
# path_reversed false;
# P9-30: railing.create_on_host reads back the position asked (treads when omitted) on every railing, verified, names it
# as position_requested and returns one top rail per railing hosted by it; RailingPositionIgnored places every railing on
# the treads whatever was asked (still claiming it verified), RailingRailHostOff reads every rail hosted by the stair;
# P9-33: RailingPositionUnread gives no placement position to read (position null, unverified, with Revit's note) and
# RailingRailHostUnread no host railing for any rail (host_railing_unique_id null, host_verified false), as Revit may;
# P9-80: wall_opening.create (a rectangular opening in a straight wall of the element table, its box read back as asked, in
# the wall's frame; a non-wall or curtain host is host_not_wall, an arc wall host_wall_curved, a box past the wall's length
# or above its height opening_outside_wall); WallOpeningShifted reads every box 5 mm further along the wall,
# WallOpeningTopIgnored reads every top at the wall's height, WallOpeningHostOff reads no host, WallOpeningUnchecked cuts
# any box in any element;
# P9-81: wall.attach (a wall of the element table attached at its top or base to a roof or a floor, the target added to
# the wall's attachments at that end and read back; a non-wall is attach_not_wall, a target that is neither a roof nor a
# floor target_not_roof_or_floor); WallAttachTargetOff reads no attachment, WallAttachWrongEnd reads the other end,
# WallAttachApiMissing answers attach_api_unavailable (a Revit before 2025.3), WallAttachUnchecked attaches anything;
# P9-82: foundation.create_slab (a slab of the one fake foundation slab type, Foundation Slab 300mm, the first by name
# when no type is asked; an ordinary floor type of query.floor_types is type_not_foundation_slab, any other reference
# reference_not_found); FoundationSlabNotFoundation reads the slab's type as no foundation slab type,
# FoundationSlabOffsetIgnored reads every height offset as 0, FoundationSlabUnchecked takes an ordinary floor type,
# NoFoundationSlabTypes has none (foundation_slab_type_missing);
# SaveAsWrittenElsewhere re-points it and answers the post-save "written elsewhere ... do not continue" failure; with BehindCli a client-side case answers fake_client_side_leak. It also answers direct_shape.create,
# roof.create_extrusion, element.move/copy/rotate/mirror and document.save_copy (which writes a small file at the
# target, re-points the state's DocumentPath to it and keeps no receipt), document.save_as (the same: a new file at the
# target, the open document re-pointed to it, the previous path in the readback, no receipt, so a repeat is refused
# target_exists), and emulates, in process only, the client-side refusals the real CLI gives those commands before
# the pipe (save_as: RevitSaveAsGuard.Check in its order against .bim/native-runs and the entries of
# .bim/revit-enabled-roots.txt; the Windows drive-path syntax rule is left to the real CLI). With DocumentPath set on the state, an
# envelope or journal.read for another path answers document_conflict. P2-18, test-only: New-FakeRevitState -ExternalEdits
# (operation ids; fake-revit-command-pipe.ps1 -ExternalEdits "id1,id2") makes those element.move / wall.create /
# element.delete requests external edits, as if made in Revit by the user: they still apply and answer as before, but are
# recorded as journal entries (origin external, not counted in skipped_add_in) and journal.read then answers like
# JournalRecorder.Read (RevitJournalQuery.RawRead): entries after after_sequence (default the baseline sequence), peek,
# max_entries paging, current_sequence, baseline_sequence; options are read as MirrorJournalReadOptions.Parse reads them
# (exact-case names, an object or null, no duplicates, the same journal_options_invalid codes). Fidelity is semantic:
# replies parse to the production members and values, not the same escaping bytes (ConvertTo-Json, not Utf8JsonWriter).
# P2-20: with ExternalEdits the baseline is the last non-peek read's snapshot and report.diff is
# MirrorSnapshotDiffer.Compare(baseline or none, current snapshot), member for member (Get-FakeSnapshotDiff).
# P2-22: with ExternalEdits there is one baseline (snapshot and sequence) per (document UniqueId, path), both compared
# ignoring case, as in MirrorJournalTracker, and entries are those of that document and path; without it the legacy
# baseline stays one per fake state. An -ExternalEdits list with no ids is off. Without it every reply is the pre-P2-18
# one (diff included), byte for byte.
# P2-23: with ExternalEdits the fake counts recorder failures like MirrorJournal.RecordFailure; the test-only lever
# Add-FakeRecorderFailure injects them (a state without ExternalEdits refuses it). journal.read then reports failures (the
# running total), failures_since_baseline (the total minus the count stored with that (UniqueId, path) baseline, or the
# total when there is none) and journal_complete (false while that difference is above zero), as MirrorJournalTracker
# does; a non-peek read stores the count with its baseline. With no failure injected every reply is unchanged.
# P2-25: with ExternalEdits the fake journal keeps at most JournalCapacity entries (MirrorJournal.DefaultCapacity, 1024,
# unless the test-only lever Set-FakeJournalCapacity sets a smaller one before the first entry, as the Core capacity is
# fixed when the journal is made): past it the oldest entries over every document are dropped (the newest is always kept)
# and counted, journal.read reports that count as dropped and journal_complete is false also when the oldest retained
# sequence (the last sequence + 1 when none is held) is above after_sequence + 1, as MirrorJournalTracker.Report does.
# The Core id budget (200000 ids) is not modelled: fake entries hold one or two ids. Below the capacity every reply is
# unchanged.
# It proves nothing about Revit.
Set-StrictMode -Version Latest

$script:FakeBuiltInCategories = @{ wall = 'OST_Walls'; door = 'OST_Doors'; window = 'OST_Windows'; floor = 'OST_Floors'; room = 'OST_Rooms'; roof = 'OST_Roofs'; stair = 'OST_Stairs'; grid = 'OST_Grids'; level = 'OST_Levels' }
$script:FakeCategoryNames = @{ wall = 'Walls'; door = 'Doors'; window = 'Windows'; floor = 'Floors'; room = 'Rooms'; roof = 'Roofs'; stair = 'Stairs'; grid = 'Grids' }

function New-FakeRevitState([string]$DocumentUid, [hashtable]$Faults = @{}, [string[]]$ExternalEdits = $null) {
    # Trimmed, blanks dropped; no id left means the option is off (as if absent).
    $external = $null
    $ids = [string[]]@(@($ExternalEdits) | ForEach-Object { ([string]$_).Trim() } | Where-Object { $_ })
    if ($ids.Count -gt 0) { $external = [Collections.Generic.HashSet[string]]::new($ids, [StringComparer]::Ordinal) }
    @{ DocumentUid = $DocumentUid; Receipts = @{}; Received = [Collections.Generic.List[string]]::new(); Next = 0; Faults = $Faults; Episode = '0f1e2d3c-4b5a-6978-8796-a5b4c3d2e1f0'
        Modified = $false; Elements = [ordered]@{}; Cache = @{}; Placed = @{}; ElementNumber = 100000; SkippedAddIn = 0; JournalBaseline = $null; Snapshots = 0; DocumentPath = $null
        Copies = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
        ExternalEdits = $external; Journal = [Collections.Generic.List[object]]::new(); JournalSequence = 0; JournalFailures = [long]0
        JournalCapacity = 1024; JournalDropped = [long]0
        JournalBaselines = [Collections.Generic.Dictionary[string, object]]::new([StringComparer]::OrdinalIgnoreCase) }
}

# P2-22: the ExternalEdits baseline of one document ({ Snapshot; Sequence }) or $null; keyed by UniqueId, then path, each
# ignoring case (MirrorJournalTracker's DocumentKeyComparer).
function Get-FakeJournalBaseline($State, [string]$DocumentUid, [string]$DocumentPath) {
    $paths = $null
    if (!$State.JournalBaselines.TryGetValue($DocumentUid, [ref]$paths)) { return $null }
    $baseline = $null
    if (!$paths.TryGetValue($DocumentPath, [ref]$baseline)) { return $null }
    return $baseline
}

function Set-FakeJournalBaseline($State, [string]$DocumentUid, [string]$DocumentPath, $Snapshot, [long]$Sequence, [long]$Failures = 0) {
    $paths = $null
    if (!$State.JournalBaselines.TryGetValue($DocumentUid, [ref]$paths)) {
        $paths = [Collections.Generic.Dictionary[string, object]]::new([StringComparer]::OrdinalIgnoreCase)
        $State.JournalBaselines[$DocumentUid] = $paths
    }
    $paths[$DocumentPath] = @{ Snapshot = $Snapshot; Sequence = $Sequence; Failures = $Failures }
}

# P2-23, test-only lever: $Count recorder failures (MirrorJournal.RecordFailure, e.g. an element the recorder could not
# read). Only an ExternalEdits state models the recorder; any other state refuses, so its replies never change.
function Add-FakeRecorderFailure($State, [int]$Count = 1) {
    if ($null -eq $State.ExternalEdits) { throw 'Add-FakeRecorderFailure needs a state made with -ExternalEdits' }
    if ($Count -lt 1) { throw 'Add-FakeRecorderFailure needs a count of 1 or more' }
    $State.JournalFailures = [long]$State.JournalFailures + $Count
}

# P2-25, test-only lever: the journal's retained-entry capacity (MirrorJournal capacity; journal_capacity_invalid below
# 1). Only an ExternalEdits state keeps entries, and only before its first entry, as the Core capacity is fixed when the
# journal is made.
function Set-FakeJournalCapacity($State, [int]$Capacity) {
    if ($null -eq $State.ExternalEdits) { throw 'Set-FakeJournalCapacity needs a state made with -ExternalEdits' }
    if ($Capacity -lt 1) { throw 'journal_capacity_invalid' }
    if ([long]$State.JournalSequence -gt 0) { throw 'Set-FakeJournalCapacity needs a journal with no entry yet' }
    $State.JournalCapacity = $Capacity
}

# P2-18: the Revit transaction name a user edit of that kind commits under (what DocumentChanged reports).
$script:FakeExternalTransactions = @{ 'element.move' = 'Move'; 'wall.create' = 'Wall'; 'element.delete' = 'Delete' }

# Distinct ordinal-sorted strings, as MirrorJournal.Record keeps an entry's UniqueId lists.
function Get-FakeOrdinalSet($Values) {
    $set = [Collections.Generic.SortedSet[string]]::new([StringComparer]::Ordinal)
    foreach ($value in @($Values)) { if (![string]::IsNullOrWhiteSpace([string]$value)) { $null = $set.Add([string]$value) } }
    return , ([string[]]@($set))
}

# One external journal entry (MirrorJournalEntry.Write member order), sequence and clock deterministic: the n-th entry is
# recorded at 2026-01-01T00:00:00Z plus n seconds. Deleted elements carry the element id Revit's UniqueId convention puts
# in the hex suffix (MirrorDrift.NativeElementId), as the recorder can no longer resolve their UniqueIds.
function Add-FakeJournalEntry($State, [string]$DocumentPath, [string]$Transaction, $Added, $Modified, $Deleted) {
    $State.JournalSequence++
    $sequence = [long]$State.JournalSequence
    $added = Get-FakeOrdinalSet $Added
    $modified = Get-FakeOrdinalSet $Modified
    $ids = [Collections.Generic.SortedSet[long]]::new()
    foreach ($uid in @($Deleted)) { if ($null -ne $uid) { $text = [string]$uid; $null = $ids.Add([Convert]::ToInt64($text.Substring($text.LastIndexOf('-') + 1), 16)) } }
    $deletedIds = [long[]]@($ids)
    $at = [DateTime]::new(2026, 1, 1, 0, 0, 0, [DateTimeKind]::Utc).AddSeconds($sequence).ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", [Globalization.CultureInfo]::InvariantCulture)
    $State.Journal.Add([ordered]@{ sequence = $sequence; recorded_at = $at; document_unique_id = $State.DocumentUid; document_path = $DocumentPath; operation = 'TransactionCommitted'; origin = 'external'
        transaction_names = @($Transaction); added = $added; modified = $modified; deleted_element_ids = $deletedIds
        added_total = [int]$added.Count; modified_total = [int]$modified.Count; deleted_total = [int]$deletedIds.Count; truncated = $false })
    # P2-25: MirrorJournal.Record's bound: past the capacity the oldest entries (any document) are dropped and counted.
    while ($State.Journal.Count -gt 1 -and $State.Journal.Count -gt [int]$State.JournalCapacity) {
        $State.Journal.RemoveAt(0)
        $State.JournalDropped = [long]$State.JournalDropped + 1
    }
}

function New-FakeUniqueId($State) { $State.Next++; '{0}-{1:x8}' -f $State.Episode, (4096 + $State.Next) }

# Non-ASCII text is escaped, as the add-in's Utf8JsonWriter does: the reply crosses the CLI's stdout, which on Windows is
# not UTF-8.
function ConvertTo-FakeResponseJson($Response) { $Response | ConvertTo-Json -Depth 20 -Compress -EscapeHandling EscapeNonAscii }

function New-FakeFailure([string]$Code, [string]$Field, [string]$Detail) {
    [ordered]@{ status = 'failed'; code = $Code; field = $Field; detail = $Detail; created = @(); modified = @(); deleted = @(); readback = $null; receipt = $null; warnings = @() }
}

function Get-FakeSha256([string]$Text) {
    [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData([Text.UTF8Encoding]::new($false).GetBytes($Text))).ToLowerInvariant()
}

# Optional member of a parsed request object; writes nothing when absent (arrays come out as their items).
function Get-FakeArg($Arguments, [string]$Name) {
    if ($null -ne $Arguments -and $null -ne $Arguments.PSObject.Properties[$Name]) { $Arguments.PSObject.Properties[$Name].Value }
}

# A list made once per state (stable UniqueIds across repeated queries).
function Get-FakeCached($State, [string]$Key, [scriptblock]$Create) {
    if (!$State.Cache.ContainsKey($Key)) { $State.Cache[$Key] = @(& $Create) }
    return , $State.Cache[$Key]
}

function Get-FakeLevels($State) {
    return , (Get-FakeCached $State 'levels' {
        [ordered]@{ name = 'Level 1'; unique_id = (New-FakeUniqueId $State); elevation_mm = 0; project_elevation_mm = 0 }
        if (!$State.Faults.ContainsKey('SingleLevel')) { [ordered]@{ name = 'Level 2'; unique_id = (New-FakeUniqueId $State); elevation_mm = 4000; project_elevation_mm = 4000 } } })
}

function Get-FakeLevelRef($State, $LevelUid) {
    if ($null -eq $LevelUid) { return $null }
    foreach ($level in (Get-FakeLevels $State)) { if ($level.unique_id -eq $LevelUid) { return [ordered]@{ name = $level.name; unique_id = $level.unique_id } } }
    return [ordered]@{ name = $null; unique_id = [string]$LevelUid }
}

function Add-FakeElement($State, [string]$UniqueId, [string]$Category, [hashtable]$Facts) {
    $State.ElementNumber++
    $Facts['Id'] = $State.ElementNumber
    $Facts['UniqueId'] = $UniqueId
    $Facts['Category'] = $Category
    $State.Elements[$UniqueId] = $Facts
}

function Get-FakeGuid([string]$UniqueId) {
    $hash = [Security.Cryptography.SHA256]::HashData([Text.UTF8Encoding]::new($false).GetBytes($UniqueId))
    return ([guid]::new([byte[]]$hash[0..15])).ToString('D')
}

function Get-FakeArea($Points) {
    $list = @($Points)
    $twice = 0.0
    for ($i = 0; $i -lt $list.Count; $i++) {
        $p = $list[$i]; $q = $list[($i + 1) % $list.Count]
        $twice += [double]$p[0] * [double]$q[1] - [double]$q[0] * [double]$p[1]
    }
    return [Math]::Abs($twice) / 2
}

# Is the plan point strictly inside the polygon (even-odd rule)?
function Test-FakeInside($Point, $Polygon) {
    $list = @($Polygon)
    $inside = $false
    for ($i = 0; $i -lt $list.Count; $i++) {
        $p = $list[$i]; $q = $list[($i + 1) % $list.Count]
        if ((([double]$p[1] -gt [double]$Point[1]) -ne ([double]$q[1] -gt [double]$Point[1])) -and [double]$Point[0] -lt [double]$p[0] + ([double]$q[0] - [double]$p[0]) * ([double]$Point[1] - [double]$p[1]) / ([double]$q[1] - [double]$p[1])) { $inside = !$inside }
    }
    return $inside
}

# Distance from point P to the line through A and B (millimetres).
function Get-FakeLineDistance($P, $A, $B) {
    $dx = [double]$B[0] - [double]$A[0]; $dy = [double]$B[1] - [double]$A[1]
    return [Math]::Abs(([double]$P[0] - [double]$A[0]) * $dy - ([double]$P[1] - [double]$A[1]) * $dx) / [Math]::Sqrt($dx * $dx + $dy * $dy)
}

function New-FakeTextParameter([string]$Name, [string]$BuiltIn, $Value) {
    [ordered]@{ name = $Name; id = -1; built_in = $BuiltIn; source = 'instance'; storage_type = 'string'; spec = $null; has_value = ($null -ne $Value); read_only = $false; shared = $false; value = $Value; unit = $null; value_unique_id = $null; display = $Value; value_truncated = $false }
}

function New-FakeLengthParameter([string]$Name, [string]$BuiltIn, [double]$Mm, [bool]$ReadOnly) {
    [ordered]@{ name = $Name; id = -2; built_in = $BuiltIn; source = 'instance'; storage_type = 'double'; spec = 'autodesk.spec.aec:length-2.0.0'; has_value = $true; read_only = $ReadOnly; shared = $false; value = $Mm; unit = 'mm'; value_unique_id = $null; display = "$Mm mm"; value_truncated = $false }
}

function New-FakeQueryRow($State, $Element, [string[]]$Names) {
    $parameters = [Collections.Generic.List[object]]::new()
    $missing = [Collections.Generic.List[string]]::new()
    foreach ($name in $Names) {
        if ($name -in 'Mark', 'ALL_MODEL_MARK') { $parameters.Add((New-FakeTextParameter 'Mark' 'ALL_MODEL_MARK' $Element['Mark'])) }
        elseif ($name -in 'Comments', 'ALL_MODEL_INSTANCE_COMMENTS') { $parameters.Add((New-FakeTextParameter 'Comments' 'ALL_MODEL_INSTANCE_COMMENTS' $Element['Comments'])) }
        else { $missing.Add($name) }
    }
    [ordered]@{ id = $Element.Id; unique_id = $Element.UniqueId; category = $script:FakeCategoryNames[$Element.Category]; built_in_category = $script:FakeBuiltInCategories[$Element.Category]
        level = (Get-FakeLevelRef $State $Element['Level']); family = 'Fake'; type = 'Fake'; type_unique_id = $Element['Type']; parameters = $parameters.ToArray(); missing_parameters = $missing.ToArray() }
}

function Get-FakeParameters($Element) {
    New-FakeTextParameter 'Comments' 'ALL_MODEL_INSTANCE_COMMENTS' $Element['Comments']
    if ($Element.Category -eq 'wall') {
        New-FakeLengthParameter 'Unconnected Height' 'WALL_USER_HEIGHT_PARAM' ([double]$Element['HeightMm']) $false
        New-FakeLengthParameter 'Length' 'CURVE_ELEM_LENGTH' 1000 $true
    }
    # Revit reports areas in m2 (RevitParameterUnits.SquareMetres).
    if ($Element.Category -eq 'floor') {
        $area = [double]$Element['AreaMm2'] / 1e6
        [ordered]@{ name = 'Area'; id = -3; built_in = 'HOST_AREA_COMPUTED'; source = 'instance'; storage_type = 'double'; spec = 'autodesk.spec.aec:area-2.0.0'; has_value = $true; read_only = $true; shared = $false; value = $area; unit = 'm2'; value_unique_id = $null; display = "$area m2"; value_truncated = $false }
    }
}

# Elements removed with the targets: hosted by or referencing a removed element, transitively.
function Get-FakeDependents($State, [string[]]$Targets) {
    $gone = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    foreach ($target in $Targets) { $null = $gone.Add($target) }
    $result = [Collections.Generic.List[string]]::new()
    do {
        $grew = $false
        foreach ($element in @($State.Elements.Values)) {
            if ($gone.Contains($element.UniqueId)) { continue }
            $links = @(@($element['Host']) + @($element['References']) | Where-Object { $null -ne $_ })
            if (@($links | Where-Object { $gone.Contains([string]$_) }).Count) { $null = $gone.Add($element.UniqueId); $result.Add($element.UniqueId); $grew = $true }
        }
    } while ($grew)
    return , $result.ToArray()
}

# The query.snapshot readback (MirrorSnapshot.ToJson shape) of the element table: levels, straight basic walls, hosted
# doors and windows as BIM-IR elements; curtain and curved walls and floors under unmapped.
function Get-FakeSnapshot($State) {
    $elements = [Collections.Generic.List[object]]::new()
    $sources = [Collections.Generic.List[object]]::new()
    $unmapped = [Collections.Generic.List[object]]::new()
    $provenance = [ordered]@{ Source = 'revit-snapshot'; Approval = 'observed' }
    $levelIds = @{}
    foreach ($level in (Get-FakeLevels $State)) {
        $id = Get-FakeGuid $level.unique_id
        $levelIds[[string]$level.unique_id] = $id
        $elements.Add([ordered]@{ Id = $id; Kind = 'level'; GeometryMetres = @([double]$level.elevation_mm / 1000); Dependencies = @(); Provenance = $provenance })
        $sources.Add([ordered]@{ id = $id; unique_id = $level.unique_id; category = 'level' })
    }
    $walls = @{}
    foreach ($element in @($State.Elements.Values)) {
        if ($element.Category -ne 'wall') { continue }
        $uid = $element.UniqueId
        if ($element['Kind'] -eq 'Curtain') { $unmapped.Add([ordered]@{ category = 'wall'; unique_id = $uid; reason = 'curtain_wall_unsupported'; detail = 'curtain wall' }); continue }
        if ($element['Curve'] -ne 'line') { $unmapped.Add([ordered]@{ category = 'wall'; unique_id = $uid; reason = 'curved_wall_unsupported'; detail = 'curved wall' }); continue }
        $id = Get-FakeGuid $uid
        $levelId = $levelIds[[string]$element['Level']]
        $walls[$uid] = @{ Id = $id; Start = $element.Start; End = $element.End; LevelId = $levelId }
        $elements.Add([ordered]@{ Id = $id; Kind = 'wall'; GeometryMetres = @(([double]$element.Start[0] / 1000), ([double]$element.Start[1] / 1000), ([double]$element.End[0] / 1000), ([double]$element.End[1] / 1000), ([double]$element.HeightMm / 1000), 0.2); Dependencies = @($levelId); Provenance = $provenance })
        $sources.Add([ordered]@{ id = $id; unique_id = $uid; category = 'wall' })
    }
    foreach ($element in @($State.Elements.Values)) {
        if ($element.Category -notin 'door', 'window') { continue }
        $hostWall = $walls[[string]$element['Host']]
        if ($null -eq $hostWall) { $unmapped.Add([ordered]@{ category = $element.Category; unique_id = $element.UniqueId; reason = 'host_unknown'; detail = 'host not mapped' }); continue }
        $sx = [double]$hostWall.Start[0]; $sy = [double]$hostWall.Start[1]; $ex = [double]$hostWall.End[0]; $ey = [double]$hostWall.End[1]
        $length = [Math]::Sqrt(($ex - $sx) * ($ex - $sx) + ($ey - $sy) * ($ey - $sy))
        $ux = ($ex - $sx) / $length; $uy = ($ey - $sy) / $length
        $from = [double]$element.Along - [double]$element.WidthMm / 2
        $to = [double]$element.Along + [double]$element.WidthMm / 2
        $id = Get-FakeGuid $element.UniqueId
        $elements.Add([ordered]@{ Id = $id; Kind = $element.Category; GeometryMetres = @((($sx + $ux * $from) / 1000), (($sy + $uy * $from) / 1000), (($sx + $ux * $to) / 1000), (($sy + $uy * $to) / 1000), ([double]$element.Sill / 1000), ([double]$element.HeightMm / 1000)); Dependencies = @($hostWall.LevelId, $hostWall.Id); Provenance = $provenance })
        $sources.Add([ordered]@{ id = $id; unique_id = $element.UniqueId; category = $element.Category })
    }
    foreach ($element in @($State.Elements.Values)) {
        if ($element.Category -eq 'floor') { $unmapped.Add([ordered]@{ category = 'floor'; unique_id = $element.UniqueId; reason = 'no_bim_ir_kind'; detail = 'BIM-IR has no floor or slab element kind' }) }
    }
    if ($State.Faults.ContainsKey('SnapshotUnstable')) { $State.Snapshots++; $unmapped.Add([ordered]@{ category = 'wall'; unique_id = 'unstable'; reason = 'missing_data'; detail = "read $($State.Snapshots)" }) }
    return [ordered]@{ snapshot_version = 1; document_unique_id = $State.DocumentUid; units = 'm'; elements = $elements.ToArray(); sources = $sources.ToArray(); unmapped = $unmapped.ToArray() }
}

function New-FakeMissing([string]$Field, [string]$UniqueId) { New-FakeFailure 'reference_not_found' $Field "no element with UniqueId $UniqueId" }

# --- P1-11 helpers: client-side refusals (what the real CLI refuses before the pipe, emulated only for the in-process
# run), element locations for move/copy/rotate/mirror, the barrel roof box and the DirectShape box. ---
function Get-FakeLevelElevation($State, $LevelUid) {
    foreach ($level in (Get-FakeLevels $State)) { if ($level.unique_id -eq [string]$LevelUid) { return [double]$level.project_elevation_mm } }
    return 0.0
}

# Do segments P1-P2 and Q1-Q2 (plan [x, y]) cross or touch?
function Test-FakeSegmentsCross($P1, $P2, $Q1, $Q2) {
    function Side($A, $B, $C) { ([double]$B[0] - [double]$A[0]) * ([double]$C[1] - [double]$A[1]) - ([double]$B[1] - [double]$A[1]) * ([double]$C[0] - [double]$A[0]) }
    $d1 = Side $Q1 $Q2 $P1; $d2 = Side $Q1 $Q2 $P2; $d3 = Side $P1 $P2 $Q1; $d4 = Side $P1 $P2 $Q2
    return (($d1 -gt 0 -and $d2 -lt 0) -or ($d1 -lt 0 -and $d2 -gt 0)) -and (($d3 -gt 0 -and $d4 -lt 0) -or ($d3 -lt 0 -and $d4 -gt 0))
}

# P9-17: the architectural column types (query.family_symbols column; none with NoColumnTypes), the structural column
# types once listed, and whether a reference names one of them (UniqueId ignoring case, type or Family: Type exactly).
function Get-FakeColumnSymbols($State) {
    if ($State.Faults.ContainsKey('NoColumnTypes')) { return , @() }
    return , (Get-FakeCached $State 'symbols:column' {
        [ordered]@{ family = 'M_Rectangular Column'; type = '457 x 610mm'; reference = 'M_Rectangular Column: 457 x 610mm'; unique_id = (New-FakeUniqueId $State); active = $false; wall_hosted = $false; placement_type = 'TwoLevelsBased' }
        [ordered]@{ family = 'M_Round Column'; type = '450mm'; reference = 'M_Round Column: 450mm'; unique_id = (New-FakeUniqueId $State); active = $true; wall_hosted = $false; placement_type = 'TwoLevelsBased' } })
}
function Get-FakeSlabEdgeTypes($State) {
    if ($State.Faults.ContainsKey('NoSlabEdgeTypes')) { return , @() }
    return , (Get-FakeCached $State 'symbols:slab_edge' {
        [ordered]@{ family = 'Slab Edge'; type = 'Thickened 300'; reference = 'Slab Edge: Thickened 300'; unique_id = (New-FakeUniqueId $State); active = $true; wall_hosted = $false }
        [ordered]@{ family = 'Slab Edge'; type = 'Rectangular'; reference = 'Slab Edge: Rectangular'; unique_id = (New-FakeUniqueId $State); active = $true; wall_hosted = $false } })
}
function Get-FakeRailingTypes($State) {
    if ($State.Faults.ContainsKey('NoRailingTypes')) { return , @() }
    return , (Get-FakeCached $State 'symbols:railing' {
        [ordered]@{ family = 'Railing'; type = '1100mm'; reference = 'Railing: 1100mm'; unique_id = (New-FakeUniqueId $State); active = $true; wall_hosted = $false }
        [ordered]@{ family = 'Railing'; type = '900mm Pipe'; reference = 'Railing: 900mm Pipe'; unique_id = (New-FakeUniqueId $State); active = $true; wall_hosted = $false } })
}
# Only types a query already listed (no UniqueId is drawn here, so the ids of every other element stay as before).
function Get-FakeListedColumns($State) { if ($State.Cache.ContainsKey('symbols:column')) { return , @($State.Cache['symbols:column']) }; return , @() }
function Get-FakeStructuralColumns($State) { if ($State.Cache.ContainsKey('structural:column')) { return , @($State.Cache['structural:column']) }; return , @() }
function Test-FakeSymbolIn($Rows, [string]$Reference) {
    foreach ($row in @($Rows)) { if ($null -ne $row -and ([string]$row.unique_id -eq $Reference -or [string]$row.type -ceq $Reference -or [string]$row.reference -ceq $Reference)) { return $true } }
    return $false
}

# The client-side refusal the CLI would answer for this envelope, or $null (only the cases the owner sequence sends).
function Get-FakeClientRefusal($State, [string]$Command, $Arguments, [string]$DocumentPath) {
    switch ($Command) {
        { $_ -in 'element.move', 'element.copy' } {
            $v = @($Arguments.vector_mm | ForEach-Object { [double]$_ })
            if (@($v | Where-Object { $_ -ne 0 }).Count -eq 0) { return New-FakeFailure 'length_invalid' 'args.vector_mm' 'zero vector: nothing to move or copy' }
        }
        'element.array' {
            # RevitCommandCatalogue.BindArray, as the CLI checks the cases the owner sequence sends.
            $count = [double]$Arguments.count
            if ($count -lt 2 -or $count -gt 100 -or $count -ne [Math]::Floor($count)) { return New-FakeFailure 'args_invalid' 'args.count' 'a whole number of members from 2 to 100, the originals being the first (a count under 2 makes no copy)' }
            $linear = Get-FakeArg $Arguments 'linear'; $radial = Get-FakeArg $Arguments 'radial'
            if ($null -ne $linear) {
                $v = @($linear.vector_mm | ForEach-Object { [double]$_ })
                if (@($v | Where-Object { $_ -ne 0 }).Count -eq 0) { return New-FakeFailure 'length_invalid' 'args.linear.vector_mm' 'zero vector: every member would sit on the originals' }
            }
            if ($null -ne $radial) {
                $angle = [double]$radial.angle_deg
                if ($angle -eq 0) { return New-FakeFailure 'angle_invalid' 'args.radial.angle_deg' 'zero angle: every member would sit on the originals' }
                if ([Math]::Abs($angle) * ($count - 1) -ge 360) { return New-FakeFailure 'angle_invalid' 'args.radial.angle_deg' "a full turn or more: (count - 1) x angle_deg is $([Math]::Abs($angle) * ($count - 1)) degrees, so a member would sit on or past the originals; keep it under 360 (for n members evenly round a circle use 360 / n)" }
            }
        }
        'element.rotate' {
            $angle = [double]$Arguments.angle_deg
            if ($angle -eq 0) { return New-FakeFailure 'angle_invalid' 'args.angle_deg' 'zero angle: nothing to rotate' }
            if ([Math]::Abs($angle) -ge 360) { return New-FakeFailure 'angle_invalid' 'args.angle_deg' "a full turn or more ($angle degrees); use an angle under 360 either way" }
        }
        'roof.create_extrusion' {
            $profile = @($Arguments.profile)
            $first = Get-FakeArg $profile[0] 'start'
            $last = Get-FakeArg $profile[$profile.Count - 1] 'end'
            if ($null -ne $first -and $null -ne $last -and [Math]::Sqrt([Math]::Pow([double]$first[0] - [double]$last[0], 2) + [Math]::Pow([double]$first[1] - [double]$last[1], 2)) -lt 1.2) {
                return New-FakeFailure 'args_invalid' 'args.profile' 'the profile is closed (its last segment ends where the first starts); an extrusion roof takes an open profile'
            }
        }
        'room_separator.create' {
            $outline = @($Arguments.points)
            $n = $outline.Count
            $lines = if (Get-FakeArg $Arguments 'closed') { $n } else { $n - 1 }
            for ($i = 0; $i -lt $lines; $i++) {
                for ($j = $i + 2; $j -lt $lines; $j++) {
                    if ($i -eq 0 -and $j -eq $n - 1) { continue }
                    if (Test-FakeSegmentsCross $outline[$i] $outline[($i + 1) % $n] $outline[$j] $outline[($j + 1) % $n]) { return New-FakeFailure 'boundary_self_intersecting' "args.points[$i]" "lines $i and $j intersect, overlap or come within 1.2 mm" }
                }
            }
        }
        'filled_region.create' {
            $outline = @($Arguments.boundary)
            $n = $outline.Count
            for ($i = 0; $i -lt $n -and @($outline[0]).Count -eq 2; $i++) {
                for ($j = $i + 2; $j -lt $n; $j++) {
                    if ($i -eq 0 -and $j -eq $n - 1) { continue }
                    if (Test-FakeSegmentsCross $outline[$i] $outline[($i + 1) % $n] $outline[$j] $outline[($j + 1) % $n]) { return New-FakeFailure 'boundary_self_intersecting' "args.boundary[$i]" "edges $i and $j intersect, overlap or come within 1.2 mm" }
                }
            }
        }
        'view.export_pdf' {
            $references = @($Arguments.views | ForEach-Object { [string]$_ })
            for ($i = 1; $i -lt $references.Count; $i++) { if (@($references[0..($i - 1)]) -ccontains $references[$i]) { return New-FakeFailure 'args_invalid' "args.views[$i]" "$($references[$i]) is listed twice" } }
        }
        'slab_edge.create' {
            # RevitSlabEdgeRules.CheckDistinct, as the CLI checks it: the same floor and index, or the same two ends either way.
            $edges = @($Arguments.edges)
            for ($j = 1; $j -lt $edges.Count; $j++) {
                for ($i = 0; $i -lt $j; $i++) {
                    if ([string]$edges[$i].floor_uid -ne [string]$edges[$j].floor_uid) { continue }
                    $iIndex = Get-FakeArg $edges[$i] 'index'; $jIndex = Get-FakeArg $edges[$j] 'index'
                    $same = if ($null -ne $iIndex -and $null -ne $jIndex) { [int]$iIndex -eq [int]$jIndex }
                    elseif ($null -eq $iIndex -and $null -eq $jIndex) { $a0 = @($edges[$i].line); $b0 = @($edges[$j].line); ((ConvertTo-Json $a0 -Compress) -eq (ConvertTo-Json $b0 -Compress)) -or ((ConvertTo-Json $a0 -Compress) -eq (ConvertTo-Json @($b0[1], $b0[0]) -Compress)) }
                    else { $false }
                    if ($same) { return New-FakeFailure 'args_invalid' "args.edges[$j]" "the same floor edge as args.edges[$i]; name each edge once" }
                }
            }
        }
        'foundation.create_slab' {
            # The foundation.create_slab schema (minItems 3) and RevitCommandGeometry.CheckBoundary, as the CLI checks the cases the owner sequence sends.
            $outline = @($Arguments.boundary)
            $n = $outline.Count
            if ($n -lt 3) { return New-FakeFailure 'args_invalid' 'args.boundary' 'at least 3 items' }
            for ($i = 0; $i -lt $n; $i++) {
                for ($j = $i + 2; $j -lt $n; $j++) {
                    if ($i -eq 0 -and $j -eq $n - 1) { continue }
                    if (Test-FakeSegmentsCross $outline[$i] $outline[($i + 1) % $n] $outline[$j] $outline[($j + 1) % $n]) { return New-FakeFailure 'boundary_self_intersecting' "args.boundary[$i]" "edges $i and $j intersect, overlap or come within 1.2 mm" }
                }
            }
        }
        'wall.attach' {
            # The wall.attach schema enum and RevitCommandCatalogue.BindWallAttach, as the CLI checks the cases the owner sequence sends.
            if ([string]$Arguments.location -cnotin 'top', 'base') { return New-FakeFailure 'args_invalid' 'args.location' 'expected one of "top", "base"' }
            if ([string]::Equals([string]$Arguments.wall_uid, [string]$Arguments.target_uid, [StringComparison]::OrdinalIgnoreCase)) { return New-FakeFailure 'args_invalid' 'args.target_uid' 'the target is the wall itself (the same UniqueId as wall_uid); attach the wall to a roof or a floor' }
        }
        'wall_opening.create' {
            # RevitCommandCatalogue.BindWallOpening, as the CLI checks the cases the owner sequence sends.
            if ([double]$Arguments.width_mm -lt 1.2) { return New-FakeFailure 'length_invalid' 'args.width_mm' 'width under 1.2 mm' }
            if ([double]$Arguments.top_mm - [double]$Arguments.bottom_mm -lt 1.2) { return New-FakeFailure 'length_invalid' 'args.top_mm' "top_mm $($Arguments.top_mm) is not at least 1.2 mm above bottom_mm $($Arguments.bottom_mm): the opening's height is under 1.2 mm" }
        }
        'railing.create' {
            # RevitCommandCatalogue.BindRailing for line paths, as the CLI checks the cases the owner sequence sends: every line at
            # least 1.2 mm, each starting within 0.5 mm of the previous end, no two lines that are not neighbours crossing.
            $path = @($Arguments.path)
            for ($i = 0; $i -lt $path.Count; $i++) {
                if ([string]$path[$i].kind -ne 'line') { continue }
                $p = @($path[$i].start); $q = @($path[$i].end)
                if ([Math]::Sqrt([Math]::Pow([double]$q[0] - [double]$p[0], 2) + [Math]::Pow([double]$q[1] - [double]$p[1], 2)) -lt 1.2) { return New-FakeFailure 'curve_too_short' "args.path[$i]" 'line shorter than 1.2 mm' }
            }
            for ($i = 1; $i -lt $path.Count; $i++) {
                if ([string]$path[$i].kind -ne 'line' -or [string]$path[$i - 1].kind -ne 'line') { continue }
                $p = @($path[$i - 1].end); $q = @($path[$i].start)
                $gap = [Math]::Sqrt([Math]::Pow([double]$q[0] - [double]$p[0], 2) + [Math]::Pow([double]$q[1] - [double]$p[1], 2))
                if ($gap -gt 0.5) { return New-FakeFailure 'path_not_continuous' "args.path[$i]" ("the path is not continuous: segment $i starts {0} mm away from the end of segment $($i - 1); each segment must start where the previous one ends (within 0.5 mm), in order" -f $gap.ToString('0.###', [Globalization.CultureInfo]::InvariantCulture)) }
            }
            # A closed path's last line meets its first one where the path starts: neighbours, not a crossing.
            $n = $path.Count
            $ring = $n -ge 3 -and [string]$path[0].kind -eq 'line' -and [string]$path[$n - 1].kind -eq 'line' -and [Math]::Abs([double]@($path[0].start)[0] - [double]@($path[$n - 1].end)[0]) -le 0.5 -and [Math]::Abs([double]@($path[0].start)[1] - [double]@($path[$n - 1].end)[1]) -le 0.5
            for ($j = 2; $j -lt $n; $j++) {
                for ($i = 0; $i -lt $j - 1; $i++) {
                    if ($ring -and $i -eq 0 -and $j -eq $n - 1) { continue }
                    if ([string]$path[$i].kind -ne 'line' -or [string]$path[$j].kind -ne 'line') { continue }
                    if (Test-FakeSegmentsCross $path[$i].start $path[$i].end $path[$j].start $path[$j].end) { return New-FakeFailure 'boundary_self_intersecting' "args.path[$j]" "segments $i and $j intersect, overlap or come within 1.2 mm of each other; the path must not cross itself" }
                }
            }
        }
        'view.create_callout' {
            # RevitCalloutRules.CheckRectangle for [x, y] corners, as the CLI checks them.
            $corners = @($Arguments.rectangle)
            if (@($corners[0]).Count -eq 2) {
                $width = [Math]::Abs([double]$corners[1][0] - [double]$corners[0][0]); $height = [Math]::Abs([double]$corners[1][1] - [double]$corners[0][1])
                if ($width -lt 1.2 -or $height -lt 1.2) { return New-FakeFailure 'length_invalid' 'args.rectangle' ("the rectangle is {0} mm wide and {1} mm high as the parent view shows it; both sides must be at least 1.2 mm" -f $width.ToString('0.###', [Globalization.CultureInfo]::InvariantCulture), $height.ToString('0.###', [Globalization.CultureInfo]::InvariantCulture)) }
            }
        }
        'view.create_elevation' {
            $looking = @($Arguments.sides | ForEach-Object { [string]$_.looking })
            for ($i = 1; $i -lt $looking.Count; $i++) { if (@($looking[0..($i - 1)]) -ccontains $looking[$i]) { return New-FakeFailure 'args_invalid' "args.sides[$i].looking" "$($looking[$i]) is given twice; a marker has one side per direction" } }
        }
        'family_instance.place' {
            # RevitCommandCatalogue.BindFamilyInstancePlace (P9-17): an architectural column needs another level as top_level.
            if ([string]$Arguments.category -eq 'column' -and $null -eq (Get-FakeArg $Arguments 'top_level')) { return New-FakeFailure 'args_invalid' 'args.top_level' 'an architectural column (category column) needs top_level, the level its top is attached to' }
            if ([string]$Arguments.category -eq 'column' -and [string]$Arguments.level -ceq [string]$Arguments.top_level) { return New-FakeFailure 'levels_not_distinct' 'args.top_level' 'level (the base) and top_level must name different levels' }
        }
        'shaft.create' {
            if ([string]$Arguments.base_level -ceq [string]$Arguments.top_level) { return New-FakeFailure 'levels_not_distinct' 'args.top_level' 'base_level and top_level must name different levels' }
        }
        'direct_shape.create' {
            if ($Arguments.shape.kind -eq 'extrusion') {
                $outline = @($Arguments.shape.outline)
                $n = $outline.Count
                for ($i = 0; $i -lt $n; $i++) {
                    for ($j = $i + 2; $j -lt $n; $j++) {
                        if ($i -eq 0 -and $j -eq $n - 1) { continue }
                        if (Test-FakeSegmentsCross $outline[$i] $outline[($i + 1) % $n] $outline[$j] $outline[($j + 1) % $n]) { return New-FakeFailure 'boundary_self_intersecting' "args.shape.outline[$i]" "edges $i and $j intersect, overlap or come within 1.2 mm" }
                    }
                }
            }
        }
        'document.save_copy' {
            # RevitSaveCopyGuard.Check as the CLI applies it to the test layout <repo>/.bim/native-runs/<run>/BIM-Agentic-Test*.rvt.
            $target = [string]$Arguments.path
            $root = [IO.Path]::GetDirectoryName([IO.Path]::GetDirectoryName($DocumentPath)) + [IO.Path]::DirectorySeparatorChar
            if (!$target.StartsWith($root, [StringComparison]::OrdinalIgnoreCase)) { return New-FakeFailure 'save_copy_refused' 'args.path' "outside_copies_root: copies are saved only inside the repository's .bim/native-runs folder ($root)" }
            if ([string]::Equals($target, $DocumentPath, [StringComparison]::OrdinalIgnoreCase)) { return New-FakeFailure 'save_copy_refused' 'args.path' 'same_as_source: the copy must be a new file, not the open document''s own path (use document.save)' }
            if ($State.Copies.Contains($target)) { return New-FakeFailure 'save_copy_refused' 'args.path' "target_exists: $target already exists; copies never overwrite, pick a new name" }
        }
        'document.save_as' {
            # RevitSaveAsGuard.Check, in its order, for the test layout <repo>/.bim/native-runs/<run>/BIM-Agentic-Test*.rvt:
            # enabled roots are .bim/native-runs (the copies root) and the entries of .bim/revit-enabled-roots.txt.
            $target = [string]$Arguments.path
            $copies = [IO.Path]::GetDirectoryName([IO.Path]::GetDirectoryName($DocumentPath))
            $owner = @(Get-FakeOwnerRoots ([IO.Path]::Combine([IO.Path]::GetDirectoryName($copies), 'revit-enabled-roots.txt')))
            $enabled = @($copies) + $owner
            if (!@($enabled | Where-Object { Test-FakeUnder $target $_ }).Count) { return New-FakeFailure 'save_as_refused' 'args.path' 'outside_enabled_roots: the new file must be inside .bim/native-runs or a folder listed in .bim/revit-enabled-roots.txt' }
            if (!@($enabled | Where-Object { Test-FakeUnder $DocumentPath $_ }).Count) { return New-FakeFailure 'save_as_refused' 'document.path' 'source_not_enabled: only a document inside .bim/native-runs or a folder listed in .bim/revit-enabled-roots.txt is saved as a new file' }
            if ((Test-FakeUnder $DocumentPath $copies) -and !(Test-FakeUnder $target $copies)) { return New-FakeFailure 'save_as_refused' 'args.path' 'outside_copies_root: a test copy under .bim/native-runs is saved as a new file only inside .bim/native-runs; owner-enabled folders take only documents already in an owner-enabled folder' }
            if ([string]::Equals($target, $DocumentPath, [StringComparison]::OrdinalIgnoreCase)) { return New-FakeFailure 'save_as_refused' 'args.path' 'same_as_source: the new file must differ from the open document''s own path (use document.save)' }
            $folder = [IO.Path]::GetDirectoryName($target)
            if (!(Test-Path -LiteralPath $folder -PathType Container)) { return New-FakeFailure 'save_as_refused' 'args.path' "folder_missing: the folder $folder does not exist" }
            if ($State.Copies.Contains($target)) { return New-FakeFailure 'save_as_refused' 'args.path' "target_exists: $target already exists; save as never overwrites, pick a new name" }
        }
    }
    return $null
}

# The entries of an enabled-roots file as the CLI reads them (trimmed, blank lines and '#' comments skipped).
function Get-FakeOwnerRoots([string]$File) {
    if (!(Test-Path -LiteralPath $File -PathType Leaf)) { return @() }
    return @([IO.File]::ReadAllLines($File) | ForEach-Object { $_.Trim() } | Where-Object { $_.Length -gt 0 -and !$_.StartsWith('#') } | ForEach-Object { $_.TrimEnd('/', '\') })
}

# True when Path is Root or lies inside it (whole segments, case-insensitive like drive paths).
function Test-FakeUnder([string]$Path, [string]$Root) {
    $root0 = $Root.TrimEnd('/', '\')
    return [string]::Equals($Path, $root0, [StringComparison]::OrdinalIgnoreCase) -or $Path.StartsWith($root0 + '/', [StringComparison]::OrdinalIgnoreCase) -or $Path.StartsWith($root0 + '\', [StringComparison]::OrdinalIgnoreCase)
}

# The move/copy/rotate/mirror location of a fake element (straight walls: a curve with z 0), or $null.
function Get-FakeLocation($Element) {
    if ($null -eq $Element['Start'] -or $null -eq $Element['End']) { return $null }
    [ordered]@{ kind = 'curve'; start = @([double]$Element['Start'][0], [double]$Element['Start'][1], 0.0); end = @([double]$Element['End'][0], [double]$Element['End'][1], 0.0) }
}

# A copy of a fake element's facts (without its identity) for element.copy / element.mirror.
function Copy-FakeFacts($Element) {
    $facts = @{}
    foreach ($name in @($Element.Keys)) { if ($name -notin 'Id', 'UniqueId', 'Category') { $facts[$name] = $Element[$name] } }
    return $facts
}

# Plan point P mapped by a scriptblock on [x, y].
function Move-FakeEnds($Element, [scriptblock]$Map) {
    $Element['Start'] = @(& $Map @([double]$Element['Start'][0], [double]$Element['Start'][1]))
    $Element['End'] = @(& $Map @([double]$Element['End'][0], [double]$Element['End'][1]))
}

# Plan points of one extrusion-roof profile segment ([u, z]): a line's ends, or 721 points along a three-point arc.
function Get-FakeProfilePoints($Segment) {
    $s = @($Segment.start | ForEach-Object { [double]$_ }); $e = @($Segment.end | ForEach-Object { [double]$_ })
    $through = Get-FakeArg $Segment 'through'
    if ($Segment.kind -ne 'arc' -or $null -eq $through) { return @{ Points = @(, $s) + @(, $e); Mid = @((($s[0] + $e[0]) / 2), (($s[1] + $e[1]) / 2)) } }
    $t = @($through | ForEach-Object { [double]$_ })
    $d = 2 * ($s[0] * ($t[1] - $e[1]) + $t[0] * ($e[1] - $s[1]) + $e[0] * ($s[1] - $t[1]))
    $cx = (($s[0] * $s[0] + $s[1] * $s[1]) * ($t[1] - $e[1]) + ($t[0] * $t[0] + $t[1] * $t[1]) * ($e[1] - $s[1]) + ($e[0] * $e[0] + $e[1] * $e[1]) * ($s[1] - $t[1])) / $d
    $cz = (($s[0] * $s[0] + $s[1] * $s[1]) * ($e[0] - $t[0]) + ($t[0] * $t[0] + $t[1] * $t[1]) * ($s[0] - $e[0]) + ($e[0] * $e[0] + $e[1] * $e[1]) * ($t[0] - $s[0])) / $d
    $radius = [Math]::Sqrt(($s[0] - $cx) * ($s[0] - $cx) + ($s[1] - $cz) * ($s[1] - $cz))
    $turn = 2 * [Math]::PI
    $a0 = [Math]::Atan2($s[1] - $cz, $s[0] - $cx)
    $ccw = (([Math]::Atan2($e[1] - $cz, $e[0] - $cx) - $a0) % $turn + $turn) % $turn
    $toThrough = (([Math]::Atan2($t[1] - $cz, $t[0] - $cx) - $a0) % $turn + $turn) % $turn
    $sweep = if ($toThrough -lt $ccw) { $ccw } else { $ccw - $turn }
    $points = @(for ($k = 0; $k -le 720; $k++) { $theta = $a0 + $sweep * $k / 720; , @(($cx + $radius * [Math]::Cos($theta)), ($cz + $radius * [Math]::Sin($theta))) })
    return @{ Points = $points; Mid = $points[360] }
}

# $CommandText is the envelope exactly as received (the pipe's Command member); returns one response line.
# P1-13 query.elements cursor, issued exactly as core RevitElementQueryCursor so the real CLI accepts it on the next
# request: base64url of {"v":1,"document","filter","after","check"} where filter is the SHA-256 of the canonical filter
# JSON and check the first 16 bytes of SHA-256 over the domain line plus the payload without check. Texts written here
# are plain ASCII only (the fake's categories, level UniqueIds and parameter names); anything else throws.
function ConvertTo-FakeJsonText($Value) {
    if ($null -eq $Value) { return 'null' }
    $text = [string]$Value
    if ($text -notmatch '\A[A-Za-z0-9 _.:-]*\z') { throw "fake cursor: unsupported text $text" }
    return '"' + $text + '"'
}

function Get-FakeFilterDigest($BuiltIn, $Level, [object[]]$Parameters) {
    $names = @(@($Parameters) | Where-Object { $null -ne $_ } | ForEach-Object { ConvertTo-FakeJsonText $_ }) -join ','
    Get-FakeSha256 ('{"built_in_category":' + (ConvertTo-FakeJsonText $BuiltIn) + ',"level":' + (ConvertTo-FakeJsonText $Level) + ',"parameters":[' + $names + ']}')
}

function New-FakeCursor([string]$Document, [string]$Filter, [long]$After) {
    $utf8 = [Text.UTF8Encoding]::new($false)
    $body = '"v":1,"document":' + (ConvertTo-FakeJsonText $Document) + ',"filter":"' + $Filter + '","after":' + $After.ToString([Globalization.CultureInfo]::InvariantCulture)
    $hash = [Security.Cryptography.SHA256]::HashData($utf8.GetBytes("bim-agentic-os/query.elements/cursor`n{" + $body + '}'))
    $check = [Convert]::ToHexString($hash, 0, 16).ToLowerInvariant()
    return [Convert]::ToBase64String($utf8.GetBytes('{' + $body + ',"check":"' + $check + '"}')).TrimEnd('=').Replace('+', '-').Replace('/', '_')
}

# The element id a cursor resumes after (the CLI has already refused malformed, tampered, stale or foreign cursors).
function Get-FakeCursorAfter([string]$Cursor) {
    $text = $Cursor.Replace('-', '+').Replace('_', '/')
    $text += '=' * ((4 - $text.Length % 4) % 4)
    return [long](([Text.UTF8Encoding]::new($false).GetString([Convert]::FromBase64String($text)) | ConvertFrom-Json).after)
}

function Invoke-FakeRevitCommand($State, [string]$CommandText) {
    $envelope = $CommandText | ConvertFrom-Json
    $operationId = [string]$envelope.operation_id
    $State.Received.Add($operationId)
    $command = [string]$envelope.command
    $a = $envelope.args
    $sha = Get-FakeSha256 $CommandText
    # What the real CLI refuses before the pipe (in process only; behind the pipe the CLI already refused it).
    $refusal = Get-FakeClientRefusal $State $command $a ([string]$envelope.document.path)
    # Behind the pipe (BehindCli, set by fake-revit-command-pipe.ps1) such a request means the CLI let it through: its
    # own code, so the step fails instead of passing on the emulated answer.
    if ($null -ne $refusal -and $State.ContainsKey('BehindCli') -and $State.BehindCli) { return ConvertTo-FakeResponseJson (New-FakeFailure 'fake_client_side_leak' $refusal.field "the CLI forwarded a request it must refuse ($($refusal.code)): $($refusal.detail)") }
    if ($null -ne $refusal) { return ConvertTo-FakeResponseJson $refusal }
    # Admission: the envelope must name the document Revit has open (after document.save_copy, the copy).
    if ($null -ne $State.DocumentPath -and ![string]::Equals([string]$envelope.document.path, $State.DocumentPath, [StringComparison]::OrdinalIgnoreCase)) {
        return ConvertTo-FakeResponseJson (New-FakeFailure 'document_conflict' 'document.path' 'the active document is not the saved document the envelope names')
    }
    $writes = $command -notlike 'query.*' -and $command -ne 'view.export_pdf'
    $dry = [bool](Get-FakeArg $a 'dry_run')
    if ($writes -and $State.Receipts.ContainsKey($operationId)) {
        $stored = $State.Receipts[$operationId]
        if ($stored.Sha -ne $sha) { return ConvertTo-FakeResponseJson (New-FakeFailure 'operation_id_conflict' 'operation_id' 'operation_id already used for a different request') }
        $replay = [ordered]@{}
        foreach ($entry in $stored.Response.GetEnumerator()) { $replay[$entry.Key] = $entry.Value }
        $receipt = [ordered]@{}
        foreach ($entry in $stored.Response.receipt.GetEnumerator()) { $receipt[$entry.Key] = $entry.Value }
        $receipt.replayed = -not $State.Faults.ContainsKey('ReplayNotFlagged')
        $replay.receipt = $receipt
        if ($State.Faults.ContainsKey('ReplayNewElement')) { $replay.created = @(New-FakeUniqueId $State) }
        return ConvertTo-FakeResponseJson $replay
    }
    if ($State.Faults.ContainsKey('FailCommands') -and @($State.Faults['FailCommands']) -contains $command) { return ConvertTo-FakeResponseJson (New-FakeFailure 'transaction_failed' $null "injected fault for $command") }
    # P2-18: a request named in ExternalEdits stands for an edit made in Revit (journal entry, not an add-in write).
    $external = $null -ne $State.ExternalEdits -and $State.ExternalEdits.Contains($operationId) -and $writes -and !$dry
    if ($external -and !$script:FakeExternalTransactions.ContainsKey($command)) { return ConvertTo-FakeResponseJson (New-FakeFailure 'fake_external_unsupported' 'command' "only element.move, wall.create and element.delete can be recorded as external edits, not $command") }
    # Client-side geometry rule, emulated only for the in-process run; behind the pipe the real CLI refuses first.
    if ($command -eq 'wall.create' -and $a.curve.kind -eq 'arc' -and $a.curve.PSObject.Properties['through']) {
        $s = $a.curve.start; $e = $a.curve.end; $t = $a.curve.through
        if ([Math]::Abs(($e[0] - $s[0]) * ($t[1] - $s[1]) - ($e[1] - $s[1]) * ($t[0] - $s[0])) -lt 1e-6) { return ConvertTo-FakeResponseJson (New-FakeFailure $(if ($State.ContainsKey('BehindCli') -and $State.BehindCli) { 'fake_client_side_leak' } else { 'arc_collinear' }) 'args.curve' 'the three points are collinear') }
    }
    $created = @()
    $modified = @()
    $deleted = @()
    $warnings = @()
    $readback = switch ($command) {
        'query.levels' { [ordered]@{ levels = (Get-FakeLevels $State) } }
        'query.wall_types' { [ordered]@{ wall_types = (Get-FakeCached $State 'wall_types' {
            [ordered]@{ name = 'Curtain Wall'; unique_id = (New-FakeUniqueId $State); kind = 'Curtain'; width_mm = $null }
            [ordered]@{ name = 'Exterior - Brick'; unique_id = (New-FakeUniqueId $State); kind = 'Stacked'; width_mm = $null }
            [ordered]@{ name = 'Generic - 200mm'; unique_id = (New-FakeUniqueId $State); kind = 'Basic'; width_mm = 200 } }) } }
        'query.floor_types' { [ordered]@{ floor_types = (Get-FakeCached $State 'floor_types' { [ordered]@{ name = 'Generic 150mm'; unique_id = (New-FakeUniqueId $State); width_mm = 150 } }) } }
        'query.family_symbols' {
            $category = [string]$a.category
            if ($category -eq 'column') { [ordered]@{ category = $category; family_symbols = (Get-FakeColumnSymbols $State) } }
            elseif ($category -eq 'slab_edge') { [ordered]@{ category = $category; family_symbols = (Get-FakeSlabEdgeTypes $State) } }
            elseif ($category -eq 'railing') { [ordered]@{ category = $category; family_symbols = (Get-FakeRailingTypes $State) } }
            else { [ordered]@{ category = $category; family_symbols = (Get-FakeCached $State "symbols:$category" {
                [ordered]@{ family = 'A Face Based'; type = 'Default'; reference = 'A Face Based: Default'; unique_id = (New-FakeUniqueId $State); active = $true; wall_hosted = $false }
                [ordered]@{ family = "M_$category"; type = 'Standard'; reference = "M_${category}: Standard"; unique_id = (New-FakeUniqueId $State); active = $false; wall_hosted = $true } }) } }
        }
        'wall.create' {
            $uid = New-FakeUniqueId $State; $created = @($uid)
            $line = $a.curve.kind -eq 'line'
            $curve = if ($line) { [ordered]@{ kind = 'line'; start = $a.curve.start; end = $a.curve.end; length_mm = 1 } }
            else { [ordered]@{ kind = 'arc'; start = @(0, 0); end = @(0, 0); length_mm = 1; radius_mm = $(if ($State.Faults.ContainsKey('WrongRadius')) { 1 } else { $a.curve.radius_mm }); center = $a.curve.center } }
            Add-FakeElement $State $uid 'wall' @{ Kind = 'Basic'; Curve = [string]$a.curve.kind; Start = $(if ($line) { @($a.curve.start) } else { $null }); End = $(if ($line) { @($a.curve.end) } else { $null }); Level = [string]$a.level; Type = [string]$a.type; HeightMm = [double]$a.height_mm }
            [ordered]@{ wall = [ordered]@{ unique_id = $uid; level_unique_id = $a.level; type_unique_id = $a.type; curve = $curve; height_mm = $a.height_mm; base_offset_mm = 0; structural = $false } }
        }
        'opening.place' {
            $uid = New-FakeUniqueId $State; $created = @($uid)
            $sill = if ($a.PSObject.Properties['sill_mm']) { $a.sill_mm } else { 0 }
            $hostLevel = if ($State.Elements.Contains([string]$a.host_wall_uid)) { $State.Elements[[string]$a.host_wall_uid]['Level'] } else { $null }
            $door = $a.category -eq 'door'
            Add-FakeElement $State $uid ([string]$a.category) @{ Host = [string]$a.host_wall_uid; Level = $hostLevel; Along = [double]$a.position_along_mm; Sill = [double]$sill; WidthMm = $(if ($door) { 900 } else { 1200 }); HeightMm = $(if ($door) { 2100 } else { 1500 }) }
            [ordered]@{ opening = [ordered]@{ unique_id = $uid; category = $a.category; host_wall_unique_id = $a.host_wall_uid; symbol_unique_id = $a.symbol; point = @(0, 0); sill_mm = $sill } }
        }
        'floor.create' {
            $uid = New-FakeUniqueId $State; $created = @($uid)
            Add-FakeElement $State $uid 'floor' @{ Level = [string]$a.level; Outline = @($a.boundary); AreaMm2 = (Get-FakeArea $a.boundary) }
            $floorRow = [ordered]@{ unique_id = $uid; level_unique_id = $a.level; type_unique_id = $a.type; area_mm2 = (Get-FakeArea $a.boundary) }
            $floorOffset = Get-FakeArg $a 'height_offset_mm'
            $floorSlope = Get-FakeArg $a 'slope'
            # P9-10: the members CommandReadbackFloorPlacement.FloorJson adds only when an offset or a slope was requested.
            if ($null -ne $floorOffset -or $null -ne $floorSlope) {
                if ($null -eq $floorOffset -or $State.Faults.ContainsKey('FloorOffsetIgnored')) { $floorOffset = 0 }
                $floorRow['height_offset_mm'] = $floorOffset
            }
            if ($null -ne $floorSlope) {
                $slopeAngle = [double]$floorSlope.slope_deg * [Math]::PI / 180
                # Fault: the number passed to Floor.Create (the tangent) taken as an angle in that unit.
                if ($State.Faults.ContainsKey('FloorSlopeUnit')) { $slopeAngle = [Math]::Tan($slopeAngle) * $(if ($State.Faults['FloorSlopeUnit'] -eq 'degrees') { [Math]::PI / 180 } else { 1 }) }
                $arrowTail = @($floorSlope.tail); $arrowHead = @($floorSlope.head)
                $arrowRun = [Math]::Sqrt([Math]::Pow([double]$arrowHead[0] - [double]$arrowTail[0], 2) + [Math]::Pow([double]$arrowHead[1] - [double]$arrowTail[1], 2))
                $topAtTail = (Get-FakeLevelElevation $State $a.level) + [double]$floorOffset
                $floorRow['area_mm2'] = $floorRow['area_mm2'] / [Math]::Cos($slopeAngle)
                $floorRow['slope'] = [ordered]@{ slope_deg = $slopeAngle * 180 / [Math]::PI; top_at_tail_mm = $topAtTail; top_at_head_mm = $topAtTail + [Math]::Tan($slopeAngle) * $arrowRun }
            }
            [ordered]@{ floor = $floorRow }
        }
        # --- P9-10 ceilings ---
        'query.ceiling_types' {
            $ceilingTypes = @()
            if (!$State.Faults.ContainsKey('NoCeilingTypes')) {
                $ceilingTypes = Get-FakeCached $State 'ceiling_types' {
                    foreach ($ceilingType in @(@('Basic Ceiling', 'Generic', $null), @('Compound Ceiling', 'Plain', 57))) {
                        [ordered]@{ family = $ceilingType[0]; name = $ceilingType[1]; reference = $(if ($State.Faults.ContainsKey('CeilingReferenceOff')) { $ceilingType[1] } else { "$($ceilingType[0]): $($ceilingType[1])" }); unique_id = (New-FakeUniqueId $State); width_mm = $ceilingType[2] }
                    } }
            }
            [ordered]@{ ceiling_types = $ceilingTypes }
        }
        'ceiling.create' {
            $uid = New-FakeUniqueId $State; $created = @($uid)
            Add-FakeElement $State $uid 'ceiling' @{ Level = [string]$a.level }
            [ordered]@{ ceiling = [ordered]@{ unique_id = $uid; level_unique_id = $a.level; type_unique_id = $a.type; area_mm2 = (Get-FakeArea $a.boundary); height_offset_mm = $(if ($State.Faults.ContainsKey('CeilingOffsetIgnored')) { 0 } else { $a.height_offset_mm }) } }
        }
        'room.create' {
            $uid = New-FakeUniqueId $State; $created = @($uid)
            Add-FakeElement $State $uid 'room' @{ Level = [string]$a.level }
            # P9-11: a room inside a loop of separation lines has the loop's area.
            $roomArea = 23000000
            if (!$State.Faults.ContainsKey('SeparatorsNotBounding')) {
                foreach ($loop in @($State.Elements.Values | Where-Object { $_.Category -eq 'room_separator' -and $_['Loop'] -and $_['Level'] -eq [string]$a.level })) { if (Test-FakeInside $a.point $loop['Loop']) { $roomArea = Get-FakeArea $loop['Loop'] } }
            }
            [ordered]@{ room = [ordered]@{ unique_id = $uid; level_unique_id = $a.level; name = $a.name; number = '1'; area_mm2 = $roomArea } }
        }
        # --- P9-11 room separators and shafts ---
        'room_separator.create' {
            $points = @($a.points)
            $closed = [bool](Get-FakeArg $a 'closed')
            $count = if ($closed) { $points.Count } else { $points.Count - 1 }
            $rows = [Collections.Generic.List[object]]::new()
            $length = 0.0
            for ($i = 0; $i -lt $count; $i++) {
                $uid = New-FakeUniqueId $State; $created += $uid
                $from = $points[$i]; $to = $points[($i + 1) % $points.Count]
                Add-FakeElement $State $uid 'room_separator' @{ Level = [string]$a.level; Loop = $(if ($closed -and $i -eq 0) { $points } else { $null }) }
                $length += [Math]::Sqrt([Math]::Pow([double]$to[0] - [double]$from[0], 2) + [Math]::Pow([double]$to[1] - [double]$from[1], 2))
                $rows.Add([ordered]@{ unique_id = $uid; start = @($from); end = @($to) })
            }
            if ($State.Faults.ContainsKey('SeparatorLineLost')) { $rows.RemoveAt($rows.Count - 1) }
            $planUid = (Get-FakeCached $State 'plan_view' { New-FakeUniqueId $State })[0]
            [ordered]@{ room_separator = [ordered]@{ level_unique_id = $a.level; elevation_mm = (Get-FakeLevelElevation $State $a.level); plan_view_unique_id = $planUid; closed = $closed; length_mm = $length; lines = $rows.ToArray() } }
        }
        'shaft.create' {
            $uid = New-FakeUniqueId $State; $created = @($uid)
            $outline = @($a.boundary)
            $bottom = Get-FakeArg $a 'base_offset_mm'; $top = Get-FakeArg $a 'top_offset_mm'
            if ($null -eq $bottom -or $State.Faults.ContainsKey('ShaftOffsetsIgnored')) { $bottom = 0 }
            if ($null -eq $top -or $State.Faults.ContainsKey('ShaftOffsetsIgnored')) { $top = 0 }
            Add-FakeElement $State $uid 'shaft' @{ Level = [string]$a.base_level }
            # The floors with every corner of the outline inside lose its area.
            if (!$State.Faults.ContainsKey('ShaftCutsNothing')) {
                foreach ($floor in @($State.Elements.Values | Where-Object { $_.Category -eq 'floor' })) {
                    if (@($outline | Where-Object { !(Test-FakeInside $_ $floor['Outline']) }).Count -eq 0) { $floor['AreaMm2'] = [double]$floor['AreaMm2'] - (Get-FakeArea $outline) }
                }
            }
            $height = (Get-FakeLevelElevation $State $a.top_level) + [double]$top - (Get-FakeLevelElevation $State $a.base_level) - [double]$bottom
            $edges = @(for ($i = 0; $i -lt $outline.Count; $i++) { [ordered]@{ start = @($outline[$i]); end = @($outline[($i + 1) % $outline.Count]) } })
            [ordered]@{ shaft = [ordered]@{ unique_id = $uid; base_level_unique_id = $a.base_level; top_level_unique_id = $a.top_level; base_offset_mm = $bottom; top_offset_mm = $top; height_mm = $height; area_mm2 = (Get-FakeArea $outline); edges = $edges } }
        }
        # --- catalogue v2 ---
        'query.roof_types' { [ordered]@{ roof_types = (Get-FakeCached $State 'roof_types' { [ordered]@{ name = 'Generic - 400mm'; unique_id = (New-FakeUniqueId $State); width_mm = 400 } }) } }
        'roof.create_footprint' {
            $uid = New-FakeUniqueId $State; $created = @($uid)
            $boundary = @($a.boundary)
            $slope = Get-FakeArg $a 'slope_deg'
            if ($null -ne $slope -and $State.Faults.ContainsKey('RoofSlopeOff')) { $slope = [double]$slope + 5 }
            $offset = Get-FakeArg $a 'base_offset_mm'
            if ($null -eq $offset) { $offset = 0 }
            Add-FakeElement $State $uid 'roof' @{ Level = [string]$a.level }
            $edges = @(foreach ($vertex in $boundary) { [ordered]@{ defines_slope = ($null -ne $slope); slope_deg = $slope } })
            [ordered]@{ roof = [ordered]@{ unique_id = $uid; level_unique_id = $a.level; type_unique_id = $a.type; base_offset_mm = $offset; edges = $edges; slope_parameter_deg = $slope; loops = 1; footprint = $boundary; area_mm2 = (Get-FakeArea $boundary) } }
        }
        'stair.create' {
            $uid = New-FakeUniqueId $State; $railing = New-FakeUniqueId $State; $created = @($uid, $railing)
            Add-FakeElement $State $uid 'stair' @{ Level = [string]$a.base_level }
            Add-FakeElement $State $railing 'railing' @{ Host = $uid }
            [ordered]@{ stairs = [ordered]@{ unique_id = $uid; base_level_unique_id = $a.base_level; top_level_unique_id = $a.top_level; run_widths_mm = @($a.width_mm); risers = 23; desired_risers = 23; run = [ordered]@{ start = $a.run.start; end = $a.run.end }; railing_unique_ids = @($railing) } }
        }
        'curtain_wall.create' {
            $uid = New-FakeUniqueId $State
            $start = @($a.curve.start); $end = @($a.curve.end)
            $length = [Math]::Sqrt(([double]$end[0] - [double]$start[0]) * ([double]$end[0] - [double]$start[0]) + ([double]$end[1] - [double]$start[1]) * ([double]$end[1] - [double]$start[1]))
            $grid = Get-FakeArg $a 'grid'
            $vertical = 0; $horizontal = 0
            $verticalSpacing = Get-FakeArg $grid 'vertical_spacing_mm'
            $horizontalSpacing = Get-FakeArg $grid 'horizontal_spacing_mm'
            if ($null -ne $verticalSpacing) { $vertical = [int][Math]::Floor(($length - 1.2) / [double]$verticalSpacing) }
            if ($null -ne $horizontalSpacing) { $horizontal = [int][Math]::Floor(([double]$a.height_mm - 1.2) / [double]$horizontalSpacing) }
            $lines = @(for ($i = 0; $i -lt $vertical + $horizontal; $i++) { New-FakeUniqueId $State })
            $created = @($uid) + $lines
            Add-FakeElement $State $uid 'wall' @{ Kind = 'Curtain'; Curve = 'line'; Start = $start; End = $end; Level = [string]$a.level; Type = [string]$a.type; HeightMm = [double]$a.height_mm }
            [ordered]@{ wall = [ordered]@{ unique_id = $uid; level_unique_id = $a.level; type_unique_id = $a.type; curve = [ordered]@{ kind = 'line'; start = $start; end = $end; length_mm = $length }; height_mm = $a.height_mm; base_offset_mm = 0; structural = $false }
                curtain_grid = [ordered]@{ vertical_lines = $vertical; horizontal_lines = $horizontal; added_grid_line_unique_ids = $lines; panels = ($vertical + 1) * ($horizontal + 1); mullions = 0 } }
        }
        'floor.create_opening' {
            $hostUid = [string]$a.host_floor_uid
            if (!$State.Elements.Contains($hostUid)) { return ConvertTo-FakeResponseJson (New-FakeMissing 'args.host_floor_uid' $hostUid) }
            $uid = New-FakeUniqueId $State; $created = @($uid)
            Add-FakeElement $State $uid 'floor_opening' @{ Host = $hostUid }
            $profile = @($a.profile)
            [ordered]@{ floor_opening = [ordered]@{ unique_id = $uid; host_floor_unique_id = $hostUid; rect_boundary = $false; profile = $profile; area_mm2 = (Get-FakeArea $profile) } }
        }
        # --- views ---
        'query.view_family_types' {
            $names = @{ floor_plan = 'FloorPlan'; ceiling_plan = 'CeilingPlan'; section = 'Section'; three_d = 'ThreeDimensional' }
            $rows = Get-FakeCached $State 'view_family_types' { foreach ($family in @('FloorPlan', 'CeilingPlan', 'Section', 'ThreeDimensional') + @(if (!$State.Faults.ContainsKey('NoElevationTypes')) { 'Elevation' }) + @('Drafting') + @(if (!$State.Faults.ContainsKey('NoDetailTypes')) { 'Detail' })) { [ordered]@{ name = "Fake $family"; unique_id = (New-FakeUniqueId $State); view_family = $family; is_default = $true } } }
            $family = Get-FakeArg $a 'family'
            $wanted = if ($null -ne $family) { $names[[string]$family] } else { $null }
            [ordered]@{ view_family_types = @($rows | Where-Object { $null -eq $wanted -or $_.view_family -eq $wanted }) }
        }
        'query.view_templates' { [ordered]@{ view_templates = @() } }
        { $_ -in 'view.create_plan', 'view.create_section', 'view.create_3d' } {
            $uid = New-FakeUniqueId $State; $created = @($uid)
            $name = Get-FakeArg $a 'name'
            if (!$name) { $name = "Fake view $uid" }
            $viewType = switch ($command) { 'view.create_plan' { if ($a.kind -eq 'ceiling_plan') { 'CeilingPlan' } else { 'FloorPlan' } } 'view.create_section' { 'Section' } default { 'ThreeD' } }
            $type = New-FakeUniqueId $State
            Add-FakeElement $State $uid 'view' @{ ViewType = $viewType; Title = $name; ViewFamilyType = $type; ViewLevel = (Get-FakeArg $a 'level'); Line = $(if ($command -eq 'view.create_section') { $a.line } else { $null }) }
            # P4-11: a section's plan marker (its viewer), deleted with the section like Revit's; not in created.
            if ($command -eq 'view.create_section') { Add-FakeElement $State (New-FakeUniqueId $State) 'viewer' @{ References = @($uid) } }
            $view = [ordered]@{ unique_id = $uid; name = $name; view_type = $viewType; type_unique_id = $type; scale = 100; view_template_unique_id = $null; level_unique_id = (Get-FakeArg $a 'level') }
            if ($command -eq 'view.create_section') {
                $s = @($a.line.start); $e = @($a.line.end)
                $dx = [double]$e[0] - [double]$s[0]; $dy = [double]$e[1] - [double]$s[1]; $length = [Math]::Sqrt($dx * $dx + $dy * $dy)
                $ux = $dx / $length; $uy = $dy / $length
                $view['section'] = [ordered]@{ right_direction = @($ux, $uy, 0); up_direction = @(0, 0, 1); view_direction = @($uy, (0 - $ux), 0); origin = @($s[0], $s[1], $a.bottom_elevation_mm); crop_min = @($e[0], $e[1], $a.top_elevation_mm); crop_max = @($s[0], $s[1], $a.bottom_elevation_mm); far_clip_mm = $a.depth_mm; crop_box_active = $true }
            }
            if ($command -eq 'view.create_3d') {
                $box = Get-FakeArg $a 'section_box'
                $sectionBox = $null
                if ($null -ne $box) { $sectionBox = [ordered]@{ min = @($box.min); max = @($box.max) } }
                $view['three_d'] = [ordered]@{ perspective = $false; section_box_active = ($null -ne $box); section_box = $sectionBox; forward_direction = @(-0.5774, 0.5774, -0.5774); up_direction = @(-0.4082, 0.4082, 0.8165) }
            }
            [ordered]@{ view = $view }
        }
        # P9-14: the marker is reported by its box in the plan, not centred on the point (its arrows make it asymmetric).
        'view.create_elevation' {
            $toward = @{ north = @(0, -1, 0); east = @(-1, 0, 0); south = @(0, 1, 0); west = @(1, 0, 0) }
            $opposite = @{ north = 'south'; south = 'north'; east = 'west'; west = 'east' }
            $sides = @($a.sides)
            $titles = @($State.Elements.Values | Where-Object { $_.Category -eq 'view' -and $_['ViewType'] -eq 'Elevation' } | ForEach-Object { [string]$_['Title'] })
            for ($i = 0; $i -lt $sides.Count; $i++) {
                $name = Get-FakeArg $sides[$i] 'name'
                if ($name -and $titles -contains [string]$name) { return ConvertTo-FakeResponseJson (New-FakeFailure 'args_invalid' "args.sides[$i].name" "a view or view template named '$name' (ignoring case) already exists") }
            }
            if ($State.Faults.ContainsKey('ElevationSideMismatch')) { return ConvertTo-FakeResponseJson (New-FakeFailure 'elevation_side_mismatch' 'args.sides[0].looking' "the marker looks $($opposite[[string]$sides[0].looking]), not $($sides[0].looking); nothing was created") }
            $type = Get-FakeArg $a 'type'
            if (!$type) {
                $listed = @($State.Cache['view_family_types'] | Where-Object { $_.view_family -eq 'Elevation' })
                if (!$listed.Count) { return ConvertTo-FakeResponseJson (New-FakeFailure 'reference_not_found' 'args.type' 'the document has no Elevation view family type') }
                $type = $listed[0].unique_id
            }
            if ($State.Faults.ContainsKey('ElevationTypeOff')) { $type = New-FakeUniqueId $State }
            $scale = Get-FakeArg $a 'scale'
            if ($null -eq $scale -or $State.Faults.ContainsKey('ElevationScaleIgnored')) { $scale = 100 }
            $markerUid = New-FakeUniqueId $State
            $rows = @(foreach ($side in $sides) {
                $uid = New-FakeUniqueId $State; $created += $uid
                $name = Get-FakeArg $side 'name'
                if (!$name -or $State.Faults.ContainsKey('ElevationNamesIgnored')) { $name = "Elevation $uid" }
                $looking = [string]$side.looking
                if ($State.Faults.ContainsKey('ElevationSidesSwapped') -and $looking -in 'north', 'south') { $looking = $opposite[$looking] }
                Add-FakeElement $State $uid 'view' @{ ViewType = 'Elevation'; Title = $name }
                [ordered]@{ unique_id = $uid; name = $name; view_type = 'Elevation'; type_unique_id = $type; scale = $scale; view_template_unique_id = $null; level_unique_id = $null; looking = $looking; view_direction = $toward[$looking]; up_direction = @(0, 0, 1) }
            })
            $created += $markerUid
            Add-FakeElement $State $markerUid 'elevation_marker' @{}
            $x = [double]$a.point[0]; $y = [double]$a.point[1]
            if ($State.Faults.ContainsKey('ElevationMarkerFixed')) { $x = 100000.0; $y = 1500.0 }
            $marker = [ordered]@{ unique_id = $markerUid; point = @(($x + 100), ($y + 50)); point_source = 'plan_box'; box_min = @(($x - 500), ($y - 600)); box_max = @(($x + 700), ($y + 700)) }
            [ordered]@{ elevation = [ordered]@{ level_unique_id = $a.level; plan_view_unique_id = (Get-FakeCached $State 'plan_view' { New-FakeUniqueId $State })[0]; marker = $marker; views = $rows } }
        }
        # P9-15: the source by UniqueId, name or kind: name; only a 3D view refuses a mode (as_dependent), as in Revit's menu.
        'view.duplicate' {
            $kinds = @{ FloorPlan = 'floor_plan'; CeilingPlan = 'ceiling_plan'; Section = 'section'; Elevation = 'elevation'; ThreeD = '3d' }
            $reference = [string]$a.view
            $hit = @($State.Elements.Values | Where-Object { $_.Category -eq 'view' -and ($_.UniqueId -eq $reference -or $_['Title'] -ceq $reference -or "$($kinds[[string]$_['ViewType']]): $($_['Title'])" -ceq $reference) })
            if ($hit.Count -ne 1) { return ConvertTo-FakeResponseJson (New-FakeMissing 'args.view' $reference) }
            $source = $hit[0]; $mode = [string]$a.mode; $viewType = [string]$source['ViewType']
            if ($viewType -eq 'ThreeD' -and $mode -eq 'as_dependent' -and !$State.Faults.ContainsKey('DuplicateModeUnchecked')) { return ConvertTo-FakeResponseJson (New-FakeFailure 'view_duplicate_mode_not_allowed' 'args.mode' "Revit does not allow as_dependent for 3d: $($source['Title']); it allows duplicate, with_detailing") }
            $name = Get-FakeArg $a 'name'
            if ($name -and @($State.Elements.Values | Where-Object { $_.Category -eq 'view' -and $_['ViewType'] -eq $viewType } | ForEach-Object { [string]$_['Title'] }) -contains [string]$name) { return ConvertTo-FakeResponseJson (New-FakeFailure 'args_invalid' 'args.name' "a view or view template named '$name' (ignoring case) already exists") }
            $uid = New-FakeUniqueId $State; $created = @($uid)
            if (!$name -or $State.Faults.ContainsKey('DuplicateNamesIgnored')) { $name = "$($source['Title']) Copy $uid" }
            $annotations = @($State.Elements.Values | Where-Object { $_.Category -in 'dimension', 'tag' -and $_['View'] -eq $source.UniqueId })
            $copied = 0
            if (($mode -eq 'with_detailing' -and !$State.Faults.ContainsKey('DuplicateAnnotationsLost')) -or $State.Faults.ContainsKey('DuplicateAnnotationsKept')) { $copied = $annotations.Count }
            $primary = if (($mode -eq 'as_dependent' -and !$State.Faults.ContainsKey('DuplicateNotDependent')) -or $State.Faults.ContainsKey('DuplicateAlwaysDependent')) { $source.UniqueId } else { $null }
            Add-FakeElement $State $uid 'view' @{ ViewType = $viewType; Title = $name; ViewFamilyType = $source['ViewFamilyType']; ViewLevel = $source['ViewLevel'] }
            if ($State.Faults.ContainsKey('DuplicateAlwaysPlan')) { $viewType = 'FloorPlan' }
            [ordered]@{ view = [ordered]@{ unique_id = $uid; name = $name; view_type = $viewType; type_unique_id = $source['ViewFamilyType']; scale = 100; view_template_unique_id = $null; level_unique_id = $source['ViewLevel']; source_view_unique_id = $source.UniqueId; primary_view_unique_id = $primary; annotations = $copied; source_annotations = $annotations.Count } }
        }
        # --- P9-18 drafting views: the listed Drafting type unless one is given; names unique among drafting views. ---
        'view.create_drafting' {
            $name = [string]$a.name
            if (@($State.Elements.Values | Where-Object { $_.Category -eq 'view' -and $_['ViewType'] -eq 'DraftingView' } | ForEach-Object { [string]$_['Title'] }) -contains $name) { return ConvertTo-FakeResponseJson (New-FakeFailure 'args_invalid' 'args.name' "a view or view template named '$name' (ignoring case) already exists") }
            $type = Get-FakeArg $a 'type'
            if (!$type) { $type = @(Get-FakeCached $State 'drafting_type' { New-FakeUniqueId $State })[0] }
            $scale = Get-FakeArg $a 'scale'
            if ($null -eq $scale -or $State.Faults.ContainsKey('DraftingScaleIgnored')) { $scale = 100 }
            $uid = New-FakeUniqueId $State; $created = @($uid)
            Add-FakeElement $State $uid 'view' @{ ViewType = 'DraftingView'; Title = $name; ViewFamilyType = $type }
            [ordered]@{ view = [ordered]@{ unique_id = $uid; name = $name; view_type = 'DraftingView'; type_unique_id = $type; scale = $scale; view_template_unique_id = $null; level_unique_id = $null } }
        }
        # --- P9-18 callouts of plans and sections: the parent by UniqueId, name or kind: name. ---
        'view.create_callout' {
            $kinds = @{ FloorPlan = 'floor_plan'; CeilingPlan = 'ceiling_plan'; Section = 'section'; Elevation = 'elevation'; ThreeD = '3d'; DraftingView = 'drafting' }
            $reference = [string]$a.parent
            $hit = @($State.Elements.Values | Where-Object { $_.Category -eq 'view' -and ($_.UniqueId -eq $reference -or $_['Title'] -ceq $reference -or "$($kinds[[string]$_['ViewType']]): $($_['Title'])" -ceq $reference) })
            if ($hit.Count -ne 1) { return ConvertTo-FakeResponseJson (New-FakeMissing 'args.parent' $reference) }
            $parent = $hit[0]; $parentType = [string]$parent['ViewType']
            if ($parentType -notin 'FloorPlan', 'CeilingPlan', 'Section' -and !$State.Faults.ContainsKey('CalloutParentUnchecked')) { return ConvertTo-FakeResponseJson (New-FakeFailure 'view_cannot_hold_callout' 'args.parent' "a $parentType view takes no callout from this command; pick a floor plan, ceiling plan or section") }
            $flat = $parentType -ne 'Section'
            $corners = @(foreach ($corner in @($a.rectangle)) { , @($corner | ForEach-Object { [double]$_ }) })
            for ($i = 0; $i -lt 2; $i++) {
                if (($corners[$i].Count -eq 2) -ne $flat) { return ConvertTo-FakeResponseJson (New-FakeFailure 'point_not_mapped_in_view' "args.rectangle[$i]" $(if ($flat) { 'this view is seen from above: give [x, y]' } else { "this view is not seen from above: give [x, y, z], z as a level's project elevation" })) }
                if (!$flat -and !$State.Faults.ContainsKey('CalloutNotProjected')) {
                    $p = $corners[$i]
                    $s0 = @($parent['Line'].start | ForEach-Object { [double]$_ }); $e0 = @($parent['Line'].end | ForEach-Object { [double]$_ })
                    $along = (($p[0] - $s0[0]) * ($e0[0] - $s0[0]) + ($p[1] - $s0[1]) * ($e0[1] - $s0[1])) / (($e0[0] - $s0[0]) * ($e0[0] - $s0[0]) + ($e0[1] - $s0[1]) * ($e0[1] - $s0[1]))
                    $corners[$i] = @(($s0[0] + $along * ($e0[0] - $s0[0])), ($s0[1] + $along * ($e0[1] - $s0[1])), $p[2])
                }
            }
            $low = @(for ($k = 0; $k -lt $corners[0].Count; $k++) { [Math]::Min($corners[0][$k], $corners[1][$k]) })
            $high = @(for ($k = 0; $k -lt $corners[0].Count; $k++) { [Math]::Max($corners[0][$k], $corners[1][$k]) })
            if ($State.Faults.ContainsKey('CalloutCropOff')) { $low[0] += 10; $high[0] += 10 }
            $type = Get-FakeArg $a 'type'
            $viewType = $parentType
            if ($type) {
                $row = @($State.Cache['view_family_types'] | Where-Object { $_.unique_id -eq $type })
                if (!$row.Count) { return ConvertTo-FakeResponseJson (New-FakeFailure 'reference_not_found' 'args.type' "no view family type named $type") }
                if ($row[0].view_family -eq 'Detail') { $viewType = 'Detail' }
                elseif ($row[0].view_family -ne $parentType) { return ConvertTo-FakeResponseJson (New-FakeFailure 'args_invalid' 'args.type' "view family type '$($row[0].name)' is a $($row[0].view_family) type; a callout of a $parentType view takes a Detail type or a $parentType type") }
            }
            else { $type = $parent['ViewFamilyType'] }
            $name = Get-FakeArg $a 'name'
            if ($name -and @($State.Elements.Values | Where-Object { $_.Category -eq 'view' -and $_['ViewType'] -eq $viewType } | ForEach-Object { [string]$_['Title'] }) -contains [string]$name) { return ConvertTo-FakeResponseJson (New-FakeFailure 'args_invalid' 'args.name' "a view or view template named '$name' (ignoring case) already exists") }
            $uid = New-FakeUniqueId $State; $created = @($uid)
            if (!$name) { $name = "Callout of $($parent['Title']) $uid" }
            $scale = Get-FakeArg $a 'scale'
            if ($null -eq $scale) { $scale = 50 }
            Add-FakeElement $State $uid 'view' @{ ViewType = $viewType; Title = $name; ViewFamilyType = $type; ViewLevel = $parent['ViewLevel'] }
            if ($State.Faults.ContainsKey('CalloutDetailAsSection') -and $viewType -eq 'Detail') { $viewType = 'Section' }
            $parentName = if ($State.Faults.ContainsKey('CalloutParentOff')) { 'Otra vista' } else { [string]$parent['Title'] }
            [ordered]@{ view = [ordered]@{ unique_id = $uid; name = $name; view_type = $viewType; type_unique_id = $type; scale = $scale; view_template_unique_id = $null; level_unique_id = $(if ($viewType -in 'FloorPlan', 'CeilingPlan') { $parent['ViewLevel'] } else { $null }); parent_view_unique_id = $parent.UniqueId; parent_view_name = $parentName; crop_box_active = $true; crop_min = $low; crop_max = $high } }
        }
        # --- P9-19 slab edges: a listed slab edge type by UniqueId or Family: Type; a floor type by UniqueId is refused as such. ---
        'slab_edge.create' {
            $types = @(if ($State.Cache.Contains('symbols:slab_edge')) { $State.Cache['symbols:slab_edge'] })
            $reference = [string]$a.type
            $typeRow = @($types | Where-Object { $_.unique_id -eq $reference -or $_.reference -ceq $reference -or $_.type -ceq $reference })
            if (!$typeRow.Count) {
                $floorTypes = @(if ($State.Cache.Contains('floor_types')) { $State.Cache['floor_types'] })
                if (@($floorTypes | Where-Object { $_.unique_id -eq $reference }).Count) { return ConvertTo-FakeResponseJson (New-FakeFailure 'type_not_slab_edge' 'args.type' "'$reference' is a Floors type, not a slab edge type; pick one from revit_query_family_symbols with category slab_edge") }
                return ConvertTo-FakeResponseJson (New-FakeFailure 'reference_not_found' 'args.type' "no slab edge type named $reference")
            }
            $edges = @($a.edges)
            $read = [Collections.Generic.List[object]]::new()
            $floors = [Collections.Generic.List[string]]::new()
            for ($i = 0; $i -lt $edges.Count; $i++) {
                $item = $edges[$i]; $field = "args.edges[$i]"
                $uid = [string]$item.floor_uid
                if (!$State.Elements.Contains($uid)) { return ConvertTo-FakeResponseJson (New-FakeMissing "$field.floor_uid" $uid) }
                $element = $State.Elements[$uid]
                $index = Get-FakeArg $item 'index'
                if ($element.Category -ne 'floor') {
                    if (!$State.Faults.ContainsKey('SlabEdgeUnchecked')) { return ConvertTo-FakeResponseJson (New-FakeFailure 'edge_not_floor_top_edge' "$field.floor_uid" "the element is a $(if ($element.Category -eq 'wall') { 'Wall (Walls)' } else { [string]$element.Category }), not a floor; a slab edge runs along the top edges of floors") }
                    # P9-41: this non-floor index_note exists only in the fake (the add-in refuses a non-floor edge); it is
                    # reached only under SlabEdgeUnchecked.
                    $read.Add([ordered]@{ floor_unique_id = $uid; index = $index; index_note = $(if ($null -eq $index) { 'the element is not a floor, so it has no sketch edges to number' } else { $null }); start = @(0.0, 0.0, 0.0); end = @(1000.0, 0.0, 0.0) })
                    if (!$floors.Contains($uid)) { $floors.Add($uid) }
                    continue
                }
                $outline = @($element['Outline']); $n = $outline.Count
                $z = Get-FakeLevelElevation $State $element['Level']
                $found = $null
                if ($null -ne $index) {
                    $k = [int]$index
                    if ($State.Faults.ContainsKey('SlabEdgeIndexShifted')) { $k = ($k + 1) % $n }
                    if ([int]$index -ge $n) { return ConvertTo-FakeResponseJson (New-FakeFailure 'edge_not_floor_top_edge' "$field.index" "the floor's boundary has $n edges (index 0 to $($n - 1))") }
                    $found = $k
                }
                else {
                    $p = @($item.line)
                    for ($k = 0; $k -lt $n; $k++) {
                        $s0 = $outline[$k]; $e0 = $outline[($k + 1) % $n]
                        $near = { param($u, $v) [Math]::Sqrt([Math]::Pow([double]$u[0] - [double]$v[0], 2) + [Math]::Pow([double]$u[1] - [double]$v[1], 2)) -le 1 }
                        if (((& $near $p[0] $s0) -and (& $near $p[1] $e0)) -or ((& $near $p[0] $e0) -and (& $near $p[1] $s0))) { $found = $k; break }
                    }
                    if ($null -eq $found) {
                        if (!$State.Faults.ContainsKey('SlabEdgeUnchecked')) { return ConvertTo-FakeResponseJson (New-FakeFailure 'edge_not_floor_top_edge' "$field.line" "no straight top edge of the floor runs from ($($p[0][0]), $($p[0][1])) to ($($p[1][0]), $($p[1][1])) in plan (each end within 1 mm, either way)") }
                        $read.Add([ordered]@{ floor_unique_id = $uid; index = $null; index_note = "the edge does not run end to end (each end within 1 mm) along a straight edge of the floor's boundary, whose edges alone are numbered; a join or cut may have changed it"; start = @([double]$p[0][0], [double]$p[0][1], $z); end = @([double]$p[1][0], [double]$p[1][1], $z) })
                        if (!$floors.Contains($uid)) { $floors.Add($uid) }
                        continue
                    }
                }
                $s0 = $outline[$found]; $e0 = $outline[($found + 1) % $n]
                foreach ($earlier in $read) { if ($earlier.floor_unique_id -eq $uid -and $earlier.index -eq $found) { return ConvertTo-FakeResponseJson (New-FakeFailure 'args_invalid' $field "the same top edge as an earlier edge; name each edge once") } }
                $read.Add([ordered]@{ floor_unique_id = $uid; index = $found; index_note = $null; start = @([double]$s0[0], [double]$s0[1], $z); end = @([double]$e0[0], [double]$e0[1], $z) })
                if (!$floors.Contains($uid)) { $floors.Add($uid) }
            }
            $typeUid = $typeRow[0].unique_id
            if ($State.Faults.ContainsKey('SlabEdgeTypeOff')) { $typeUid = @($types | Where-Object { $_.unique_id -ne $typeRow[0].unique_id })[0].unique_id }
            $vertical = Get-FakeArg $a 'vertical_offset_mm'; $horizontal = Get-FakeArg $a 'horizontal_offset_mm'
            if ($null -eq $vertical -or $State.Faults.ContainsKey('SlabEdgeOffsetIgnored')) { $vertical = 0 }
            if ($null -eq $horizontal -or $State.Faults.ContainsKey('SlabEdgeOffsetIgnored')) { $horizontal = 0 }
            $hosts = if ($State.Faults.ContainsKey('SlabEdgeHostOff')) { @() } else { @($floors) }
            $uid = New-FakeUniqueId $State; $created = @($uid)
            Add-FakeElement $State $uid 'slab_edge' @{ Type = $typeUid }
            [ordered]@{ slab_edge = [ordered]@{ unique_id = $uid; type_unique_id = $typeUid; host_floor_unique_ids = $hosts; vertical_offset_mm = $vertical; horizontal_offset_mm = $horizontal; edges = @($read); box_min = $null; box_max = $null } }
        }
        # --- P9-80 wall openings: the host must be a straight, non-curtain wall of the element table; the box (u along the
        # wall from its start, z above its base) must lie within its length and height; read back as asked. ---
        'wall_opening.create' {
            $wallUid = [string]$a.wall_uid
            if (!$State.Elements.Contains($wallUid)) { return ConvertTo-FakeResponseJson (New-FakeMissing 'args.wall_uid' $wallUid) }
            $hostWall = $State.Elements[$wallUid]
            $unchecked = $State.Faults.ContainsKey('WallOpeningUnchecked')
            if (!$unchecked) {
                if ($hostWall.Category -ne 'wall') { return ConvertTo-FakeResponseJson (New-FakeFailure 'host_not_wall' 'args.wall_uid' "the element is a $(if ($hostWall.Category -eq 'floor') { 'Floor (Floors)' } else { [string]$hostWall.Category }), not a wall; wall_opening.create cuts openings in straight walls only") }
                if ([string]$hostWall['Kind'] -eq 'Curtain') { return ConvertTo-FakeResponseJson (New-FakeFailure 'host_not_wall' 'args.wall_uid' 'the wall is a curtain wall, which takes no wall opening (change a panel to an empty panel or a door panel instead)') }
                if ([string]$hostWall['Curve'] -ne 'line') { return ConvertTo-FakeResponseJson (New-FakeFailure 'host_wall_curved' 'args.wall_uid' 'the wall is curved (its location line is not a straight line); wall_opening.create cuts openings in straight walls only') }
            }
            $wallLength = 0.0
            if ($hostWall.Category -eq 'wall' -and [string]$hostWall['Curve'] -eq 'line') { $wallFrom = @($hostWall['Start']); $wallTo = @($hostWall['End']); $wallLength = [Math]::Sqrt([Math]::Pow([double]$wallTo[0] - [double]$wallFrom[0], 2) + [Math]::Pow([double]$wallTo[1] - [double]$wallFrom[1], 2)) }
            $wallHeight = if ($hostWall.Category -eq 'wall') { [double]$hostWall['HeightMm'] } else { 0.0 }
            $u0 = [double]$a.offset_mm; $u1 = $u0 + [double]$a.width_mm; $z0 = [double]$a.bottom_mm; $z1 = [double]$a.top_mm
            if (!$unchecked) {
                if ($u1 -gt $wallLength + 1e-6) { return ConvertTo-FakeResponseJson (New-FakeFailure 'opening_outside_wall' $(if ($u0 -ge $wallLength) { 'args.offset_mm' } else { 'args.width_mm' }) "the opening runs along the wall from $u0 to $u1 mm, past the wall's length $wallLength mm (its location line); move it or make it narrower") }
                if ($z1 -gt $wallHeight + 1e-6) { return ConvertTo-FakeResponseJson (New-FakeFailure 'opening_outside_wall' 'args.top_mm' "the opening's top $z1 mm is above the wall's height $wallHeight mm (above its base: base level plus Base Offset); lower it or make it shorter") }
            }
            if ($State.Faults.ContainsKey('WallOpeningShifted')) { $u0 += 5; $u1 += 5 }
            if ($State.Faults.ContainsKey('WallOpeningTopIgnored')) { $z1 = $wallHeight }
            $uid = New-FakeUniqueId $State; $created = @($uid); $modified = @($wallUid)
            Add-FakeElement $State $uid 'wall_opening' @{ Host = $wallUid }
            $hostRead = if ($State.Faults.ContainsKey('WallOpeningHostOff')) { $null } else { $wallUid }
            [ordered]@{ wall_opening = [ordered]@{ unique_id = $uid; host_wall_unique_id = $hostRead; rect_boundary = $true; box_source = 'boundary_rect'; offset_mm = $u0; width_mm = $u1 - $u0; bottom_mm = $z0; top_mm = $z1; wall_length_mm = $wallLength; wall_height_mm = $wallHeight } }
        }
        # --- P9-81 wall attach: the wall_uid must be a wall of the element table and the target a roof or a floor; the
        # target is then listed among the wall's attachments at that end and read back. ---
        'wall.attach' {
            $wallUid = [string]$a.wall_uid; $targetUid = [string]$a.target_uid; $location = [string]$a.location
            if (!$State.Elements.Contains($wallUid)) { return ConvertTo-FakeResponseJson (New-FakeMissing 'args.wall_uid' $wallUid) }
            if (!$State.Elements.Contains($targetUid)) { return ConvertTo-FakeResponseJson (New-FakeMissing 'args.target_uid' $targetUid) }
            $attachWall = $State.Elements[$wallUid]; $attachTarget = $State.Elements[$targetUid]
            if (!$State.Faults.ContainsKey('WallAttachUnchecked')) {
                if ($attachWall.Category -ne 'wall') { return ConvertTo-FakeResponseJson (New-FakeFailure 'attach_not_wall' 'args.wall_uid' "the element is a $(if ($attachWall.Category -eq 'floor') { 'Floor (Floors)' } else { [string]$attachWall.Category }), not a wall; wall.attach attaches the top or base of a wall") }
                if ($attachTarget.Category -notin 'roof', 'floor') { return ConvertTo-FakeResponseJson (New-FakeFailure 'target_not_roof_or_floor' 'args.target_uid' "the element $targetUid is a $(if ($attachTarget.Category -eq 'wall') { 'Wall (Walls)' } else { [string]$attachTarget.Category }), neither a roof nor a floor; a wall attaches to a roof or a floor") }
            }
            if ($State.Faults.ContainsKey('WallAttachApiMissing')) { return ConvertTo-FakeResponseJson (New-FakeFailure 'attach_api_unavailable' $null 'this Revit has no Wall.AddAttachment (Wall.AddAttachment exists from Revit 2025.3); nothing was changed') }
            $member = if ($location -eq 'top') { 'AttachedTop' } else { 'AttachedBase' }
            $attachments = [Collections.Generic.List[string]]::new()
            if ($attachWall.Contains($member)) { foreach ($id in @($attachWall[$member])) { $attachments.Add([string]$id) } }
            if (!$attachments.Contains($targetUid)) { $attachments.Add($targetUid) }
            $attachWall[$member] = @($attachments)
            $read = @(if (!$State.Faults.ContainsKey('WallAttachTargetOff')) { $attachments | ForEach-Object { [string]$_ } })
            if ($State.Faults.ContainsKey('WallAttachWrongEnd')) { $location = if ($location -eq 'top') { 'base' } else { 'top' } }
            $created = @(); $modified = @($wallUid)
            [ordered]@{ wall_attach = [ordered]@{ wall_unique_id = $wallUid; target_unique_id = $targetUid; location = $location; attachment_source = 'attachment_ids'; attachment_unique_ids = @($read); attached = ($read.Count -gt 0); target_attached = ($read -contains $targetUid) } }
        }
        # --- P9-82 foundation slabs: the one fake foundation slab type (a fixed UniqueId, so no other element's id moves) by
        # UniqueId or name, or the first when none is asked; an ordinary floor type is refused as such. ---
        'foundation.create_slab' {
            $slabType = [ordered]@{ name = 'Foundation Slab 300mm'; unique_id = ('{0}-{1:x8}' -f $State.Episode, 0xf5ab) }
            $slabTypes = @(if (!$State.Faults.ContainsKey('NoFoundationSlabTypes')) { $slabType })
            $asked = Get-FakeArg $a 'type'
            $floorTypes = @(Get-FakeCached $State 'floor_types' { [ordered]@{ name = 'Generic 150mm'; unique_id = (New-FakeUniqueId $State); width_mm = 150 } })
            $askedFloor = $null -ne $asked -and @($floorTypes | Where-Object { [string]$_.unique_id -eq [string]$asked -or [string]$_.name -ceq [string]$asked }).Count -gt 0
            $askedSlab = $null -ne $asked -and @($slabTypes | Where-Object { [string]$_.unique_id -eq [string]$asked -or [string]$_.name -ceq [string]$asked }).Count -gt 0
            $typeUid = $null; $typeName = $null
            if ($askedFloor -and !$askedSlab -and $State.Faults.ContainsKey('FoundationSlabUnchecked')) { $chosen = @($floorTypes | Where-Object { [string]$_.unique_id -eq [string]$asked -or [string]$_.name -ceq [string]$asked })[0]; $typeUid = [string]$chosen.unique_id; $typeName = [string]$chosen.name }
            else {
                if ($askedFloor -and !$askedSlab) { return ConvertTo-FakeResponseJson (New-FakeFailure 'type_not_foundation_slab' 'args.type' "'$asked' is a floor type, not a foundation slab type; foundation slab types: $(@($slabTypes | ForEach-Object { $_.name }) -join ', ')") }
                if ($slabTypes.Count -eq 0) { return ConvertTo-FakeResponseJson (New-FakeFailure 'foundation_slab_type_missing' 'args.type' 'this document has no foundation slab type (a floor type whose Foundation Slab flag is set); nothing was changed') }
                if ($null -ne $asked -and !$askedSlab) { return ConvertTo-FakeResponseJson (New-FakeFailure 'reference_not_found' 'args.type' "no foundation slab type named $asked") }
                $typeUid = [string]$slabType.unique_id; $typeName = [string]$slabType.name
            }
            $uid = New-FakeUniqueId $State; $created = @($uid)
            $slabArea = Get-FakeArea $a.boundary
            Add-FakeElement $State $uid 'foundation_slab' @{ Level = [string]$a.level; Outline = @($a.boundary); AreaMm2 = $slabArea }
            $slabOffset = Get-FakeArg $a 'height_offset_mm'
            if ($null -eq $slabOffset -or $State.Faults.ContainsKey('FoundationSlabOffsetIgnored')) { $slabOffset = 0 }
            [ordered]@{ foundation_slab = [ordered]@{ unique_id = $uid; level_unique_id = $a.level; type_unique_id = $typeUid; type_name = $typeName; is_foundation_slab = (!$State.Faults.ContainsKey('FoundationSlabNotFoundation') -and !$askedFloor); area_mm2 = $slabArea; height_offset_mm = $slabOffset } }
        }
        # --- P9-20 railings: a listed railing type by UniqueId or Family: Type; a floor type by UniqueId is refused as such; a
        # host must be a floor. The path is read back as asked (lines, centre arcs with their midpoint). ---
        'railing.create' {
            $types = @(if ($State.Cache.Contains('symbols:railing')) { $State.Cache['symbols:railing'] })
            $reference = [string]$a.type
            $typeRow = @($types | Where-Object { $_.unique_id -eq $reference -or $_.reference -ceq $reference -or $_.type -ceq $reference })
            $unchecked = $State.Faults.ContainsKey('RailingUnchecked')
            if (!$typeRow.Count) {
                $floorTypes = @(if ($State.Cache.Contains('floor_types')) { $State.Cache['floor_types'] })
                $isFloorType = @($floorTypes | Where-Object { $_.unique_id -eq $reference }).Count -gt 0
                if ($isFloorType -and !$unchecked) { return ConvertTo-FakeResponseJson (New-FakeFailure 'type_not_railing' 'args.type' "'$reference' is a Floors type, not a railing type; pick one from revit_query_family_symbols with category railing") }
                if (!$isFloorType) { return ConvertTo-FakeResponseJson (New-FakeFailure 'reference_not_found' 'args.type' "no railing type named $reference") }
            }
            $hostUid = Get-FakeArg $a 'host_floor_uid'
            if ($null -ne $hostUid) {
                $hostUid = [string]$hostUid
                if (!$State.Elements.Contains($hostUid)) { return ConvertTo-FakeResponseJson (New-FakeMissing 'args.host_floor_uid' $hostUid) }
                $hostElement = $State.Elements[$hostUid]
                if ($hostElement.Category -ne 'floor' -and !$unchecked) { return ConvertTo-FakeResponseJson (New-FakeFailure 'host_not_floor' 'args.host_floor_uid' "the element $hostUid is a $(if ($hostElement.Category -eq 'wall') { 'Wall (Walls)' } else { [string]$hostElement.Category }), not a floor; host_floor_uid takes a floor") }
                if ($hostElement.Category -eq 'floor' -and [string]$hostElement['Level'] -ne [string]$a.level -and !$unchecked) { return ConvertTo-FakeResponseJson (New-FakeFailure 'host_level_mismatch' 'args.host_floor_uid' "the floor $hostUid is on level $($hostElement['Level']), not on the railing's level $($a.level); host_floor_uid takes a floor on args.level") }
            }
            $shift = if ($State.Faults.ContainsKey('RailingPathOff')) { 1.0 } else { 0.0 }
            $read = [Collections.Generic.List[object]]::new()
            foreach ($segment in @($a.path)) {
                if ([string]$segment.kind -eq 'line') {
                    $p = @($segment.start); $q = @($segment.end)
                    $read.Add([ordered]@{ kind = 'line'; start = @(([double]$p[0] + $shift), [double]$p[1]); end = @(([double]$q[0] + $shift), [double]$q[1]) })
                    continue
                }
                $c = @($segment.center); $radius = [double]$segment.radius_mm
                $a0 = [double]$segment.start_angle_deg * [Math]::PI / 180; $a1 = [double]$segment.end_angle_deg * [Math]::PI / 180; $am = ($a0 + $a1) / 2
                $at = { param($angle) @(([double]$c[0] + $radius * [Math]::Cos($angle) + $shift), ([double]$c[1] + $radius * [Math]::Sin($angle))) }
                $read.Add([ordered]@{ kind = 'arc'; start = (& $at $a0); end = (& $at $a1); mid = (& $at $am); center = @(([double]$c[0] + $shift), [double]$c[1]); radius_mm = $radius })
            }
            $reversedPath = $State.Faults.ContainsKey('RailingPathReversed') -or $State.Faults.ContainsKey('RailingPathReversedUnflipped')
            if ($reversedPath) {
                $back = [Collections.Generic.List[object]]::new()
                for ($i = $read.Count - 1; $i -ge 0; $i--) {
                    $curve = [ordered]@{}
                    foreach ($entry in $read[$i].GetEnumerator()) { $curve[$entry.Key] = $entry.Value }
                    $curve['start'] = $read[$i]['end']; $curve['end'] = $read[$i]['start']
                    $back.Add($curve)
                }
                $read = $back
            }
            $first = @($read[0].start); $last = @($read[$read.Count - 1].end)
            $closed = $read.Count -ge 2 -and [Math]::Abs([double]$first[0] - [double]$last[0]) -le 0.5 -and [Math]::Abs([double]$first[1] - [double]$last[1]) -le 0.5
            $typeUid = if ($typeRow.Count) { $typeRow[0].unique_id } else { $reference }
            if ($State.Faults.ContainsKey('RailingTypeOff')) { $typeUid = @($types | Where-Object { $_.unique_id -ne $typeUid })[0].unique_id }
            $offset = Get-FakeArg $a 'base_offset_mm'
            # CommandRulesRailing.WritesOffset: a read-only offset is refused only when one is sent and differs.
            if ($State.Faults.ContainsKey('RailingOffsetReadOnly') -and $null -ne $hostUid -and $null -ne $offset -and [Math]::Abs([double]$offset) -gt 0.01) { return ConvertTo-FakeResponseJson (New-FakeFailure 'transaction_failed' 'args.base_offset_mm' 'the base offset of this railing cannot be set (Revit keeps it read-only at 0 mm)') }
            if ($null -eq $offset -or $State.Faults.ContainsKey('RailingOffsetIgnored')) { $offset = 0 }
            $readHost = if ($State.Faults.ContainsKey('RailingHostOff')) { $null } elseif ($null -eq $hostUid -and $State.Faults.ContainsKey('RailingHostUnrequested')) { [string]$a.level } else { $hostUid }
            $uid = New-FakeUniqueId $State; $created = @($uid)
            Add-FakeElement $State $uid 'railing' @{ Type = $typeUid; Level = [string]$a.level }
            $flipped = ($true -eq (Get-FakeArg $a 'flipped')) -and !$State.Faults.ContainsKey('RailingFlipIgnored')
            if ($State.Faults.ContainsKey('RailingPathReversed')) { $flipped = !$flipped }
            [ordered]@{ railing = [ordered]@{ unique_id = $uid; type_unique_id = $typeUid; level_unique_id = [string]$a.level; base_offset_mm = $offset; host_unique_id = $readHost; flipped = $flipped; path_reversed = $false; closed = $closed; path = @($read) } }
        }
        # --- P9-24 Place on Host: a listed railing type; the host must be a stair (or ramp); two railings, one per side. ---
        'railing.create_on_host' {
            $types = @(if ($State.Cache.Contains('symbols:railing')) { $State.Cache['symbols:railing'] })
            $reference = [string]$a.type
            $unchecked = $State.Faults.ContainsKey('RailingUnchecked')
            $hostUid = [string]$a.host_uid
            if (!$State.Elements.Contains($hostUid)) { return ConvertTo-FakeResponseJson (New-FakeMissing 'args.host_uid' $hostUid) }
            $hostElement = $State.Elements[$hostUid]
            if ($hostElement.Category -notin 'stair', 'ramp' -and !$unchecked) { return ConvertTo-FakeResponseJson (New-FakeFailure 'host_not_stair_or_ramp' 'args.host_uid' "the element $hostUid is a $(if ($hostElement.Category -eq 'floor') { 'Floor (Floors)' } else { [string]$hostElement.Category }), not a stair or ramp; host_uid takes a stair or a ramp") }
            $typeRow = @($types | Where-Object { $_.unique_id -eq $reference -or $_.reference -ceq $reference -or $_.type -ceq $reference })
            if (!$typeRow.Count) { return ConvertTo-FakeResponseJson (New-FakeFailure 'reference_not_found' 'args.type' "no railing type named $reference") }
            $typeUid = $typeRow[0].unique_id
            if ($State.Faults.ContainsKey('RailingTypeOff')) { $typeUid = @($types | Where-Object { $_.unique_id -ne $typeUid })[0].unique_id }
            $existing = @(foreach ($key in @($State.Elements.Keys)) { if ($State.Elements[$key]['Category'] -eq 'railing' -and [string]$State.Elements[$key]['Host'] -eq $hostUid) { $key } })
            if ($existing.Count -and !$unchecked) { return ConvertTo-FakeResponseJson (New-FakeFailure 'host_has_railings' 'args.host_uid' "the stair or ramp $hostUid already has $($existing.Count) railing(s) ($($existing -join ', ')); delete them first (element.delete) to place railings of another type on it") }
            $readHost = if ($State.Faults.ContainsKey('RailingOnHostOff')) { $null } else { $hostUid }
            # P9-30: the position asked (treads when omitted) is read back on every railing, verified; RailingPositionIgnored
            # places (and reads) every railing on the treads whatever was asked, still claiming it verified.
            $position = if ($null -ne (Get-FakeArg $a 'position')) { [string](Get-FakeArg $a 'position') } else { 'treads' }
            $placed = if ($State.Faults.ContainsKey('RailingPositionIgnored')) { 'treads' } else { $position }
            $railings = [Collections.Generic.List[object]]::new()
            $rails = [Collections.Generic.List[object]]::new()
            foreach ($side in 1, 2) {
                $uid = New-FakeUniqueId $State
                Add-FakeElement $State $uid 'railing' @{ Type = $typeUid; Host = $hostUid }
                # P9-33: RailingPositionUnread answers as CommandRulesRailing.PositionEvidence does when Revit gives no value.
                $row = if ($State.Faults.ContainsKey('RailingPositionUnread')) { [ordered]@{ position = $null; position_value = $null; position_verified = $false; position_note = "Revit gives no placement position to read (STAIRS_RAILING_PLACEMENT_POSITION): $position unverified" } }
                else { [ordered]@{ position = $placed; position_value = $null; position_verified = $true; position_note = "read back as $placed" } }
                $railings.Add([ordered]@{ unique_id = $uid; type_unique_id = $typeUid; host_unique_id = $readHost; flipped = $false; path_curves = 1; position = $row.position; position_value = $row.position_value; position_verified = $row.position_verified; position_note = $row.position_note })
                # P9-30: one top rail per railing, re-read hosted by it; RailingRailHostOff reads it hosted by the stair;
                # P9-33: RailingRailHostUnread reads no host railing (null, host_verified false).
                $railHost = if ($State.Faults.ContainsKey('RailingRailHostUnread')) { $null } elseif ($State.Faults.ContainsKey('RailingRailHostOff')) { $hostUid } else { $uid }
                $rails.Add([ordered]@{ unique_id = (New-FakeUniqueId $State); kind = 'top_rail'; host_railing_unique_id = $railHost; host_verified = ($null -ne $railHost -and $railHost -eq $uid) })
            }
            $created = @($railings | ForEach-Object { $_.unique_id })
            if ($State.Faults.ContainsKey('RailingOnHostOverlap')) { $existing = @($existing) + @($created[0]) }
            [ordered]@{ position_requested = $position; position_verified = !$State.Faults.ContainsKey('RailingPositionUnread'); railings = @($railings); existing_railing_unique_ids = @($existing); rails = @($rails) }
        }
        # --- P9-16 detail items: one fixed default type per command; a type is taken by that UniqueId only. ---
        { $_ -in 'text_note.create', 'detail_line.create', 'filled_region.create' } {
            $reference = [string]$a.view
            $hit = @($State.Elements.Values | Where-Object { $_.Category -eq 'view' -and ($_.UniqueId -eq $reference -or $_['Title'] -ceq $reference -or ($_['ViewType'] -eq 'Section' -and "section: $($_['Title'])" -ceq $reference)) })
            if ($hit.Count -ne 1) { return ConvertTo-FakeResponseJson (New-FakeMissing 'args.view' $reference) }
            $flat = $hit[0]['ViewType'] -ne 'Section'
            if ($hit[0]['ViewType'] -eq 'ThreeD' -and !$State.Faults.ContainsKey('DetailViewUnchecked')) { return ConvertTo-FakeResponseJson (New-FakeFailure 'view_cannot_hold_detail_items' 'args.view' 'a ThreeD view takes no detail items from this command; pick a plan, section, elevation, detail or drafting view or legend') }
            $member = switch ($command) { 'text_note.create' { 'point' } 'detail_line.create' { 'points' } default { 'boundary' } }
            $asked = [Collections.Generic.List[object]]::new()
            if ($member -eq 'point') { $asked.Add(@($a.point)) } else { foreach ($item in @($a.$member)) { $asked.Add(@($item)) } }
            $shown = [Collections.Generic.List[object]]::new()
            for ($i = 0; $i -lt $asked.Count; $i++) {
                $p = @($asked[$i] | ForEach-Object { [double]$_ })
                $field = if ($member -eq 'point') { 'args.point' } else { "args.$member[$i]" }
                if (($p.Count -eq 2) -ne $flat) {
                    if (!$State.Faults.ContainsKey('DetailPointUnchecked')) { return ConvertTo-FakeResponseJson (New-FakeFailure 'point_not_mapped_in_view' $field $(if ($flat) { 'this view is seen from above: give [x, y]' } else { "this view is not seen from above: give [x, y, z], z as a level's project elevation" })) }
                    $p = @($p[0], $p[1], 0.0)
                }
                if (!$flat -and !$State.Faults.ContainsKey('DetailPointNotProjected')) {
                    $s = @($hit[0]['Line'].start | ForEach-Object { [double]$_ }); $e = @($hit[0]['Line'].end | ForEach-Object { [double]$_ })
                    $along = (($p[0] - $s[0]) * ($e[0] - $s[0]) + ($p[1] - $s[1]) * ($e[1] - $s[1])) / (($e[0] - $s[0]) * ($e[0] - $s[0]) + ($e[1] - $s[1]) * ($e[1] - $s[1]))
                    $p = @(($s[0] + $along * ($e[0] - $s[0])), ($s[1] + $along * ($e[1] - $s[1])), $p[2])
                }
                if ($command -eq 'filled_region.create' -and $State.Faults.ContainsKey('DetailRegionMoved')) { $p[0] += 5 }
                $shown.Add($p)
            }
            $viewUid = if ($State.Faults.ContainsKey('DetailViewFixed')) { @($State.Elements.Values | Where-Object { $_.Category -eq 'view' -and [string]$_['Title'] -like '* documentacion' })[0].UniqueId } else { $hit[0].UniqueId }
            $type = (Get-FakeCached $State "detail_type:$command" { New-FakeUniqueId $State })[0]
            $askedType = Get-FakeArg $a 'type'
            if ($askedType -and $askedType -ne $type -and !$State.Faults.ContainsKey('DetailTypeIgnored')) { return ConvertTo-FakeResponseJson (New-FakeFailure 'reference_not_found' 'args.type' "no type named $askedType") }
            if ($command -eq 'detail_line.create') {
                $closed = [bool](Get-FakeArg $a 'closed')
                $rows = [Collections.Generic.List[object]]::new()
                $length = 0.0
                for ($i = 0; $i -lt $(if ($closed) { $shown.Count } else { $shown.Count - 1 }); $i++) {
                    $from = $shown[$i]; $to = $shown[($i + 1) % $shown.Count]
                    $uid = New-FakeUniqueId $State; $created += $uid
                    Add-FakeElement $State $uid 'detail_line' @{ View = $viewUid }
                    $square = 0.0
                    for ($k = 0; $k -lt $from.Count; $k++) { $square += ($to[$k] - $from[$k]) * ($to[$k] - $from[$k]) }
                    $length += [Math]::Sqrt($square)
                    $rows.Add([ordered]@{ unique_id = $uid; line_style_unique_id = $type; line_style = 'Fake lines'; start = $from; end = $to })
                }
                if ($State.Faults.ContainsKey('DetailLineLost')) { $rows.RemoveAt($rows.Count - 1) }
                [ordered]@{ detail_line = [ordered]@{ view_unique_id = $viewUid; closed = $closed; length_mm = $length; lines = $rows.ToArray() } }
            }
            elseif ($command -eq 'text_note.create') {
                $uid = New-FakeUniqueId $State; $created = @($uid)
                Add-FakeElement $State $uid 'text_note' @{ View = $viewUid }
                $words = [string]$a.text
                if ($State.Faults.ContainsKey('DetailBreakLost')) { $words = $words.Replace("`n", ' ') }
                if (!$State.Faults.ContainsKey('DetailTextNewline')) { $words = $words.Replace("`n", "`r") }
                [ordered]@{ text_note = [ordered]@{ unique_id = $uid; view_unique_id = $viewUid; type_unique_id = $type; text = $words; horizontal_alignment = 'Left'; vertical_alignment = 'Top'; point = $shown[0] } }
            }
            else {
                $uid = New-FakeUniqueId $State; $created = @($uid)
                Add-FakeElement $State $uid 'filled_region' @{ View = $viewUid }
                $edges = @(for ($i = 0; $i -lt $shown.Count; $i++) { [ordered]@{ start = $shown[$i]; end = $shown[($i + 1) % $shown.Count] } })
                [ordered]@{ filled_region = [ordered]@{ unique_id = $uid; view_unique_id = $viewUid; type_unique_id = $type; edges = $edges } }
            }
        }
        # --- snapshot and element queries ---
        'query.snapshot' { Get-FakeSnapshot $State }
        'query.elements' {
            $category = Get-FakeArg $a 'category'
            $level = Get-FakeArg $a 'level'
            $requested = @(Get-FakeArg $a 'parameters')
            $names = $requested
            if (!$names.Count) { $names = @('ALL_MODEL_MARK', 'ALL_MODEL_INSTANCE_COMMENTS') }
            $cursor = Get-FakeArg $a 'cursor'
            $after = if ($null -eq $cursor) { $null } else { Get-FakeCursorAfter ([string]$cursor) }
            $limit = Get-FakeArg $a 'limit'
            if ($null -eq $limit) { $limit = 1000 }
            $builtIn = if ($null -eq $category) { $null } elseif ([string]$category -like 'OST_*') { [string]$category } else { $script:FakeBuiltInCategories[[string]$category] }
            $matched = @(@($State.Elements.Values) | Where-Object { ($null -eq $category -or $_.Category -eq $category) -and ($null -eq $level -or $_['Level'] -eq $level) } | Sort-Object { $_.Id })
            $remaining = @($matched | Where-Object { $null -eq $after -or [long]$_.Id -gt $after })
            $paged = @($remaining | Select-Object -First ([int]$limit))
            $rows = @($paged | ForEach-Object { New-FakeQueryRow $State $_ $names })
            $truncated = $remaining.Count -gt $limit
            $next = if ($truncated) { New-FakeCursor ([string]$envelope.document.unique_id) (Get-FakeFilterDigest $builtIn $level $requested) ([long]$paged[-1].Id) } else { $null }
            [ordered]@{ category = $category; built_in_category = $builtIn; level = (Get-FakeLevelRef $State $level); limit = $limit; matched = $matched.Count; returned = $rows.Count; truncated = $truncated; truncated_reason = $(if ($truncated) { 'limit' } else { $null }); after = $after; next_cursor = $next; elements = $rows }
        }
        'query.inspect' {
            $uid = [string]$a.unique_id
            if (!$State.Elements.Contains($uid)) { return ConvertTo-FakeResponseJson (New-FakeMissing 'args.unique_id' $uid) }
            $element = $State.Elements[$uid]
            $parameters = @(Get-FakeParameters $element)
            $row = New-FakeQueryRow $State $element @()
            $row.Remove('parameters'); $row.Remove('missing_parameters')
            [ordered]@{ element = $row; parameter_count = $parameters.Count; returned = $parameters.Count; truncated = $false; truncated_reason = $null; parameters = $parameters }
        }
        # --- structure ---
        'query.grids' { [ordered]@{ grids = @(@($State.Elements.Values) | Where-Object { $_.Category -eq 'grid' } | ForEach-Object { [ordered]@{ name = $_.Name; unique_id = $_.UniqueId; curved = $false; start = $_.Start; end = $_.End } }) } }
        'query.structural_types' {
            $category = [string]$a.category
            $types = @()
            if (!($State.Faults.ContainsKey('NoStructuralTypes') -and @($State.Faults['NoStructuralTypes']) -contains $category)) {
                $types = Get-FakeCached $State "structural:$category" {
                    $family = if ($category -eq 'wall_foundation') { $null } else { "Fake $category" }
                    [ordered]@{ family = $family; type = 'Standard'; reference = $(if ($family) { "${family}: Standard" } else { 'Standard' }); unique_id = (New-FakeUniqueId $State); active = $true; placement_type = $null } }
            }
            [ordered]@{ category = $category; structural_types = $types }
        }
        'grid.create' {
            $uid = New-FakeUniqueId $State; $created = @($uid)
            $name = Get-FakeArg $a 'name'
            if (!$name) { $name = 'G' + $State.ElementNumber }
            Add-FakeElement $State $uid 'grid' @{ Start = @($a.line.start); End = @($a.line.end); Name = $name }
            [ordered]@{ grid = [ordered]@{ unique_id = $uid; name = $name; curved = $false; start = @($a.line.start); end = @($a.line.end) } }
        }
        'structural_column.create' {
            if ((Test-FakeSymbolIn (Get-FakeListedColumns $State) ([string]$a.type)) -and !(Test-FakeSymbolIn (Get-FakeStructuralColumns $State) ([string]$a.type)) -and !$State.Faults.ContainsKey('ColumnCategoryUnchecked')) {
                return ConvertTo-FakeResponseJson (New-FakeFailure 'column_category_mismatch' 'args.type' "'$($a.type)' is an architectural column type (Columns, OST_Columns), not a structural column; place it with family_instance.place (category column), or pick a type from revit_query_structural_types with category column")
            }
            $uid = New-FakeUniqueId $State; $created = @($uid)
            Add-FakeElement $State $uid 'structural_column' @{ Level = [string]$a.base_level }
            $baseOffset = Get-FakeArg $a 'base_offset_mm'; if ($null -eq $baseOffset) { $baseOffset = 0 }
            $topOffset = Get-FakeArg $a 'top_offset_mm'; if ($null -eq $topOffset) { $topOffset = 0 }
            [ordered]@{ structural_column = [ordered]@{ unique_id = $uid; type_unique_id = $a.type; structural_type = 'Column'; slanted = $false; point = @($a.point); base_level_unique_id = $a.base_level; top_level_unique_id = $a.top_level; base_offset_mm = $baseOffset; top_offset_mm = $topOffset } }
        }
        # P9-17: family_instance.place; an architectural column (category column) also reads back its top level and offset.
        'family_instance.place' {
            $category = [string]$a.category
            $symbol = [string]$a.symbol
            $column = $category -eq 'column'
            if ($column -and !(Test-FakeSymbolIn (Get-FakeListedColumns $State) $symbol)) {
                $structural = Test-FakeSymbolIn (Get-FakeStructuralColumns $State) $symbol
                if (!$structural) { return ConvertTo-FakeResponseJson (New-FakeFailure 'reference_not_found' 'args.symbol' "no architectural column type named $symbol") }
                if (!$State.Faults.ContainsKey('ColumnCategoryUnchecked')) { return ConvertTo-FakeResponseJson (New-FakeFailure 'column_category_mismatch' 'args.symbol' "'$symbol' is a structural column type (Structural Columns, OST_StructuralColumns), not an architectural column; place it with structural_column.create, or pick a type from revit_query_family_symbols with category column") }
            }
            $uid = New-FakeUniqueId $State; $created = @($uid)
            $offset = Get-FakeArg $a 'offset_mm'; if ($null -eq $offset) { $offset = 0 }
            $rotation = Get-FakeArg $a 'rotation_deg'; if ($null -eq $rotation) { $rotation = 0 }
            $turn = (([double]$rotation % 360) + 360) % 360
            if ($State.Faults.ContainsKey('ColumnRotationIgnored')) { $turn = 0 }
            $builtIn = if ($column) { 'OST_Columns' } else { 'OST_GenericModel' }
            $row = [ordered]@{ unique_id = $uid; symbol_unique_id = $symbol; family = 'Fake family'; type = 'Fake type'; reference = 'Fake family: Fake type'; category = $category; built_in_category = $builtIn; level_unique_id = $a.level; host_unique_id = $null; point = @($a.point); z_mm = (Get-FakeLevelElevation $State $a.level) + [double]$offset; offset_mm = $offset; rotation_deg = $turn }
            if ($column) {
                $topOffset = Get-FakeArg $a 'top_offset_mm'; if ($null -eq $topOffset) { $topOffset = 0 }
                if ($State.Faults.ContainsKey('ColumnOffsetsIgnored')) { $row.offset_mm = 0; $row.z_mm = Get-FakeLevelElevation $State $a.level; $topOffset = 0 }
                $row.top_level_unique_id = $(if ($State.Faults.ContainsKey('ColumnTopIgnored')) { $a.level } else { $a.top_level })
                $row.top_offset_mm = $topOffset
                if ($State.Faults.ContainsKey('ColumnCategoryOff')) { $row.category = 'structural_column'; $row.built_in_category = 'OST_StructuralColumns' }
            }
            Add-FakeElement $State $uid $category @{ Level = [string]$a.level }
            [ordered]@{ family_instance = $row }
        }
        'structural_beam.create' {
            $uid = New-FakeUniqueId $State; $created = @($uid)
            Add-FakeElement $State $uid 'structural_framing' @{ Level = [string]$a.level }
            [ordered]@{ structural_beam = [ordered]@{ unique_id = $uid; type_unique_id = $a.type; structural_type = 'Beam'; level_unique_id = $a.level; start = @($a.line.start); end = @($a.line.end); start_level_offset_mm = 0; end_level_offset_mm = 0 } }
        }
        'foundation.create_isolated' {
            $uid = New-FakeUniqueId $State; $created = @($uid)
            Add-FakeElement $State $uid 'structural_foundation' @{ Level = [string]$a.level }
            [ordered]@{ foundation = [ordered]@{ unique_id = $uid; type_unique_id = $a.type; structural_type = 'Footing'; level_unique_id = $a.level; point = @($a.point); z_mm = 0 } }
        }
        'foundation.create_wall' {
            $hostUid = [string]$a.host_wall_uid
            if (!$State.Elements.Contains($hostUid)) { return ConvertTo-FakeResponseJson (New-FakeMissing 'args.host_wall_uid' $hostUid) }
            $uid = New-FakeUniqueId $State; $created = @($uid)
            Add-FakeElement $State $uid 'wall_foundation' @{ Host = $hostUid }
            [ordered]@{ wall_foundation = [ordered]@{ unique_id = $uid; type_unique_id = $a.type; host_wall_unique_id = $hostUid } }
        }
        # --- documentation ---
        'query.title_blocks' { [ordered]@{ title_blocks = (Get-FakeCached $State 'title_blocks' { [ordered]@{ family = 'M_A1 metric'; type = 'A1'; reference = 'M_A1 metric: A1'; unique_id = (New-FakeUniqueId $State); active = $false } }) } }
        'dimension.create_linear' {
            foreach ($member in 'view_uid', 'first_uid', 'second_uid') { if (!$State.Elements.Contains([string]$a.$member)) { return ConvertTo-FakeResponseJson (New-FakeMissing "args.$member" ([string]$a.$member)) } }
            $first = $State.Elements[[string]$a.first_uid]; $second = $State.Elements[[string]$a.second_uid]
            $value = Get-FakeLineDistance $first.Start $second.Start $second.End
            $face = Get-FakeArg $a 'wall_face'
            if ($first.Category -eq 'wall' -and $second.Category -eq 'wall') { if ($face -eq 'interior') { $value -= 200 } else { $value += 200 } }
            $uid = New-FakeUniqueId $State; $created = @($uid)
            Add-FakeElement $State $uid 'dimension' @{ References = @([string]$a.first_uid, [string]$a.second_uid); View = [string]$a.view_uid }
            [ordered]@{ dimension = [ordered]@{ unique_id = $uid; view_unique_id = $a.view_uid; reference_unique_ids = @($a.first_uid, $a.second_uid); value_mm = $value; direction = @(1, 0) } }
        }
        'tag.create' {
            foreach ($member in 'view_uid', 'element_uid') { if (!$State.Elements.Contains([string]$a.$member)) { return ConvertTo-FakeResponseJson (New-FakeMissing "args.$member" ([string]$a.$member)) } }
            $head = @(Get-FakeArg $a 'head')
            if (!$head.Count) { $head = @(0, 0) }
            $orientation = Get-FakeArg $a 'orientation'
            if (!$orientation) { $orientation = 'horizontal' }
            $uid = New-FakeUniqueId $State; $created = @($uid)
            Add-FakeElement $State $uid 'tag' @{ References = @([string]$a.element_uid); View = [string]$a.view_uid }
            [ordered]@{ tag = [ordered]@{ unique_id = $uid; view_unique_id = $a.view_uid; tagged_unique_ids = @($a.element_uid); has_leader = [bool](Get-FakeArg $a 'leader'); orientation = $orientation; head = $head; orphaned = $false } }
        }
        'schedule.create' {
            $uid = New-FakeUniqueId $State; $created = @($uid)
            $name = Get-FakeArg $a 'name'
            if (!$name) { $name = 'Fake Schedule' }
            $sortFields = @()
            $sort = Get-FakeArg $a 'sort_by'
            if ($sort) { $sortFields = @($sort) }
            Add-FakeElement $State $uid 'schedule' @{ Name = $name }
            [ordered]@{ schedule = [ordered]@{ unique_id = $uid; name = $name; built_in_category = $script:FakeBuiltInCategories[[string]$a.category]; fields = @($a.fields); sort_fields = $sortFields } }
        }
        'sheet.create' {
            $number = [string]$a.number
            if (@(@($State.Elements.Values) | Where-Object { $_.Category -eq 'sheet' -and $_['Number'] -eq $number }).Count) { return ConvertTo-FakeResponseJson (New-FakeFailure 'args_invalid' 'args.number' "a sheet numbered '$number' (ignoring case) already exists") }
            $uid = New-FakeUniqueId $State; $created = @($uid)
            Add-FakeElement $State $uid 'sheet' @{ Number = $number; Title = "$number - $($a.name)" }
            $titleBlocks = @()
            $titleBlock = Get-FakeArg $a 'title_block'
            if ($titleBlock) { $titleBlocks = @($titleBlock) }
            [ordered]@{ sheet = [ordered]@{ unique_id = $uid; number = $number; name = $a.name; title_block_type_unique_ids = $titleBlocks } }
        }
        'sheet.place_view' {
            foreach ($member in 'sheet_uid', 'view_uid') { if (!$State.Elements.Contains([string]$a.$member)) { return ConvertTo-FakeResponseJson (New-FakeMissing "args.$member" ([string]$a.$member)) } }
            $viewUid = [string]$a.view_uid
            $schedule = $State.Elements[$viewUid].Category -eq 'schedule'
            if (!$schedule -and $State.Placed.ContainsKey($viewUid)) { return ConvertTo-FakeResponseJson (New-FakeFailure 'args_invalid' 'args.view_uid' ('the view is already placed on sheet ' + $State.Placed[$viewUid])) }
            if (!$schedule) { $State.Placed[$viewUid] = $State.Elements[[string]$a.sheet_uid]['Number'] }
            $uid = New-FakeUniqueId $State; $created = @($uid)
            Add-FakeElement $State $uid 'placement' @{ References = @($viewUid, [string]$a.sheet_uid) }
            [ordered]@{ placement = [ordered]@{ unique_id = $uid; kind = $(if ($schedule) { 'schedule' } else { 'viewport' }); sheet_unique_id = $a.sheet_uid; view_unique_id = $viewUid; center = @($a.center) } }
        }
        # --- P9-12 PDF export ---
        'view.export_pdf' {
            $kinds = @{ FloorPlan = 'floor_plan'; CeilingPlan = 'ceiling_plan'; Section = 'section'; Elevation = 'elevation'; ThreeD = '3d' }
            $rows = [Collections.Generic.List[object]]::new()
            $references = @($a.views | ForEach-Object { [string]$_ })
            for ($i = 0; $i -lt $references.Count; $i++) {
                $hit = @(@($State.Elements.Values) | Where-Object { $_.Category -in 'sheet', 'view' -and ($_.UniqueId -eq $references[$i] -or $_['Title'] -ceq $references[$i]) })
                if ($hit.Count -ne 1) { return ConvertTo-FakeResponseJson (New-FakeFailure 'reference_not_found' "args.views[$i]" "no view or sheet named $($references[$i])") }
                for ($j = 0; $j -lt $rows.Count; $j++) { if ($rows[$j].unique_id -eq $hit[0].UniqueId) { return ConvertTo-FakeResponseJson (New-FakeFailure 'args_invalid' "args.views[$i]" "the same view as args.views[$j]") } }
                $rows.Add([ordered]@{ unique_id = $hit[0].UniqueId; name = $hit[0]['Title']; kind = $(if ($hit[0].Category -eq 'sheet') { 'sheet' } else { $kinds[[string]$hit[0]['ViewType']] }) })
            }
            $pages = $rows.Count
            if ($State.Faults.ContainsKey('PdfPageLost')) { $pages-- }
            if ($State.Faults.ContainsKey('PdfViewsSwapped')) { $rows.Reverse() }
            $runFolder = [IO.Path]::GetDirectoryName([IO.Path]::GetFullPath([string]$envelope.document.path))
            $exports = [IO.Path]::Combine([IO.Path]::GetDirectoryName([IO.Path]::GetDirectoryName($runFolder)), 'exports')
            if ($State.Faults.ContainsKey('PdfElsewhere')) { $exports = $runFolder }
            $utc = [DateTime]::UtcNow.ToString("yyyyMMdd'T'HHmmssfff'Z'", [Globalization.CultureInfo]::InvariantCulture)
            $directory = [IO.Path]::Combine($exports, $utc)
            for ($i = 2; [IO.Directory]::Exists($directory); $i++) { $directory = [IO.Path]::Combine($exports, "$utc-$i") }
            $null = [IO.Directory]::CreateDirectory($directory)
            $outputName = Get-FakeArg $a 'output_name'
            if (!$outputName) { $outputName = 'export' }
            $target = [IO.Path]::Combine($directory, "$outputName.pdf")
            $bytes = [Text.Encoding]::ASCII.GetBytes("%PDF-1.7`n1 0 obj`n<< /Type /Pages /Count $pages >>`nendobj`n" + ("2 0 obj`n<< /Type /Page >>`nendobj`n" * $pages) + "%%EOF`n")
            [IO.File]::WriteAllBytes($target, $bytes)
            $unsaved = $State.Modified -or $State.Faults.ContainsKey('PdfReportsUnsaved')
            if ($State.Faults.ContainsKey('PdfDirtiesDocument') -and !$State.Modified) {
                $State.Modified = $true
                [IO.Directory]::Delete($directory, $true)
                return ConvertTo-FakeResponseJson (New-FakeFailure 'transaction_failed' $null 'export readback mismatch: the document has unsaved changes that were not there before the export')
            }
            $pdfSha = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($bytes)).ToLowerInvariant()
            if ($State.Faults.ContainsKey('PdfHashOff')) { $pdfSha = '0' * 64 }
            $pageCount = if ($State.Faults.ContainsKey('PdfPagesUnknown')) { $null } else { $pages }
            [ordered]@{ export = [ordered]@{ format = 'pdf'; views = $rows.ToArray(); directory = $directory; had_unsaved_changes = $unsaved; model_changed = $State.Faults.ContainsKey('PdfModelChanged'); files = @([ordered]@{ path = $target; bytes = $bytes.Length; pdf_version = '1.7'; pages = $pageCount; sha256 = $pdfSha }) } }
        }
        # --- modify and delete ---
        'element.set_parameter' {
            $uid = [string]$a.element_uid
            if (!$State.Elements.Contains($uid)) { return ConvertTo-FakeResponseJson (New-FakeMissing 'args.element_uid' $uid) }
            $element = $State.Elements[$uid]
            $builtIn = Get-FakeArg $a.parameter 'built_in'
            $parameterName = Get-FakeArg $a.parameter 'name'
            if ($builtIn -eq 'CURVE_ELEM_LENGTH') { return ConvertTo-FakeResponseJson (New-FakeFailure 'args_invalid' 'args.parameter' 'parameter Length is read-only') }
            if ($builtIn -eq 'WALL_USER_HEIGHT_PARAM' -and $element.Category -eq 'wall') { $kind = 'length'; $member = 'HeightMm'; $label = 'Unconnected Height'; $storage = 'double' }
            elseif ($parameterName -eq 'Comments' -or $builtIn -eq 'ALL_MODEL_INSTANCE_COMMENTS') { $kind = 'text'; $member = 'Comments'; $label = 'Comments'; $storage = 'string'; $builtIn = 'ALL_MODEL_INSTANCE_COMMENTS' }
            else { return ConvertTo-FakeResponseJson (New-FakeFailure 'reference_not_found' 'args.parameter' 'the element has no such parameter') }
            if ([string]$a.value.kind -ne $kind) { return ConvertTo-FakeResponseJson (New-FakeFailure 'args_invalid' 'args.value.kind' "parameter $label takes a $kind value") }
            $before = $element[$member]
            $after = if ($kind -eq 'length') { [double]$a.value.mm } else { [string]$a.value.text }
            $changed = [string]$before -ne [string]$after
            if (!$dry) { $element[$member] = $after; if ($changed) { $modified = @($uid) } }
            $beforeValue = $null
            if ($null -ne $before) { $beforeValue = if ($kind -eq 'length') { [ordered]@{ kind = 'length'; mm = $before } } else { [ordered]@{ kind = 'text'; text = $before } } }
            $afterValue = if ($kind -eq 'length') { [ordered]@{ kind = 'length'; mm = $after } } else { [ordered]@{ kind = 'text'; text = $after } }
            [ordered]@{ set_parameter = [ordered]@{ dry_run = $dry; element_unique_id = $uid; parameter = [ordered]@{ name = $label; id = -1; built_in = $builtIn; storage = $storage; spec = $null; shared = $false }; kind = $kind; before = $beforeValue; after = $afterValue; changed = $changed; also_modified = @(); also_modified_count = 0; also_modified_listed = $true; deleted_listed = $true; deleted = @(); deleted_count = 0; deletions_confirmed = $false } }
        }
        'element.delete' {
            $targets = @($a.element_uids | ForEach-Object { [string]$_ })
            foreach ($target in $targets) { if (!$State.Elements.Contains($target)) { return ConvertTo-FakeResponseJson (New-FakeMissing 'args.element_uids' $target) } }
            $dependents = Get-FakeDependents $State $targets
            $confirm = @(Get-FakeArg $a 'confirm_dependents' | ForEach-Object { [string]$_ })
            $same = (@($dependents | ForEach-Object { $_.ToLowerInvariant() } | Sort-Object) -join "`n") -eq (@($confirm | ForEach-Object { $_.ToLowerInvariant() } | Sort-Object) -join "`n")
            if (!$dry -and !$same) { return ConvertTo-FakeResponseJson (New-FakeFailure 'args_invalid' 'args.confirm_dependents' "Revit would also delete $($dependents.Count) unconfirmed element(s); run a dry run and confirm exactly its dependents") }
            if (!$dry) {
                foreach ($uid in @($targets + $dependents)) { $State.Elements.Remove($uid) }
                $deleted = @($targets + $dependents)
            }
            [ordered]@{ delete = [ordered]@{ dry_run = $dry; targets = $targets; dependents = $dependents; dependents_count = $dependents.Count; dependents_sha256 = (Get-FakeSha256 (@($dependents | Sort-Object) -join "`n")); dependents_listed = $true; deleted_count = $targets.Count + $dependents.Count; confirmed = $same } }
        }
        # --- P1-11: DirectShapes, extrusion roofs, move/copy/rotate/mirror, save_copy ---
        'direct_shape.create' {
            $uid = New-FakeUniqueId $State; $created = @($uid)
            $shape = $a.shape
            if ($shape.kind -eq 'box') {
                $min = @($shape.min | ForEach-Object { [double]$_ }); $max = @($shape.max | ForEach-Object { [double]$_ })
                $volume = ($max[0] - $min[0]) * ($max[1] - $min[1]) * ($max[2] - $min[2])
            }
            else {
                $outline = @($shape.outline)
                $offset = Get-FakeArg $shape 'base_offset_mm'
                $z = (Get-FakeLevelElevation $State $shape.level) + $(if ($null -ne $offset) { [double]$offset } else { 0.0 })
                $xs = @($outline | ForEach-Object { [double]$_[0] }); $ys = @($outline | ForEach-Object { [double]$_[1] })
                $min = @(($xs | Measure-Object -Minimum).Minimum, ($ys | Measure-Object -Minimum).Minimum, $z)
                $max = @(($xs | Measure-Object -Maximum).Maximum, ($ys | Measure-Object -Maximum).Maximum, ($z + [double]$shape.height_mm))
                $volume = (Get-FakeArea $outline) * [double]$shape.height_mm
            }
            if ($State.Faults.ContainsKey('DirectShapeBoxOff')) { $max = @(($max[0] + 5), $max[1], $max[2]) }
            Add-FakeElement $State $uid 'direct_shape' @{ Min = $min; Max = $max }
            $builtIns = @{ generic_model = 'OST_GenericModel'; site = 'OST_Site'; planting = 'OST_Planting'; entourage = 'OST_Entourage'; topography = 'OST_Topography' }
            [ordered]@{ direct_shape = [ordered]@{ unique_id = $uid; category = $a.category; built_in_category = $builtIns[[string]$a.category]; shape_kind = $shape.kind; name = (Get-FakeArg $a 'name'); material_unique_id = $null; volume_mm3 = $volume
                    bounding_box_mm = [ordered]@{ min = $min; max = $max } } }
        }
        'roof.create_extrusion' {
            $uid = New-FakeUniqueId $State; $planeUid = New-FakeUniqueId $State; $created = @($uid, $planeUid)
            $p0 = @($a.plane.start | ForEach-Object { [double]$_ }); $p1 = @($a.plane.end | ForEach-Object { [double]$_ })
            $length = [Math]::Sqrt(($p1[0] - $p0[0]) * ($p1[0] - $p0[0]) + ($p1[1] - $p0[1]) * ($p1[1] - $p0[1]))
            $ux = ($p1[0] - $p0[0]) / $length; $uy = ($p1[1] - $p0[1]) / $length
            $wStart = [double]$a.extrusion_start_mm; $wEnd = [double]$a.extrusion_end_mm
            # Fault: the roof extruded along the right normal instead of the left one.
            $nx = -$uy; $ny = $ux
            if ($State.Faults.ContainsKey('RoofExtrusionMirrored')) { $nx = $uy; $ny = -$ux }
            $elevation = Get-FakeLevelElevation $State $a.level
            $edges = [Collections.Generic.List[object]]::new()
            $us = [Collections.Generic.List[double]]::new(); $zs = [Collections.Generic.List[double]]::new()
            foreach ($segment in @($a.profile)) {
                $sampled = Get-FakeProfilePoints $segment
                foreach ($point in $sampled.Points) { $us.Add([double]$point[0]); $zs.Add([double]$point[1]) }
                $edge = [ordered]@{ kind = [string]$segment.kind; start = @($segment.start); end = @($segment.end) }
                if ($segment.kind -eq 'arc') { $edge['mid'] = @($sampled.Mid) }
                $edges.Add($edge)
            }
            $uMin = ($us | Measure-Object -Minimum).Minimum; $uMax = ($us | Measure-Object -Maximum).Maximum
            $xs = [Collections.Generic.List[double]]::new(); $ys = [Collections.Generic.List[double]]::new()
            foreach ($u in @($uMin, $uMax)) { foreach ($w in @($wStart, $wEnd)) { $xs.Add($p0[0] + $u * $ux + $w * $nx); $ys.Add($p0[1] + $u * $uy + $w * $ny) } }
            Add-FakeElement $State $uid 'roof' @{ Level = [string]$a.level }
            [ordered]@{ roof_extrusion = [ordered]@{ unique_id = $uid; level_unique_id = $a.level; type_unique_id = $a.type; reference_plane_unique_id = $planeUid; plane_start_mm = $p0; plane_end_mm = $p1
                    extrusion_start_mm = $wStart; extrusion_end_mm = $wEnd; profile_mm = $edges.ToArray()
                    bounding_box_mm = [ordered]@{ min = @(($xs | Measure-Object -Minimum).Minimum, ($ys | Measure-Object -Minimum).Minimum, ($elevation + ($zs | Measure-Object -Minimum).Minimum)); max = @(($xs | Measure-Object -Maximum).Maximum, ($ys | Measure-Object -Maximum).Maximum, ($elevation + ($zs | Measure-Object -Maximum).Maximum)) } } }
        }
        { $_ -in 'element.move', 'element.copy' } {
            $uids = @($a.element_uids | ForEach-Object { [string]$_ })
            $v = @($a.vector_mm | ForEach-Object { [double]$_ })
            for ($i = 0; $i -lt $uids.Count; $i++) { if (!$State.Elements.Contains($uids[$i])) { return ConvertTo-FakeResponseJson (New-FakeMissing "args.element_uids[$i]" $uids[$i]) } }
            $shift = { param($p) @(($p[0] + $v[0]), ($p[1] + $v[1])) }
            if ($command -eq 'element.move') {
                $moved = @(foreach ($uid in $uids) {
                    $element = $State.Elements[$uid]
                    $before = Get-FakeLocation $element
                    if ($null -ne $before) { Move-FakeEnds $element $shift }
                    [ordered]@{ unique_id = $uid; before = $before; after = (Get-FakeLocation $element) }
                })
                $modified = $uids
                [ordered]@{ vector_mm = $v; moved = $moved }
            }
            else {
                $copies = @(foreach ($uid in $uids) {
                    $source = $State.Elements[$uid]
                    $copyUid = New-FakeUniqueId $State
                    Add-FakeElement $State $copyUid $source.Category (Copy-FakeFacts $source)
                    $copy = $State.Elements[$copyUid]
                    if ($null -ne (Get-FakeLocation $copy)) { Move-FakeEnds $copy $shift }
                    [ordered]@{ source_unique_id = $uid; copy_unique_id = $copyUid; location = (Get-FakeLocation $copy) }
                })
                $created = @($copies | ForEach-Object { $_.copy_unique_id })
                [ordered]@{ vector_mm = $v; copies = $copies; also_created = @() }
            }
        }
        'element.rotate' {
            $uids = @($a.element_uids | ForEach-Object { [string]$_ })
            for ($i = 0; $i -lt $uids.Count; $i++) {
                if (!$State.Elements.Contains($uids[$i])) { return ConvertTo-FakeResponseJson (New-FakeMissing "args.element_uids[$i]" $uids[$i]) }
                $element = $State.Elements[$uids[$i]]
                $hostUid = $element['Host']
                if ($null -ne $hostUid -and $uids -notcontains [string]$hostUid) { return ConvertTo-FakeResponseJson (New-FakeFailure 'element_not_rotatable' "args.element_uids[$i]" "$($uids[$i]) is hosted by $hostUid, which is not a target: a hosted element turns only with its host; include the host") }
                if ($null -eq (Get-FakeLocation $element)) { return ConvertTo-FakeResponseJson (New-FakeFailure 'element_not_rotatable' "args.element_uids[$i]" "$($uids[$i]) has no location point, location curve or sketch profile to turn and read back") }
            }
            $c = @($a.center | ForEach-Object { [double]$_ })
            $radians = [double]$a.angle_deg * [Math]::PI / 180
            # Fault: the turn applied clockwise.
            if ($State.Faults.ContainsKey('RotateWrongWay')) { $radians = -$radians }
            $cos = [Math]::Cos($radians); $sin = [Math]::Sin($radians)
            $turn = { param($p) $dx = $p[0] - $c[0]; $dy = $p[1] - $c[1]; @(($c[0] + $dx * $cos - $dy * $sin), ($c[1] + $dx * $sin + $dy * $cos)) }
            $rotated = @(foreach ($uid in $uids) {
                $element = $State.Elements[$uid]
                $before = Get-FakeLocation $element
                Move-FakeEnds $element $turn
                [ordered]@{ unique_id = $uid; before = $before; after = (Get-FakeLocation $element) }
            })
            $modified = $uids
            [ordered]@{ center_mm = $c; angle_deg = [double]$a.angle_deg; rotated = $rotated }
        }
        # --- P9-21 arrays: copies member by member (CommandRulesArray.CheckTargets order: group member, then a hosted element
        # without its host in a radial or grouped array, then no location). ---
        'element.array' {
            $uids = @($a.element_uids | ForEach-Object { [string]$_ })
            $count = [int]$a.count
            $grouped = [bool]$a.grouped
            $linear = Get-FakeArg $a 'linear'; $radial = Get-FakeArg $a 'radial'
            for ($i = 0; $i -lt $uids.Count; $i++) {
                $field = "args.element_uids[$i]"
                if (!$State.Elements.Contains($uids[$i])) { return ConvertTo-FakeResponseJson (New-FakeMissing $field $uids[$i]) }
                $element = $State.Elements[$uids[$i]]
                if ($null -ne $element['Group']) { return ConvertTo-FakeResponseJson (New-FakeFailure 'element_in_group' $field "$($uids[$i]) is a group member; edit or ungroup the group in Revit first") }
                $hostUid = $element['Host']
                if (($null -ne $radial -or $grouped) -and $null -ne $hostUid -and $uids -notcontains [string]$hostUid -and !$State.Faults.ContainsKey('ArrayUnchecked')) {
                    return ConvertTo-FakeResponseJson (New-FakeFailure 'element_not_arrayable' $field "$($uids[$i]) is hosted by $hostUid, which is not a target: in a $(if ($null -ne $radial) { 'radial' } else { 'grouped' }) array a hosted element goes only with its host; include the host")
                }
                if ($null -eq (Get-FakeLocation $element) -and $null -eq $hostUid) { return ConvertTo-FakeResponseJson (New-FakeFailure 'element_not_arrayable' $field "$($uids[$i]) has no location point, location curve, sketch profile or bounding box to array and read back") }
            }
            if ($null -ne $linear) {
                $v = @($linear.vector_mm | ForEach-Object { [double]$_ })
                $place = { param($p, $k) $m = if ($State.Faults.ContainsKey('ArrayLinearOff')) { $k + 1 } else { $k }; @(($p[0] + $m * $v[0]), ($p[1] + $m * $v[1])) }
            }
            else {
                $c = @($radial.center | ForEach-Object { [double]$_ })
                $step = [double]$radial.angle_deg * [Math]::PI / 180
                if ($State.Faults.ContainsKey('ArrayRadialWrongWay')) { $step = -$step }
                $place = { param($p, $k) $t = $k * $step; $dx = $p[0] - $c[0]; $dy = $p[1] - $c[1]; @(($c[0] + $dx * [Math]::Cos($t) - $dy * [Math]::Sin($t)), ($c[1] + $dx * [Math]::Sin($t) + $dy * [Math]::Cos($t))) }
            }
            $copies = [Collections.Generic.List[object]]::new()
            $members = [Collections.Generic.List[string]]::new()
            for ($k = 1; $k -lt $count; $k++) {
                $member = if ($grouped) { New-FakeUniqueId $State } else { $null }
                if ($grouped) { $members.Add($member) }
                foreach ($uid in $uids) {
                    $source = $State.Elements[$uid]
                    $copyUid = New-FakeUniqueId $State
                    Add-FakeElement $State $copyUid $source.Category (Copy-FakeFacts $source)
                    $copy = $State.Elements[$copyUid]
                    $copy['Group'] = $member
                    # Only under ArrayUnchecked: a hosted copy without its host among the targets is not tracked as hosted.
                    if ($null -ne $copy['Host'] -and $uids -notcontains [string]$copy['Host']) { $copy.Remove('Host') }
                    if ($null -ne (Get-FakeLocation $copy)) { $kk = $k; Move-FakeEnds $copy { param($p) & $place $p $kk } }
                    $copies.Add([ordered]@{ source_unique_id = $uid; step = $k; copy_unique_id = $copyUid; location = (Get-FakeLocation $copy) })
                }
            }
            $created = @($copies | ForEach-Object { $_.copy_unique_id })
            $array = $null
            if ($grouped) {
                $original = New-FakeUniqueId $State
                $arrayUid = New-FakeUniqueId $State
                foreach ($member in @($members) + @($original)) { Add-FakeElement $State $member 'group' @{} }
                Add-FakeElement $State $arrayUid 'array' @{}
                foreach ($uid in $uids) { $State.Elements[$uid]['Group'] = $original }
                $created = @($created) + @($members) + @($original, $arrayUid)
                $modified = $uids
                if (!$State.Faults.ContainsKey('ArrayGroupMissing')) { $array = [ordered]@{ unique_id = $arrayUid; num_members = $count; original_member_unique_ids = @($original); copied_member_unique_ids = @($members) } }
                else { $array = [ordered]@{ unique_id = $null; num_members = $null; original_member_unique_ids = @(); copied_member_unique_ids = @() } }
            }
            $layout = if ($null -ne $linear) { [ordered]@{ vector_mm = @($linear.vector_mm | ForEach-Object { [double]$_ }) } } else { [ordered]@{ center_mm = @($radial.center | ForEach-Object { [double]$_ }); angle_deg = [double]$radial.angle_deg } }
            $reply = [ordered]@{ kind = $(if ($null -ne $linear) { 'linear' } else { 'radial' }); count = $count; grouped = $grouped }
            foreach ($entry in $layout.GetEnumerator()) { $reply[$entry.Key] = $entry.Value }
            $reply.copies = @($copies); $reply.also_created = @(); $reply.array = $array
            $reply
        }
        'element.mirror' {
            $uids = @($a.element_uids | ForEach-Object { [string]$_ })
            for ($i = 0; $i -lt $uids.Count; $i++) { if (!$State.Elements.Contains($uids[$i])) { return ConvertTo-FakeResponseJson (New-FakeMissing "args.element_uids[$i]" $uids[$i]) } }
            $m0 = @($a.axis.start | ForEach-Object { [double]$_ }); $m1 = @($a.axis.end | ForEach-Object { [double]$_ })
            $axisLength = [Math]::Sqrt(($m1[0] - $m0[0]) * ($m1[0] - $m0[0]) + ($m1[1] - $m0[1]) * ($m1[1] - $m0[1]))
            $mx = ($m1[0] - $m0[0]) / $axisLength; $my = ($m1[1] - $m0[1]) / $axisLength
            $reflect = { param($p) $along = ($p[0] - $m0[0]) * $mx + ($p[1] - $m0[1]) * $my; $fx = $m0[0] + $along * $mx; $fy = $m0[1] + $along * $my; @((2 * $fx - $p[0]), (2 * $fy - $p[1])) }
            $keep = [bool]$a.keep_original
            $mirrored = @(foreach ($uid in $uids) {
                $source = $State.Elements[$uid]
                $before = Get-FakeLocation $source
                if ($keep) {
                    $newUid = New-FakeUniqueId $State
                    Add-FakeElement $State $newUid $source.Category (Copy-FakeFacts $source)
                    $result = $State.Elements[$newUid]
                }
                else { $newUid = $uid; $result = $source }
                if ($null -ne $before) { Move-FakeEnds $result $reflect }
                [ordered]@{ source_unique_id = $uid; unique_id = $newUid; new = $keep; before = $before; after = (Get-FakeLocation $result) }
            })
            if ($keep) { $created = @($mirrored | ForEach-Object { $_.unique_id }) } else { $modified = $uids }
            [ordered]@{ axis = [ordered]@{ start = $m0; end = $m1 }; keep_original = $keep; mirrored = $mirrored; also_created = @(); deleted = @() }
        }
        'document.save_copy' {
            $target = [string]$a.path
            $source = [string]$envelope.document.path
            $bytes = [Text.UTF8Encoding]::new($false).GetBytes("fake Revit copy of $source ($operationId)")
            [IO.File]::WriteAllBytes($target, $bytes)
            # Not $sha: that is the request hash the receipt echoes.
            $copySha = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($bytes)).ToLowerInvariant()
            if ($State.Faults.ContainsKey('SaveCopyHashOff')) { $copySha = '0' * 64 }
            $null = $State.Copies.Add($target)
            $State.DocumentPath = $target
            $State.Modified = $false
            # Fault: Save As wrote the copy and re-pointed the document, then the location check failed.
            if ($State.Faults.ContainsKey('SaveCopyFailsAfterSave')) { return ConvertTo-FakeResponseJson (New-FakeFailure 'transaction_failed' 'args.path' "Revit saved the copy, but its location check failed after the save: injected fault; the open document now points to $target (send later requests with that document.path, or close it in Revit)") }
            $warnings = @("the open document is now the copy $target (Revit Save As re-points it); send later requests with document.path $target; $source keeps its last saved state")
            [ordered]@{ copy = [ordered]@{ path = $target; bytes = $bytes.Length; sha256 = $copySha; source_path = $source; source_unchanged = $true; had_unsaved_changes = $true; document_path = $target; is_modified = $false } }
        }
        'document.save_as' {
            # Like CommandsExecutorSaveAs: a new file at the target, the open document re-pointed to it, the previous file
            # left as it was, the readback of both paths and the moved-document warning (RevitSaveAsRules.DocumentMovedWarning).
            $target = [string]$a.path
            $previous = [string]$envelope.document.path
            $bytes = [Text.UTF8Encoding]::new($false).GetBytes("fake Revit save as of $previous ($operationId)")
            [IO.File]::WriteAllBytes($target, $bytes)
            $newSha = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($bytes)).ToLowerInvariant()
            if ($State.Faults.ContainsKey('SaveAsHashOff')) { $newSha = '0' * 64 }
            $null = $State.Copies.Add($target)
            $State.DocumentPath = $target
            $State.Modified = $false
            # Fault: the post-save check found the file written outside the enabled roots (RevitSaveAsRules.WrittenElsewhereDetail).
            if ($State.Faults.ContainsKey('SaveAsWrittenElsewhere')) { return ConvertTo-FakeResponseJson (New-FakeFailure 'transaction_failed' 'args.path' "Revit saved the document, but the post-save check found it written outside the enabled roots or through a link: injected fault; the open document now points to $target. Close it in Revit without sending further commands to it, and do not continue until the owner has checked that file.") }
            if ($State.Faults.ContainsKey('SaveAsFailsAfterSave')) { return ConvertTo-FakeResponseJson (New-FakeFailure 'transaction_failed' $null "Revit saved the new file, but the readback differs (the open document may now be the new file): injected fault") }
            $warnings = @("the open document is now $target (Revit Save As re-points it); send later requests with document.path $target; $previous keeps its last saved state")
            [ordered]@{ save_as = [ordered]@{ path = $target; bytes = $bytes.Length; sha256 = $newSha; previous_path = $previous; previous_unchanged = $true; had_unsaved_changes = $true; document_path = $target; is_modified = $false } }
        }
        default { $null }
    }
    if ($null -eq $readback) { return ConvertTo-FakeResponseJson (New-FakeFailure 'command_unknown' 'command' $command) }
    $response = [ordered]@{ status = 'succeeded'; code = 'ok'; field = $null; detail = $null; created = $created; modified = $modified; deleted = $deleted; readback = $readback
        receipt = [ordered]@{ operation_id = $operationId; command = $command; document_unique_id = [string]$envelope.document.unique_id; request_sha256 = $sha; replayed = $false }; warnings = $warnings }
    if ($writes -and !$dry -and $command -notin 'document.save_copy', 'document.save_as') { $State.Modified = $true }
    # document.save_copy and document.save_as keep no receipt (a repeat is refused target_exists before the pipe).
    if ($writes -and !$dry -and $command -notin 'document.save_copy', 'document.save_as') { $State.Receipts[$operationId] = @{ Sha = $sha; Response = $response }; if (!$external) { $State.SkippedAddIn++ } }
    if ($external) { Add-FakeJournalEntry $State ([string]$envelope.document.path) $script:FakeExternalTransactions[$command] $created $modified $deleted }
    return ConvertTo-FakeResponseJson $response
}

# P2-20: MirrorSnapshotDiffer.Compare over two fake snapshots (Get-FakeSnapshot shape), member for member: every element
# and every unmapped entry with a UniqueId keyed by its lower-cased UniqueId (first one wins), added / removed / changed in
# ordinal key order, a changed element's fields in the differ's order (category, mapped, kind, the named geometry values
# beyond the 1e-3 mm tolerance or the whole geometry, dependencies, reason, detail), values as invariant "R" text in
# metres or null where a field does not apply.
# Field names per BIM-IR kind (MirrorSnapshotDiffer.FieldNames), looked up by ordinal (case-sensitive) kind as there.
$script:FakeDiffFieldNames = [Collections.Generic.Dictionary[string, string[]]]::new([StringComparer]::Ordinal)
$script:FakeDiffFieldNames.Add('level', [string[]]@('elevation'))
$script:FakeDiffFieldNames.Add('wall', [string[]]@('ax', 'ay', 'bx', 'by', 'height', 'thickness'))
$script:FakeDiffFieldNames.Add('door', [string[]]@('ax', 'ay', 'bx', 'by', 'sill', 'height'))
$script:FakeDiffFieldNames.Add('window', [string[]]@('ax', 'ay', 'bx', 'by', 'sill', 'height'))
$script:FakeDiffFieldNames.Add('space', [string[]]@('x', 'y', 'width', 'depth'))
# MirrorSnapshotDiffer.ToleranceMetres = MirrorSnapshotMapper.ToleranceMm (core/Bim.Core/MirrorMapper.cs, 1e-3 mm) / 1000;
# tests/mirror-journal (FakeDiffChecks) asserts the two values agree.
$script:FakeDiffToleranceMetres = 1e-3 / 1000

function Get-FakeDiffStates($Snapshot) {
    $states = [Collections.Generic.SortedDictionary[string, object]]::new([StringComparer]::Ordinal)
    if ($null -eq $Snapshot) { return , $states }
    $sources = @{}
    foreach ($source in @($Snapshot['sources'])) { $sources[[string]$source['id']] = $source }
    foreach ($element in @($Snapshot['elements'])) {
        $source = $sources[[string]$element['Id']]
        $key = ([string]$source['unique_id']).ToLowerInvariant()
        if (!$states.ContainsKey($key)) { $states[$key] = @{ UniqueId = [string]$source['unique_id']; Category = [string]$source['category']; Element = $element; Unmapped = $null } }
    }
    foreach ($entry in @($Snapshot['unmapped'])) {
        if ([string]::IsNullOrWhiteSpace([string]$entry['unique_id'])) { continue }
        $key = ([string]$entry['unique_id']).ToLowerInvariant()
        if (!$states.ContainsKey($key)) { $states[$key] = @{ UniqueId = [string]$entry['unique_id']; Category = [string]$entry['category']; Element = $null; Unmapped = $entry } }
    }
    return , $states
}

function Get-FakeDiffNumber([double]$Value) { $Value.ToString('R', [Globalization.CultureInfo]::InvariantCulture) }

function Add-FakeDiffField($Fields, [string]$Field, $Before, $After) {
    $same = if ($null -eq $Before) { $null -eq $After } else { $null -ne $After -and [string]::Equals([string]$Before, [string]$After, [StringComparison]::Ordinal) }
    if (!$same) { $Fields.Add([ordered]@{ field = $Field; before = $Before; after = $After }) }
}

function Get-FakeDiffFields($Before, $After) {
    $fields = [Collections.Generic.List[object]]::new()
    $a = $Before.Element; $b = $After.Element
    Add-FakeDiffField $fields 'category' $Before.Category $After.Category
    Add-FakeDiffField $fields 'mapped' $(if ($null -eq $a) { 'false' } else { 'true' }) $(if ($null -eq $b) { 'false' } else { 'true' })
    Add-FakeDiffField $fields 'kind' $(if ($null -eq $a) { $null } else { [string]$a['Kind'] }) $(if ($null -eq $b) { $null } else { [string]$b['Kind'] })
    # Assigned directly, not from an if (which would unroll a one-value array into a scalar).
    $ga = @(); if ($null -ne $a) { $ga = @($a['GeometryMetres']) }
    $gb = @(); if ($null -ne $b) { $gb = @($b['GeometryMetres']) }
    if ($null -ne $a -and $null -ne $b -and [string]$a['Kind'] -ceq [string]$b['Kind'] -and $ga.Count -eq $gb.Count) {
        $names = $null
        $known = $null
        if ($script:FakeDiffFieldNames.TryGetValue([string]$a['Kind'], [ref]$known) -and $known.Length -eq $ga.Count) { $names = $known }
        for ($i = 0; $i -lt $ga.Count; $i++) {
            $x = [double]$ga[$i]; $y = [double]$gb[$i]
            if ($x -eq $y -or [Math]::Abs($x - $y) -le $script:FakeDiffToleranceMetres) { continue }
            $name = if ($null -ne $names) { [string]$names[$i] } else { "geometry[$i]" }
            $fields.Add([ordered]@{ field = $name; before = (Get-FakeDiffNumber $x); after = (Get-FakeDiffNumber $y) })
        }
    }
    else {
        Add-FakeDiffField $fields 'geometry' $(if ($null -eq $a) { $null } else { @($ga | ForEach-Object { Get-FakeDiffNumber ([double]$_) }) -join ',' }) $(if ($null -eq $b) { $null } else { @($gb | ForEach-Object { Get-FakeDiffNumber ([double]$_) }) -join ',' })
    }
    Add-FakeDiffField $fields 'dependencies' $(if ($null -eq $a) { $null } else { @(@($a['Dependencies']) | ForEach-Object { [guid]::Parse([string]$_).ToString('D') }) -join ',' }) $(if ($null -eq $b) { $null } else { @(@($b['Dependencies']) | ForEach-Object { [guid]::Parse([string]$_).ToString('D') }) -join ',' })
    Add-FakeDiffField $fields 'reason' $(if ($null -eq $Before.Unmapped) { $null } else { [string]$Before.Unmapped['reason'] }) $(if ($null -eq $After.Unmapped) { $null } else { [string]$After.Unmapped['reason'] })
    Add-FakeDiffField $fields 'detail' $(if ($null -eq $Before.Unmapped) { $null } else { [string]$Before.Unmapped['detail'] }) $(if ($null -eq $After.Unmapped) { $null } else { [string]$After.Unmapped['detail'] })
    return , $fields
}

function Get-FakeSnapshotDiff([string]$DocumentUid, $Before, $After) {
    $old = Get-FakeDiffStates $Before
    $new = Get-FakeDiffStates $After
    $added = [Collections.Generic.List[object]]::new()
    $removed = [Collections.Generic.List[object]]::new()
    $changed = [Collections.Generic.List[object]]::new()
    foreach ($key in @($new.Keys)) {
        $state = $new[$key]
        if (!$old.ContainsKey($key)) { $added.Add([ordered]@{ unique_id = $state.UniqueId; category = $state.Category }); continue }
        $fields = Get-FakeDiffFields $old[$key] $state
        if ($fields.Count -gt 0) { $changed.Add([ordered]@{ unique_id = $state.UniqueId; category = $state.Category; fields = $fields.ToArray() }) }
    }
    foreach ($key in @($old.Keys)) { if (!$new.ContainsKey($key)) { $state = $old[$key]; $removed.Add([ordered]@{ unique_id = $state.UniqueId; category = $state.Category }) } }
    return [ordered]@{ diff_version = 1; document_unique_id = $DocumentUid; added = $added.ToArray(); removed = $removed.ToArray(); changed = $changed.ToArray() }
}

# The journal.read wire line ({"DocumentPath","Operation","Journal"}), answered like JournalRecorder.Read: add-in writes
# are counted in skipped_add_in (never entries), and the diff compares the snapshot sources with the last non-peek read.
# The last member of a System.Text.Json object with exactly this name (the add-in's Request binding), or $null.
function Get-FakeWireMember($Element, [string]$Name) {
    $found = $null
    if ([string]$Element.ValueKind -eq 'Object') { foreach ($member in $Element.EnumerateObject()) { if ($member.Name -ceq $Name) { $found = $member.Value } } }
    return $found
}

function Get-FakeWireText($Element, [string]$Name) {
    $value = Get-FakeWireMember $Element $Name
    if ($null -eq $value -or [string]$value.ValueKind -eq 'Null') { return '' }
    if ([string]$value.ValueKind -eq 'String') { return $value.GetString() }
    return $value.GetRawText()
}

function New-FakeJournalFailure([string]$Code) { ConvertTo-FakeResponseJson ([ordered]@{ status = 'failed'; code = $Code; verification = 'unverified' }) }

function Invoke-FakeRevitWire($State, [string]$Line) {
    $State.Received.Add('journal.read')
    # ConvertFrom-Json for the pre-P2-18 path (unchanged replies); System.Text.Json, which reads duplicate and
    # differently cased members the way the add-in does, when ConvertFrom-Json refuses the line or with ExternalEdits.
    $request = try { $Line | ConvertFrom-Json -ErrorAction Stop } catch { $null }
    $document = $null
    try { $document = [Text.Json.JsonDocument]::Parse($Line, [Text.Json.JsonDocumentOptions]::new()) } catch { }
    if ($null -eq $request -and $null -eq $document) { return New-FakeJournalFailure 'request_invalid' }
    try {
        if ($null -ne $request -and $null -eq $State.ExternalEdits) { $operation = [string]$request.Operation; $path = [string]$request.DocumentPath }
        elseif ($null -ne $document) { $operation = Get-FakeWireText $document.RootElement 'Operation'; $path = Get-FakeWireText $document.RootElement 'DocumentPath' }
        else { return New-FakeJournalFailure 'request_invalid' }
        if ($operation -ne 'journal.read') { return '{"status":"failed","code":"unsupported_capability"}' }
        if ($null -ne $State.DocumentPath -and ![string]::Equals($path, $State.DocumentPath, [StringComparison]::OrdinalIgnoreCase)) { return '{"status":"failed","code":"document_conflict"}' }
        $peek = $false
        if ($null -ne $request) { $peek = [bool](Get-FakeArg (Get-FakeArg $request 'Journal') 'peek') }
        # Pre-P2-18 values (no ExternalEdits): no entries, every sequence 0, options other than peek ignored.
        $baselineSequence = 0; $currentSequence = 0; $afterSequence = 0; $hasMore = $false; $nextAfter = 0; $entries = @()
        $failures = 0; $failuresSince = 0; $complete = $true; $dropped = 0
        if ($null -ne $State.ExternalEdits) {
            if ($null -eq $document) { return New-FakeJournalFailure 'request_invalid' }
            # MirrorJournalReadOptions.Parse, then MirrorJournalTracker.Report; failures as App.Execute answers an exception.
            $after = $null; $maxEntries = 256; $peek = $false
            $options = Get-FakeWireMember $document.RootElement 'Journal'
            if ($null -ne $options -and [string]$options.ValueKind -ne 'Null') {
                if ([string]$options.ValueKind -ne 'Object') { return New-FakeJournalFailure 'journal_options_invalid options must be an object' }
                $seen = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
                foreach ($member in $options.EnumerateObject()) {
                    if (!$seen.Add($member.Name)) { return New-FakeJournalFailure "journal_options_invalid duplicate $($member.Name)" }
                    $value = $member.Value
                    $kind = [string]$value.ValueKind
                    $long = [long]0; $int = [int]0
                    if ($member.Name -ceq 'after_sequence' -and $kind -eq 'Number' -and $value.TryGetInt64([ref]$long) -and $long -ge 0) { $after = $long }
                    elseif ($member.Name -ceq 'peek' -and $kind -in 'True', 'False') { $peek = $value.GetBoolean() }
                    elseif ($member.Name -ceq 'max_entries' -and $kind -eq 'Number' -and $value.TryGetInt32([ref]$int) -and $int -ge 1 -and $int -le 256) { $maxEntries = $int }
                    else { return New-FakeJournalFailure "journal_options_invalid $($member.Name)" }
                }
            }
            $last = [long]$State.JournalSequence
            $stored = Get-FakeJournalBaseline $State $State.DocumentUid $path
            $since = if ($null -ne $stored) { [long]$stored.Sequence } else { [long]0 }
            if ($null -eq $after) { $after = $since }
            if ($after -gt $last) { return New-FakeJournalFailure 'journal_after_sequence_invalid' }
            $candidates = @($State.Journal | Where-Object { $_.sequence -gt $after -and [string]::Equals($_.document_unique_id, $State.DocumentUid, [StringComparison]::OrdinalIgnoreCase) -and [string]::Equals($_.document_path, $path, [StringComparison]::OrdinalIgnoreCase) })
            $page = [Collections.Generic.List[object]]::new()
            $ids = 0
            foreach ($entry in $candidates) {
                $count = $entry.added.Count + $entry.modified.Count + $entry.deleted_element_ids.Count
                if ($page.Count -gt 0 -and ($page.Count -ge $maxEntries -or $ids + $count -gt 20000)) { break }
                $page.Add($entry); $ids += $count
            }
            $hasMore = $page.Count -lt $candidates.Count
            $baselineSequence = $since; $currentSequence = $last; $afterSequence = $after
            $nextAfter = if ($hasMore) { $page[$page.Count - 1].sequence } else { $last }
            $entries = $page.ToArray()
            # P2-20: MirrorSnapshotDiffer.Compare(baseline snapshot or none, current snapshot); the baseline is the snapshot.
            # P2-22: that document's own baseline; a non-peek read stores this snapshot and sequence for it.
            $baselineExisted = $null -ne $stored
            $snapshot = Get-FakeSnapshot $State
            $diff = Get-FakeSnapshotDiff $State.DocumentUid $(if ($baselineExisted) { $stored.Snapshot } else { $null }) $snapshot
            # P2-23: failures since that baseline's stored count (all of them without one). P2-25: complete only when none
            # and no entry after after_sequence was dropped (FirstRetainedSequence <= after + 1).
            $failures = [long]$State.JournalFailures
            $failuresSince = $failures - $(if ($baselineExisted) { [long]$stored.Failures } else { [long]0 })
            $firstRetained = if ($State.Journal.Count -gt 0) { [long]$State.Journal[0].sequence } else { $last + 1 }
            $dropped = [long]$State.JournalDropped
            $complete = $firstRetained -le $after + 1 -and $failuresSince -eq 0
            if (!$peek) { Set-FakeJournalBaseline $State $State.DocumentUid $path $snapshot $last $failures }
        }
        else {
            $baselineExisted = $null -ne $State.JournalBaseline
            # Pre-P2-20 diff (unchanged replies): sources only, snapshot order, changed always empty.
            $current = [ordered]@{}
            foreach ($source in (Get-FakeSnapshot $State).sources) { $current[[string]$source.unique_id] = [string]$source.category }
            $base = [ordered]@{}
            if ($baselineExisted) { $base = $State.JournalBaseline }
            $added = @(foreach ($uid in @($current.Keys)) { if (!$base.Contains($uid)) { [ordered]@{ unique_id = $uid; category = $current[$uid] } } })
            $removed = @(foreach ($uid in @($base.Keys)) { if (!$current.Contains($uid)) { [ordered]@{ unique_id = $uid; category = $base[$uid] } } })
            if (!$peek) { $State.JournalBaseline = $current }
            $diff = [ordered]@{ diff_version = 1; document_unique_id = $State.DocumentUid; added = $added; removed = $removed; changed = @() }
        }
        $report = [ordered]@{ journal_version = 1; document_unique_id = $State.DocumentUid; document_path = $path; baseline_sequence = $baselineSequence; current_sequence = $currentSequence; after_sequence = $afterSequence; baseline_existed = $baselineExisted; peek = $peek
            journal_complete = $complete; failures_since_baseline = $failuresSince; has_more = $hasMore; next_after_sequence = $nextAfter; entries = $entries; diff = $diff }
        return ConvertTo-FakeResponseJson ([ordered]@{ status = 'succeeded'; verification = 'unverified'; attached = $true; dropped = $dropped; skipped_add_in = $State.SkippedAddIn; failures = $failures; unidentified = 0; report = $report })
    } finally { if ($null -ne $document) { $document.Dispose() } }
}
