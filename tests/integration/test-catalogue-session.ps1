# C04 headless checks for scripts/owner-catalogue-steps.ps1 (plain assertions, no Pester).
# Always: envelopes, operation ids, reference picking and the 17-step v1 sequence (-V1Only) against an in-process fake
# executor, including fault cases; then the P1-06 one-run sequence (v1 first and unchanged, then every later group):
# all pass -> per-group counts and summary line; one failing group -> later groups still run and the outcome names it;
# a lost pipe -> nothing more is sent. P1-11 (formas, extrusion, transformar, copia, before the destructive group):
# every step checked against the Core contracts read from core/Bim.Core (catalogue command, refusal code, client-side
# code, save_copy reason, ReuseOf), exact arguments and outcomes, ordering and dependencies, the document path switch to
# the copy, no path outside .bim (no copy of a non-test document) and fault cases. P1-14 (copia, after save_copy):
# document.save_as of the open copy into .bim/native-runs with the hash and post-save path readback, the repeat refused
# target_exists, a target in an owner-enabled folder refused outside_copies_root (the test lists its own folder in
# .bim/revit-enabled-roots.txt when that file is absent, and removes it afterwards), the switch to the new file and
# fault cases. P4-14 (end of documentacion): the documentation update of a moved test wall through the CLI doc-update
# verb (a dry run, then --execute --expected-document with that plan's sha256; first realizing the default
# documentation of a BIM-IR fixture of the wall and its door, then the move regenerating the door tag), its requests,
# plan files and reports, against an in-process stand-in for doc-update (fake-doc-update.ps1); a reply_lost entry stops
# the run, a refusal (dependent_unknown, doc_update_plan_changed) stops only the update. P4-16: the first realized map
# (the wall and door) comes from the CLI doc-realized verb on the run's own record (stand-in in fake-doc-update.ps1)
# and its output file is what doc-update --realized reads; a realized_* refusal stops the run.
# P4-17: before the first --execute, read-only name queries (views, sheets, schedules); a default documentation name
# that already exists in the test copy fails doc-up-realize with doc_update_name_collision, nothing sent.
# Runs in CI through
# scripts/verify.ps1 (catalogue-session, and catalogue-session-cli with the real CLI); never Revit.
# With -Dotnet and -CliDll: the whole one-run sequence through the real CLI
# "revit-command" verb (and Invoke-CatalogueWire for journal.read) against a fake add-in pipe, proving every envelope
# passes the Core schema and guards and that the invalid arc never reaches the pipe (the P4-14 steps through the real
# doc-update verb, plans and reports kept in the run folder), then a dead pipe stopping the run.
# Revit itself is never involved; native behaviour stays unverified until the owner session runs.
param([string]$Dotnet, [string]$CliDll)
$ErrorActionPreference = 'Stop'
$root = Split-Path (Split-Path $PSScriptRoot)
. "$root/scripts/owner-catalogue-steps.ps1"
. "$PSScriptRoot/fake-revit-command-executor.ps1"
# P4-14: the in-process stand-in for the CLI doc-update verb (Invoke-FakeDocUpdate).
. "$PSScriptRoot/fake-doc-update.ps1"
$failures = [Collections.Generic.List[string]]::new()
function Assert([bool]$Condition, [string]$Message) { if (!$Condition) { $failures.Add($Message) } }
# P9-74: this script's ::notice lines go through Add-TestNotice, which only buffers them; $testAnnotated records each
# line actually written as a CI annotation. GitHub keeps 10 notices per step (the first ones): the in-process run
# prints its notices as plain log lines (the real-CLI run repeats the same checks), and the real-CLI run annotates its
# notices once, at its end, with the P9-38 '231 steps' notice first (Write-TestNoticesOrdered), so it is never dropped.
$testNotices = [Collections.Generic.List[string]]::new()
$testAnnotated = [Collections.Generic.List[string]]::new()
function Write-TestNotices([string[]]$Lines) {
    foreach ($line in $Lines) {
        if ($env:GITHUB_ACTIONS) { Write-Host $line; $testAnnotated.Add($line) } else { Write-Host "notice: $line" }
    }
}
function Add-TestNotice([string]$Line) { $testNotices.Add($Line) }
function Write-TestNoticesOrdered {
    $first = @($testNotices | Where-Object { $_ -clike '::notice title=P9-38 *' })
    Write-TestNotices (@($first) + @($testNotices | Where-Object { $_ -cnotlike '::notice title=P9-38 *' }))
}
# P9-76: runs $NoticeBody (dot-sourced: it runs in this function's scope, so its variables are not seen after it) and
# then, in a finally, $NoticeWrite (by default Write-TestNoticesOrdered), so a throw in the body still writes the
# buffered notices; the throw then goes on.
function Invoke-TestNoticesFinally([scriptblock]$NoticeBody, [scriptblock]$NoticeWrite = { Write-TestNoticesOrdered }) {
    try { . $NoticeBody } finally { & $NoticeWrite }
}
# P9-78: the ::error annotation line naming the first 12 failures (one line each, joined by %0A).
function Get-TestFailureSummary([string]$SummaryTitle, [string[]]$SummaryLines) {
    '::error title=' + $SummaryTitle + '::' + ((@($SummaryLines | Select-Object -First 12) | ForEach-Object { $_ -replace '[\r\n]+', ' ' }) -join '%0A')
}
# P9-78: runs the real-CLI body through Invoke-TestNoticesFinally (the notices are written first). A throw in it
# would end the script before its closing ::error summary, so it is added to $RealCliFailures (first), the summary
# is written by $RealCliSummaryWrite (in CI: Write-Host), and the throw goes on. (Parameter names are kept apart
# from the body's variables: the body is dot-sourced below this function's scope and sees them.)
function Invoke-TestRealCliBody([Collections.Generic.List[string]]$RealCliFailures, [string]$RealCliTitle, [scriptblock]$RealCliBody,
    [scriptblock]$RealCliNoticeWrite = { Write-TestNoticesOrdered }, [scriptblock]$RealCliSummaryWrite = { param($line) if ($env:GITHUB_ACTIONS) { Write-Host $line } }) {
    try { Invoke-TestNoticesFinally $RealCliBody $RealCliNoticeWrite } catch {
        $RealCliFailures.Insert(0, "P9-78: the real-CLI run threw: $($_.Exception.Message -replace '[\r\n]+', ' ')")
        & $RealCliSummaryWrite (Get-TestFailureSummary $RealCliTitle $RealCliFailures)
        throw
    }
}
# P9-76: the lines of $Text that write a ::notice line directly (Write-Host, Write-Output or [Console]::WriteLine of a
# string starting with it, also with -Object/-InputObject or in parentheses) instead of through Add-TestNotice;
# comment lines are skipped. P9-78: a bare string statement starting with it (pipeline output: at the line's start,
# after ; or {, or after return) is found too; an assignment or a comparison with such a string is not.
function Find-TestRawNotices([string]$Text) {
    $pattern = '((Write-Host|Write-Output|\[Console\]::WriteLine)(\s+-(Object|InputObject))?|^|[;{]|\breturn)\s*\(?\s*["'']::' + 'notice'
    @($Text -split '\r?\n' | Where-Object { $_ -notmatch '^\s*#' -and $_ -cmatch $pattern })
}
# P9-76: scripts/verify.ps1 runs every gate in one CI step, and GitHub keeps only the first 10 notices of a step. This
# script's notices are among them only while no gate before $Gate prints one: this scans the sources each earlier gate
# runs (its .ps1 file, or the project folder of a 'dotnet run --project'; build lines run nothing) for '::notice'.
# Scanned lists each source looked at, Printing the ones holding '::notice' ($Self, this script, is skipped).
function Get-TestNoticeGatesBefore([string]$VerifyText, [string]$Gate, [string]$Root, [string]$Self) {
    $out = @{ Found = $false; Scanned = [Collections.Generic.List[string]]::new(); Printing = [Collections.Generic.List[string]]::new() }
    $marker = '::' + 'notice'
    foreach ($line in $VerifyText -split '\r?\n') {
        if ($line -cmatch "Invoke-EvidenceCommand $([regex]::Escape($Gate)) ") { $out.Found = $true; break }
        if ($line -cnotmatch 'Invoke-EvidenceCommand ' -or $line -clike "*'build-'*") { continue }
        foreach ($m in [regex]::Matches($line, '"\$(?<base>root|PSScriptRoot)/(?<rel>[^"]+)"')) {
            $base = if ($m.Groups['base'].Value -ceq 'root') { $Root } else { [IO.Path]::Combine($Root, 'scripts') }
            $path = [IO.Path]::GetFullPath([IO.Path]::Combine($base, $m.Groups['rel'].Value))
            if ($path -ceq [IO.Path]::GetFullPath($Self)) { continue }
            $files = if ([IO.Directory]::Exists($path)) {
                @(Get-ChildItem -LiteralPath $path -Recurse -File -Include '*.cs', '*.ps1', '*.py' | Where-Object { $_.FullName -notmatch '[\\/](bin|obj)[\\/]' } | ForEach-Object { $_.FullName })
            } elseif ([IO.File]::Exists($path) -and $path -match '\.(ps1|cs|py)$') { @($path) } else { @() }
            foreach ($file in $files) {
                $out.Scanned.Add($file)
                if ([IO.File]::ReadAllText($file).Contains($marker)) { $out.Printing.Add($file) }
            }
        }
    }
    $out
}

$stamp = '20261030T120000Z'
$documentUid = '0a1b2c3d-4e5f-6071-8293-a4b5c6d7e8f9-0000abcd'
# The in-process run uses its own temporary tree <temp>/bim-catalogue-session-<guid>/.bim (native-runs/<run> with the
# test document; its own revit-enabled-roots.txt listing an existing owner folder): it never reads or writes the
# repository's .bim/revit-enabled-roots.txt. The fake writes the save_copy and save_as files next to the test document.
$inProcessTree = [IO.Path]::GetFullPath((Join-Path ([IO.Path]::GetTempPath()) ('bim-catalogue-session-' + [guid]::NewGuid())))
$inProcessBim = [IO.Path]::Combine($inProcessTree, '.bim')
$inProcessDirectory = [IO.Path]::Combine($inProcessBim, 'native-runs', 'catalogue-test-' + [guid]::NewGuid())
New-Item -ItemType Directory -Force $inProcessDirectory | Out-Null
$documentPath = Join-Path $inProcessDirectory 'BIM-Agentic-Test.rvt'
# The test document exists on disk like the owner's copy (c-as-save checks the previous file is still there).
[IO.File]::WriteAllBytes($documentPath, [byte[]]@())
$inProcessOwnerRoot = [IO.Path]::Combine($inProcessBim, 'owner-enabled')
New-Item -ItemType Directory -Force $inProcessOwnerRoot | Out-Null
[IO.File]::WriteAllText([IO.Path]::Combine($inProcessBim, 'revit-enabled-roots.txt'), "# in-process test owner file`n$inProcessOwnerRoot`n", [Text.UTF8Encoding]::new($false))

# The real-CLI pass reads the repository's owner file (the CLI does). When it is absent the test creates it with
# CreateNew (never overwriting one that appears meanwhile) listing <repo>/.bim/catalogue-owner-root-<guid> (never
# created: the refusal comes first), and removes it only if it still holds exactly what the test wrote. An existing
# owner file is never touched; if it lists no usable owner folder, c-as-outside is expected blocked, not failed.
$enabledRootsFile = Join-Path $root '.bim/revit-enabled-roots.txt'
$testOwnerRoot = [IO.Path]::GetFullPath((Join-Path $root ('.bim/catalogue-owner-root-' + [guid]::NewGuid())))
$testOwnerText = "# written by tests/integration/test-catalogue-session.ps1 (removed when it ends)`n$testOwnerRoot`n"
function Enter-TestOwnerRoot([string]$File, [string]$Text) {
    try { $stream = [IO.File]::Open($File, [IO.FileMode]::CreateNew, [IO.FileAccess]::Write, [IO.FileShare]::None) } catch { return $false }
    try { $bytes = [Text.UTF8Encoding]::new($false).GetBytes($Text); $stream.Write($bytes, 0, $bytes.Length) } finally { $stream.Dispose() }
    return $true
}
function Exit-TestOwnerRoot([bool]$Created, [string]$File, [string]$Text) {
    if (!$Created) { return }
    try { if ([IO.File]::ReadAllText($File, [Text.UTF8Encoding]::new($false)) -ceq $Text) { Remove-Item -LiteralPath $File -Force } } catch { $null = $_ }
}
# CreateNew never overwrites and the cleanup leaves a file whose content changed.
$probeFile = [IO.Path]::Combine($inProcessBim, 'probe-owner.txt')
$probeFirst = Enter-TestOwnerRoot $probeFile 'one'
$probeSecond = Enter-TestOwnerRoot $probeFile 'two'
Assert ($probeFirst -and !$probeSecond -and [IO.File]::ReadAllText($probeFile) -eq 'one') 'Enter-TestOwnerRoot creates the file once and never overwrites it'
[IO.File]::WriteAllText($probeFile, 'changed by someone else')
Exit-TestOwnerRoot $true $probeFile 'one'
Assert (Test-Path -LiteralPath $probeFile) 'Exit-TestOwnerRoot keeps a file whose content changed'
Exit-TestOwnerRoot $true $probeFile 'changed by someone else'
Assert (!(Test-Path -LiteralPath $probeFile)) 'Exit-TestOwnerRoot removes the file it wrote'
# The in-process checks run inside try; finally removes that folder even when a check throws.
try {

# --- Envelope and operation id ---
$id = New-CatalogueOperationId $stamp 2 'wall-arc'
Assert ($id -eq 'c04-20261030T120000Z-r2-wall-arc') "operation id format: $id"
$rejected = $false; try { New-CatalogueOperationId $stamp 1 'bad key' | Out-Null } catch { $rejected = $true }
Assert $rejected 'operation id with a space accepted'
$envelope = New-CatalogueEnvelope $id $documentPath $documentUid 'query.levels' $null | ConvertFrom-Json
Assert ($envelope.protocol_version -eq 1 -and $envelope.command -eq 'query.levels' -and $envelope.document.unique_id -eq $documentUid) 'envelope members'
Assert (@($envelope.args.PSObject.Properties).Count -eq 0) 'query args must be {}'
$floor = New-CatalogueEnvelope 'x1' $documentPath $documentUid 'floor.create' ([ordered]@{ boundary = @($script:CatalogueRectangle | ForEach-Object { , @($_[0], $_[1]) }) }) | ConvertFrom-Json
Assert (@($floor.args.boundary).Count -eq 4 -and @($floor.args.boundary[2]).Count -eq 2 -and $floor.args.boundary[2][0] -eq 6000 -and $floor.args.boundary[2][1] -eq 4000) 'floor boundary must be four [x, y] pairs'

# --- Picking ---
$wallTypes = '{"readback":{"wall_types":[{"name":"Curtain","unique_id":"c","kind":"Curtain"},{"name":"Stack","unique_id":"s","kind":"Stacked"},{"name":"Generic","unique_id":"b","kind":"Basic"},{"name":"Generic 2","unique_id":"b2","kind":"Basic"}]}}' | ConvertFrom-Json
Assert ((Select-CatalogueWallType $wallTypes) -eq 'b') 'first Basic wall type'
$doors = '{"readback":{"category":"door","family_symbols":[{"unique_id":"f","wall_hosted":false},{"unique_id":"h","wall_hosted":true}]}}' | ConvertFrom-Json
Assert ((Select-CatalogueHostedSymbol $doors 'door') -eq 'h') 'first wall-hosted symbol'
$rejected = $false; try { Select-CatalogueHostedSymbol $doors 'window' | Out-Null } catch { $rejected = $true }
Assert $rejected 'symbol query for another category accepted'
$floors = '{"readback":{"floor_types":[{"name":"Foundation Slab 300","unique_id":"x"},{"name":"Generic 150mm","unique_id":"g"}]}}' | ConvertFrom-Json
Assert ((Select-CatalogueFloorType $floors) -eq 'g') 'foundation floor type picked'
$rejected = $false; try { Select-CatalogueLevel ('{"readback":{"levels":[]}}' | ConvertFrom-Json) | Out-Null } catch { $rejected = $true }
Assert $rejected 'empty level list accepted'

# --- Sequence against the in-process fake ---
# -All runs every group (the owner one-run sequence); default is v1 only. -NoWire leaves out the journal.read invoker,
# -NoDocUpdate the doc-update stand-in. -Wrap / -WireWrap / -DocWrap (param index, key, json, inner) can stand in front of the fake
# CLI / wire invoker. Returns @{ Result; Fake; DocUpdate } (the fake add-in and doc-update states).
function Invoke-FakeSequence([hashtable]$Faults = @{}, [switch]$All, [switch]$NoWire, [switch]$NoDocUpdate, [scriptblock]$Wrap, [scriptblock]$WireWrap, [scriptblock]$DocWrap) {
    $fake = New-FakeRevitState $documentUid $Faults
    $fake.DocumentPath = $documentPath
    $docFake = New-FakeDocUpdate $fake $inProcessDirectory $Faults
    $invoke = { param($index, $key, $json) $text = Invoke-FakeRevitCommand $fake $json; @{ output = $text; exit_code = $(if (($text | ConvertFrom-Json).status -eq 'succeeded') { 0 } else { 1 }); timed_out = $false } }
    $wire = { param($index, $key, $line) $text = Invoke-FakeRevitWire $fake $line; @{ output = $text; exit_code = $(if (($text | ConvertFrom-Json).status -eq 'succeeded') { 0 } else { 1 }); timed_out = $false } }
    if ($Wrap) { $inner = $invoke; $invoke = { param($index, $key, $json) & $Wrap $index $key $json $inner } }
    if ($WireWrap) { $innerWire = $wire; $wire = { param($index, $key, $line) & $WireWrap $index $key $line $innerWire } }
    $parameters = @{ Stamp = $stamp; Run = 1; DocumentPath = $documentPath; DocumentUid = $documentUid; Invoke = $invoke; V1Only = !$All }
    if (!$NoWire) { $parameters['InvokeWire'] = $wire }
    $docInvoke = { param($index, $key, $json) Invoke-FakeDocUpdate $docFake $index $key $json }
    # -DocWrap (param index, key, json, inner) can stand in front of the doc-update stand-in.
    if ($DocWrap) { $innerDoc = $docInvoke; $docInvoke = { param($index, $key, $json) & $DocWrap $index $key $json $innerDoc } }
    if (!$NoDocUpdate) { $parameters['InvokeDocUpdate'] = $docInvoke }
    $result = Invoke-CatalogueSequence @parameters
    return @{ Result = $result; Fake = $fake; DocUpdate = $docFake }
}
$clean = Invoke-FakeSequence
$counts = $clean.Result.counts
Assert ($counts.total -eq 17 -and $counts.passed -eq 17) ("clean fake run: " + (($clean.Result.steps | Where-Object { !$_.passed } | ForEach-Object { "$($_.key): $($_.reason)" }) -join '; '))
Assert ((Format-CatalogueResult $counts) -eq 'Catálogo: 17/17 pasos OK') "result line: $(Format-CatalogueResult $counts)"
$steps = $clean.Result.steps
$operationIds = @($steps | ForEach-Object { $_.operation_id })
Assert (@($operationIds | Select-Object -Unique).Count -eq 15) 'operation ids: 15 distinct (retry and conflict reuse the curved wall id)'
Assert (@($operationIds | Where-Object { $_ -notlike "c04-$stamp-r1-*" }).Count -eq 0) 'operation ids must carry the session stamp and run'
$arc = $steps | Where-Object { $_.key -eq 'wall-arc' }
$retry = $steps | Where-Object { $_.key -eq 'wall-arc-retry' }
Assert ($retry.operation_id -eq $arc.operation_id -and $retry.response.receipt.replayed -eq $true -and $retry.response.created[0] -eq $arc.response.created[0]) 'retry must replay the same element'
Assert (($steps | Where-Object { $_.key -eq 'wall-arc-conflict' }).request.args.curve.radius_mm -eq 3500) 'conflict request must change the radius'
$walls = @($steps | Where-Object { $_.key -like 'wall-*' -and $_.key -notlike 'wall-arc*' })
Assert ($walls.Count -eq 4) 'four straight walls'
for ($i = 0; $i -lt 4; $i++) {
    $next = $walls[($i + 1) % 4].request.args.curve
    $current = $walls[$i].request.args.curve
    Assert ($current.end[0] -eq $next.start[0] -and $current.end[1] -eq $next.start[1]) "rectangle not closed at wall $($i + 1)"
}
$levelUid = $clean.Result.picked.level
Assert (@($steps | Where-Object { $_.command -ne 'query.levels' -and $_.request -and $_.request.args.PSObject.Properties['level'] -and $_.request.args.level -ne $levelUid }).Count -eq 0) 'every write must use the picked level'
$door = $steps | Where-Object { $_.key -eq 'door' }
$window = $steps | Where-Object { $_.key -eq 'window' }
Assert ($door.request.args.host_wall_uid -eq $clean.Result.picked['wall-south'] -and !$door.request.args.PSObject.Properties['sill_mm']) 'door host and no sill'
Assert ($window.request.args.sill_mm -eq 900 -and $window.request.args.host_wall_uid -eq $clean.Result.picked['wall-east']) 'window host and sill'
Assert (($steps | Where-Object { $_.key -eq 'room' }).request.args.name -eq 'Prueba') 'room name'
Assert (@($steps | Where-Object { $null -eq $_.elapsed_ms }).Count -eq 0) 'every sent step records elapsed ms'

# Fault cases: the checks must notice them.
$noFlag = (Invoke-FakeSequence @{ ReplayNotFlagged = $true }).Result
Assert (!($noFlag.steps | Where-Object { $_.key -eq 'wall-arc-retry' }).passed -and $noFlag.counts.passed -eq 16) 'replay without replayed=true must fail'
$duplicate = (Invoke-FakeSequence @{ ReplayNewElement = $true }).Result
Assert (!($duplicate.steps | Where-Object { $_.key -eq 'wall-arc-retry' }).passed) 'replay with a new element must fail'
$radius = (Invoke-FakeSequence @{ WrongRadius = $true }).Result
Assert (!($radius.steps | Where-Object { $_.key -eq 'wall-arc' }).passed -and $radius.counts.passed -lt 17) 'wrong readback radius must fail'
# Missing dependency: no levels means nothing that needs a level is sent.
$noLevels = { param($index, $key, $json) if ($key -eq 'query-levels') { @{ output = '{"status":"succeeded","code":"ok","field":null,"detail":null,"created":[],"modified":[],"deleted":[],"readback":{"levels":[]},"receipt":null,"warnings":[]}'; exit_code = 0; timed_out = $false } } else { @{ output = 'not json'; exit_code = 1; timed_out = $false } } }
$blocked = Invoke-CatalogueSequence -Stamp $stamp -Run 1 -DocumentPath $documentPath -DocumentUid $documentUid -Invoke $noLevels -V1Only
Assert ($blocked.counts.passed -eq 0 -and ($blocked.steps | Where-Object { $_.key -eq 'wall-south' }).request -eq $null) 'steps without a level must not be sent'
# Timeout: completion unknown, nothing after it is sent.
$timeout = { param($index, $key, $json) if ($index -eq 6) { @{ output = ''; exit_code = $null; timed_out = $true } } else { $text = Invoke-FakeRevitCommand $fakeForTimeout $json; @{ output = $text; exit_code = 0; timed_out = $false } } }
$fakeForTimeout = New-FakeRevitState $documentUid
$timedOut = Invoke-CatalogueSequence -Stamp $stamp -Run 1 -DocumentPath $documentPath -DocumentUid $documentUid -Invoke $timeout -V1Only
Assert ($timedOut.counts.passed -eq 5 -and $timedOut.counts.not_sent -eq 11) "timeout must stop the sequence: $($timedOut.counts | ConvertTo-Json -Compress)"
# Evidence must serialize.
$evidence = [ordered]@{ steps = $clean.Result.steps; counts = $clean.Result.counts } | ConvertTo-Json -Depth 20
Assert (($evidence | ConvertFrom-Json).steps.Count -eq 17) 'evidence JSON round trip'
Assert ($clean.Result.groups.Count -eq 1 -and (Format-CatalogueSummary $clean.Result) -eq 'Catálogo: 17/17 pasos OK') "v1-only summary line: $(Format-CatalogueSummary $clean.Result)"

# --- P1-06 one-run sequence: v1 first and unchanged, then every later group ---
$groupKeys = @('v1', 'v2', 'vistas', 'snapshot', 'consultas', 'estructura', 'documentacion', 'diario', 'formas', 'extrusion', 'suelos', 'recintos', 'pdf', 'alzados', 'duplicados', 'detalle', 'columnas', 'llamadas', 'bordes', 'matrices', 'barandas', 'aberturas', 'enlazar', 'platea', 'transformar', 'copia', 'modificar')
# P4-14: the documentation update at the end of the documentation group; its deletes run inside the doc-update verb
# (no element.delete step of the session), its four doc-update calls are steps of their own.
# P4-16: doc-up-elements runs doc-realized on the run's own record before the first doc-update.
# P4-17: three read-only name queries (views, sheets, schedules) between the reviewed dry run and its --execute.
$docUpNames = @('doc-up-names-views', 'doc-up-names-sheets', 'doc-up-names-schedules')
$docUpExpected = @('doc-up-wall', 'doc-up-door', 'doc-up-elements', 'doc-up-realize-plan') + $docUpNames + @('doc-up-realize', 'doc-up-move', 'doc-up-update-plan', 'doc-up-update', 'doc-up-stale-gone', 'doc-up-tag-new')
$docUpCalls = @('doc-up-realize-plan', 'doc-up-realize', 'doc-up-update-plan', 'doc-up-update')
function Get-FailedSteps($Result) { (@($Result.steps | Where-Object { !$_.passed } | ForEach-Object { "[$($_.group)] $($_.key): $($_.reason)" }) -join '; ') }
function Get-Group($Result, [string]$Key) { @($Result.groups | Where-Object { $_.key -eq $Key })[0] }
$fullRun = Invoke-FakeSequence -All
$full = $fullRun.Result
Assert ((@($full.groups | ForEach-Object { $_.key }) -join ',') -eq ($groupKeys -join ',')) "group order: $(@($full.groups | ForEach-Object { $_.key }) -join ',')"
Assert ($full.all_passed -and $full.overall.failed -eq 0 -and $null -eq $full.aborted) "clean one-run fake: $(Get-FailedSteps $full)"
Assert ($full.counts.total -eq 17 -and $full.counts.passed -eq 17) "v1 counts keep their meaning in a one-run: $($full.counts | ConvertTo-Json -Compress)"
foreach ($group in @($full.groups)) { Assert ($group.total -gt 0 -and $group.passed -eq $group.total -and $group.not_sent -eq 0) "group $($group.key): $($group.passed)/$($group.total), not sent $($group.not_sent)" }
Assert ($full.overall.total -eq (@($full.groups | ForEach-Object { $_.total }) | Measure-Object -Sum).Sum -and $full.overall.total -eq @($full.steps).Count) 'overall total is the sum of the groups'
$v1Keys = (@($clean.Result.steps | ForEach-Object { $_.key }) -join ',')
Assert ((@($full.steps | Select-Object -First 17 | ForEach-Object { $_.key }) -join ',') -eq $v1Keys -and @($full.steps | Select-Object -First 17 | Where-Object { $_.group -ne 'v1' }).Count -eq 0) 'the 17 v1 steps come first, unchanged'
Assert ((@($full.steps | Select-Object -First 17 | ForEach-Object { $_.operation_id }) -join ',') -eq (@($clean.Result.steps | ForEach-Object { $_.operation_id }) -join ',')) 'v1 operation ids unchanged in a one-run'
$summary = Format-CatalogueSummary $full
$expectedGroups = (@($full.groups | Where-Object { $_.key -ne 'v1' } | ForEach-Object { "$($_.key) $($_.total)/$($_.total)" }) -join ', ')
Assert ($summary -eq "Catálogo: 17/17 pasos OK; grupos: $expectedGroups; total $($full.overall.total)/$($full.overall.total); resultado: TODO OK") "one-run summary line: $summary"
$destructive = @($full.steps | Where-Object { $_.command -eq 'element.delete' -or $_.command -eq 'element.set_parameter' })
Assert ($destructive.Count -ge 5 -and @($destructive | Where-Object { $_.group -ne 'modificar' }).Count -eq 0) 'modify/delete steps only in the last group (the P4-14 documentation update deletes only inside doc-update)'
$lastWrite = @($full.steps | Where-Object { $_.group -ne 'modificar' } | Select-Object -Last 1)[0]
Assert ($lastWrite.index -lt @($full.steps | Where-Object { $_.group -eq 'modificar' } | Select-Object -First 1)[0].index) 'the destructive group runs last'
# P1-13: the fake add-in issues query.elements cursors exactly as core RevitElementQueryCursor (pinned vector shared
# with tests/revit-commands/ElementQueryCursor.cs), and q-walls-next follows the next_cursor of q-walls-limit.
$vector = 'eyJ2IjoxLCJkb2N1bWVudCI6IjYwZjkxZGFmLTNkZDctNDI4My1hODZkLTI0MTM3YjczZjNkYS0wMDAxZmQwYiIsImZpbHRlciI6IjBjYjIxNzZkNmNlODg4ZjA1OGMxNmY0MzNkNTNkNjIyMmM0M2JiNjU4OTA4NjljYTZlNWZiNzFiYTAwOWE0MzYiLCJhZnRlciI6NDA5NywiY2hlY2siOiI5MTcwMjNkMDlkYWZlYjEzMzBkMTRjMjM5OGMzYzg2OSJ9'
Assert ((New-FakeCursor '60f91daf-3dd7-4283-a86d-24137b73f3da-0001fd0b' (Get-FakeFilterDigest 'OST_Walls' $null @()) 4097) -eq $vector -and (Get-FakeCursorAfter $vector) -eq 4097) 'the fake add-in cursor equals the core cursor vector'
$limitPage = @($full.steps | Where-Object { $_.key -eq 'q-walls-limit' })[0]
$nextPage = @($full.steps | Where-Object { $_.key -eq 'q-walls-next' })[0]
Assert ($null -ne $nextPage -and $nextPage.passed -and $null -ne $limitPage.response.readback.next_cursor -and [string]$nextPage.request.args.cursor -eq [string]$limitPage.response.readback.next_cursor -and $null -eq $nextPage.response.readback.next_cursor) "q-walls-next follows the next_cursor of q-walls-limit to the last page: $(if ($nextPage) { $nextPage.reason })"
$keys = @($full.steps | ForEach-Object { $_.key })
Assert (@($keys | Select-Object -Unique).Count -eq $keys.Count) 'step keys are unique'
foreach ($command in @('roof.create_footprint', 'stair.create', 'curtain_wall.create', 'floor.create_opening', 'view.create_section', 'view.create_3d', 'query.snapshot', 'query.elements', 'query.inspect', 'query.structural_types', 'grid.create', 'structural_column.create', 'structural_beam.create', 'foundation.create_isolated', 'foundation.create_wall', 'family_instance.place', 'query.title_blocks', 'dimension.create_linear', 'tag.create', 'schedule.create', 'sheet.create', 'sheet.place_view', 'journal.read', 'element.set_parameter', 'element.delete')) {
    Assert (@($full.steps | Where-Object { $_.command -eq $command -and $_.passed }).Count -ge 1) "one-run covers $command"
}
$roof = @($full.steps | Where-Object { $_.key -eq 'v2-roof' })[0]
Assert ($roof.comparisons.Count -ge 5 -and @($roof.comparisons | Where-Object { !$_.ok }).Count -eq 0 -and @($roof.comparisons | Where-Object { $null -eq $_.requested }).Count -eq 0) 'steps record requested vs observed rows'
$journal = @($full.steps | Where-Object { $_.command -eq 'journal.read' })
Assert ($journal.Count -eq 5 -and @($journal | Where-Object { $_.request.Operation -ne 'journal.read' -or $null -ne $_.operation_id }).Count -eq 0) 'journal.read goes as a wire line, not a catalogue envelope'
$peeks = @($full.steps | Where-Object { $_.key -like 'j-peek-*' })
Assert ($peeks.Count -eq 2 -and $peeks[1].request.Journal.peek -eq $true) 'peek option on the wire line'
$deleteDry = @($full.steps | Where-Object { $_.key -eq 'm-delete-dry' })[0]
$deleteReal = @($full.steps | Where-Object { $_.key -eq 'm-delete' })[0]
Assert ((@($deleteReal.request.args.confirm_dependents) -join ',') -eq (@($deleteDry.response.readback.delete.dependents) -join ',') -and @($deleteDry.response.readback.delete.dependents).Count -ge 1) 'the real delete confirms exactly the dry-run dependents'
Assert (@($full.steps | Where-Object { $_.key -eq 'm-height-dry' })[0].request.args.dry_run -eq $true) 'dry run flag on the wire'
$fullEvidence = [ordered]@{ steps = $full.steps; counts = $full.counts; groups = $full.groups; overall = $full.overall } | ConvertTo-Json -Depth 24
Assert (@(($fullEvidence | ConvertFrom-Json).steps).Count -eq $full.overall.total) 'one-run evidence JSON round trip'

# One failing group: the later groups still run; the outcome names the failed group.
$roofFails = (Invoke-FakeSequence @{ FailCommands = @('roof.create_footprint') } -All).Result
Assert (!$roofFails.all_passed -and (Get-Group $roofFails 'v2').failed -eq 1 -and $roofFails.counts.passed -eq 17) "failing roof: $(Get-FailedSteps $roofFails)"
foreach ($key in @($groupKeys | Select-Object -Skip 2)) { Assert ((Get-Group $roofFails $key).failed -eq 0 -and (Get-Group $roofFails $key).not_sent -eq 0) "group $key must still run after a v2 failure: $(Get-FailedSteps $roofFails)" }
Assert ((Format-CatalogueSummary $roofFails) -like '*resultado: FALLÓ en v2') "failure summary: $(Format-CatalogueSummary $roofFails)"
Assert (@($roofFails.steps | Where-Object { $_.key -eq 'v2-roof' })[0].reason -like '*transaction_failed*') 'failure reason carries the code'
$sectionFails = (Invoke-FakeSequence @{ FailCommands = @('view.create_section') } -All).Result
$sectionOthers = @($sectionFails.steps | Where-Object { !$_.passed -and $_.key -ne 'views-section' })
# P9-16: the detail items drawn in that section are the only other steps that cannot pass, and they are not sent; P9-18:
# nor is the callout of that section.
Assert ((Get-Group $sectionFails 'vistas').failed -eq 1 -and (@($sectionOthers | ForEach-Object { $_.key }) -join ',') -eq 'n-text-section,n-lines-section,n-region-section,n-flat-point,l-callout-section' -and @($sectionOthers | Where-Object { $null -ne $_.request }).Count -eq 0 -and (Format-CatalogueSummary $sectionFails) -like '*resultado: FALLÓ en vistas, detalle, llamadas') "failing section: $(Get-FailedSteps $sectionFails)"
$slope = (Invoke-FakeSequence @{ RoofSlopeOff = $true } -All).Result
$slopeReason = [string]@($slope.steps | Where-Object { $_.key -eq 'v2-roof' })[0].reason
Assert ($slope.overall.failed -eq 1 -and $slopeReason -like '*se pidió 4*se observó 0*') "readback mismatch reports requested vs observed: $slopeReason"
$unstable = (Invoke-FakeSequence @{ SnapshotUnstable = $true } -All).Result
Assert ((Get-Group $unstable 'snapshot').failed -eq 1 -and !@($unstable.steps | Where-Object { $_.key -eq 'snap-2' })[0].passed -and $unstable.overall.failed -eq 1) "snapshots that differ must fail snap-2 only: $(Get-FailedSteps $unstable)"
$noWire = (Invoke-FakeSequence -All -NoWire).Result
Assert ((Get-Group $noWire 'diario').failed -eq 5 -and (Get-Group $noWire 'modificar').failed -eq 0 -and $null -eq $noWire.aborted) "without a wire invoker only the journal reads fail: $(Get-FailedSteps $noWire)"
Assert ((Format-CatalogueSummary $noWire) -like '*resultado: FALLÓ en diario') "no-wire summary: $(Format-CatalogueSummary $noWire)"

# A lost pipe (the CLI answers pipe_connect_timeout) stops the run: nothing after that step is sent, in any group.
$deadLine = '{"status":"failed","code":"pipe_connect_timeout","field":"pipe_name","detail":"no add-in listening on this process pipe","created":[],"modified":[],"deleted":[],"readback":null,"receipt":null,"warnings":[]}'
$deadState = @{ On = $false }
$deadWrap = { param($index, $key, $json, $inner) if ($key -eq 'snap-1') { $deadState.On = $true }; if ($deadState.On) { return @{ output = $deadLine; exit_code = 1; timed_out = $false } }; & $inner $index $key $json }
$dead = (Invoke-FakeSequence -All -Wrap $deadWrap).Result
$deadStep = @($dead.steps | Where-Object { $_.key -eq 'snap-1' })[0]
$after = @($dead.steps | Where-Object { $_.index -gt $deadStep.index })
Assert ($null -ne $dead.aborted -and !$deadStep.passed -and $deadStep.reason -like '*pipe_connect_timeout*') "lost pipe must stop the run: $($dead.aborted)"
Assert ($after.Count -gt 0 -and @($after | Where-Object { $null -ne $_.request }).Count -eq 0) 'no step after a lost pipe is sent (journal wire steps included)'
Assert ((Get-Group $dead 'v1').passed -eq 17 -and (Get-Group $dead 'v2').failed -eq 0 -and (Get-Group $dead 'vistas').failed -eq 0) 'groups before the lost pipe keep their results'
Assert ((Format-CatalogueSummary $dead) -like '*DETENIDO*pipe_connect_timeout*') "lost-pipe summary: $(Format-CatalogueSummary $dead)"
# P1-17: a write whose reply timed out (the CLI answers pipe_read_timeout) stops the run as unknown completion; nothing after it is sent.
$stalledLine = '{"status":"failed","code":"pipe_read_timeout","field":"pipe_name","detail":"outcome_unknown: no reply within 1800000 ms after the write was sent","created":[],"modified":[],"deleted":[],"readback":null,"receipt":null,"warnings":[]}'
$stalledState = @{ On = $false }
$stalled = (Invoke-FakeSequence -All -Wrap { param($index, $key, $json, $inner) if ($key -eq 'door') { $stalledState.On = $true }; if ($stalledState.On) { return @{ output = $stalledLine; exit_code = 1; timed_out = $false } }; & $inner $index $key $json }).Result
$stalledStep = @($stalled.steps | Where-Object { $_.key -eq 'door' })[0]
$afterStalled = @($stalled.steps | Where-Object { $_.index -gt $stalledStep.index })
Assert ($null -ne $stalled.aborted -and !$stalledStep.passed -and $stalledStep.reason -like '*pipe_read_timeout*no se sabe si terminó*') "a read timeout must stop the run as unknown completion: $($stalled.aborted)"
Assert ($afterStalled.Count -gt 0 -and @($afterStalled | Where-Object { $null -ne $_.request }).Count -eq 0) 'no step after a read timeout is sent (no automatic retry)'
Assert ((Format-CatalogueSummary $stalled) -like '*DETENIDO*pipe_read_timeout*') "read-timeout summary: $(Format-CatalogueSummary $stalled)"
# Review follow-ups: both wall faces, section crop/origin, locale-free parameters, refusal field and detail.
$faces = @($full.steps | Where-Object { $_.key -like 'doc-dim-walls-*' })
Assert ($faces.Count -eq 2 -and @($faces | Where-Object { $_.passed }).Count -eq 2 -and $faces[0].request.args.wall_face -eq 'interior' -and $faces[1].request.args.wall_face -eq 'exterior') 'wall dimensions on both faces'
Assert (@($faces[1].comparisons | Where-Object { $_.check -like '*2 x espesor*' -and $_.ok -and $_.requested -eq 400 }).Count -eq 1) 'exterior and interior differ by twice the wall width'
$section = @($full.steps | Where-Object { $_.key -eq 'views-section' })[0]
Assert (@($section.comparisons | Where-Object { $_.check -like 'recorte:*' -or $_.check -like 'origen:*' }).Count -eq 3) 'section checks crop x/z spans and origin y'
Assert (@($full.steps | Where-Object { $_.key -eq 'm-comments' })[0].request.args.parameter.built_in -eq 'ALL_MODEL_INSTANCE_COMMENTS') 'Comments set by built-in id'
Assert (@(@($full.steps | Where-Object { $_.key -eq 'q-params' })[0].request.args.parameters) -notcontains 'Comments') 'no localized parameter name in q-params'
foreach ($key in @('m-readonly', 'm-delete-unconfirmed')) { $refusal = @($full.steps | Where-Object { $_.key -eq $key })[0]; Assert ($refusal.passed -and @($refusal.comparisons | Where-Object { $_.ok }).Count -eq 2) "$key checks field and detail" }
$wrongField = (Invoke-FakeSequence -All -Wrap { param($index, $key, $json, $inner) $reply = & $inner $index $key $json; if ($key -eq 'm-readonly') { $reply.output = $reply.output.Replace('"field":"args.parameter"', '"field":"args.value"') }; $reply }).Result
Assert ((Get-Group $wrongField 'modificar').failed -eq 1 -and [string]@($wrongField.steps | Where-Object { $_.key -eq 'm-readonly' })[0].reason -like '*campo rechazado*args.value*') "a refusal on another field must fail: $(Get-FailedSteps $wrongField)"
$scheduleFails = (Invoke-FakeSequence @{ FailCommands = @('schedule.create') } -All).Result
Assert ([string]@($scheduleFails.steps | Where-Object { $_.key -eq 'doc-schedule' })[0].reason -like '*transaction_failed*interfaz en inglés*') 'schedule failure names the English UI precondition'
Assert (@($full.steps | Where-Object { $_.key -eq 'j-baseline' })[0].passed -and @(@($full.steps | Where-Object { $_.key -eq 'j-baseline' })[0].comparisons | Where-Object { $_.check -like '*baseline_existed*' }).Count -eq 1) 'first journal read has no baseline'
$conflictFake = New-FakeRevitState $documentUid
$conflictFake.DocumentPath = $documentPath
Assert ((Invoke-FakeRevitWire $conflictFake (New-CatalogueWireLine '/other/BIM-Agentic-Test.rvt' 'journal.read' $null)) -like '*document_conflict*') 'fake journal.read refuses another document path'

# Missing fixture preconditions are blocked, not failed.
$noColumns = (Invoke-FakeSequence @{ NoStructuralTypes = @('column') } -All).Result
$structure = Get-Group $noColumns 'estructura'
# P9-17: the columnas group lists structural column types too, for its crossed-category refusal: two more blocked steps.
Assert ($structure.blocked -eq 2 -and $structure.failed -eq 0 -and (Get-Group $noColumns 'columnas').blocked -eq 2 -and $noColumns.overall.failed -eq 0 -and !$noColumns.all_passed) "missing column type blocks 2 steps in each of estructura and columnas: $(Get-FailedSteps $noColumns)"
Assert ((@($noColumns.steps | Where-Object { $_.blocked } | ForEach-Object { $_.key }) -join ',') -eq 's-types-column,s-column,col-structural-types,col-structural-as-arch') "blocked steps: $(@($noColumns.steps | Where-Object { $_.blocked } | ForEach-Object { $_.key }) -join ',')"
Assert ([string]@($noColumns.steps | Where-Object { $_.key -eq 's-column' })[0].reason -like '*bloqueado*column*') 'a blocked dependent names the missing precondition'
$noColumnsLine = Format-CatalogueSummary $noColumns
Assert ($noColumnsLine -like '*estructura 10/12 (2 bloqueados)*' -and $noColumnsLine -like '*columnas 7/9 (2 bloqueados)*' -and $noColumnsLine -like '*resultado: OK con bloqueados: estructura (2), columnas (2)' -and $noColumnsLine -notlike '*FALLÓ*' -and $noColumnsLine -notlike '*TODO OK*') "blocked-only summary: $noColumnsLine"
$oneLevel = (Invoke-FakeSequence @{ SingleLevel = $true } -All).Result
Assert ($oneLevel.overall.failed -eq 0 -and (Get-Group $oneLevel 'v2').blocked -eq 3 -and (Get-Group $oneLevel 'estructura').blocked -eq 4 -and $oneLevel.counts.passed -eq 17) "one level blocks the roof, stair, column, beam and footing: $(Get-FailedSteps $oneLevel)"
$mixed = (Invoke-FakeSequence @{ NoStructuralTypes = @('column'); FailCommands = @('roof.create_footprint') } -All).Result
Assert ((Format-CatalogueSummary $mixed) -like '*resultado: FALLÓ en v2; bloqueados en estructura (2), columnas (2)') "failed and blocked summary: $(Format-CatalogueSummary $mixed)"
$joinedBlocked = Join-CatalogueResults @($noColumns)
Assert ($joinedBlocked.overall.blocked -eq 4 -and !$joinedBlocked.all_passed -and (Format-CatalogueSummary $joinedBlocked) -like '*OK con bloqueados*') 'session totals keep blocked counts'

# A lost pipe on the journal.read wire line stops the run too.
$wireDead = @{ On = $false }
$wireDeadLine = '{"status":"failed","code":"pipe_io_error","field":"pipe_name","detail":"IOException: broken pipe","created":[],"modified":[],"deleted":[],"readback":null,"receipt":null,"warnings":[]}'
$deadJournal = (Invoke-FakeSequence -All -WireWrap { param($index, $key, $line, $inner) if ($key -eq 'j-after') { $wireDead.On = $true }; if ($wireDead.On) { return @{ output = $wireDeadLine; exit_code = 1; timed_out = $false } }; & $inner $index $key $line }).Result
$jAfter = @($deadJournal.steps | Where-Object { $_.key -eq 'j-after' })[0]
Assert ($null -ne $deadJournal.aborted -and $deadJournal.aborted -like '*pipe_io_error*' -and !$jAfter.passed -and @($deadJournal.steps | Where-Object { $_.index -gt $jAfter.index -and $null -ne $_.request }).Count -eq 0) "lost wire pipe must stop the run: $($deadJournal.aborted)"
Assert (@($deadJournal.steps | Where-Object { $_.key -in 'j-baseline', 'j-wall' -and $_.passed }).Count -eq 2 -and (Get-Group $deadJournal 'modificar').not_sent -eq (Get-Group $deadJournal 'modificar').total) 'journal steps before it kept, the destructive group never sent'

# v1 only: a lost pipe also stops the remaining v1 steps (new in P1-06; before, each later step was still sent).
$v1Dead = @{ On = $false }
$v1DeadRun = (Invoke-FakeSequence -Wrap { param($index, $key, $json, $inner) if ($key -eq 'door') { $v1Dead.On = $true }; if ($v1Dead.On) { return @{ output = $deadLine; exit_code = 1; timed_out = $false } }; & $inner $index $key $json }).Result
$doorStep = @($v1DeadRun.steps | Where-Object { $_.key -eq 'door' })[0]
Assert ($v1DeadRun.groups.Count -eq 1 -and $null -ne $v1DeadRun.aborted -and $v1DeadRun.counts.passed -eq $doorStep.index - 1 -and $v1DeadRun.counts.not_sent -eq 17 - $doorStep.index) "v1-only lost pipe: $($v1DeadRun.counts | ConvertTo-Json -Compress)"
Assert ((Format-CatalogueSummary $v1DeadRun) -eq "Catálogo: $($doorStep.index - 1)/17 pasos OK; DETENIDO: $($v1DeadRun.aborted)") "v1-only stopped line: $(Format-CatalogueSummary $v1DeadRun)"
# Session totals over several runs.
$joined = Join-CatalogueResults @($full, $roofFails)
Assert ($joined.counts.passed -eq 34 -and (Get-Group $joined 'v2').failed -eq 1 -and $joined.overall.total -eq 2 * $full.overall.total -and !$joined.all_passed) 'session totals sum the runs by group'

# --- P1-11: direct shapes, extrusion roofs, move/copy/rotate/mirror and document.save_copy (before the destructive group) ---
function Get-Step($Result, [string]$Key) { @($Result.steps | Where-Object { $_.key -eq $Key }) | Select-Object -First 1 }
function Get-StepField($Result, [string]$Key, [string]$Field) { Get-CatalogueMember (Get-Step $Result $Key) $Field }
function Get-RequestValue($Result, [string]$Key, [string]$Path) { Get-CataloguePath (Get-StepField $Result $Key 'request') $Path }
# A group summary member without indexing (no group yet answers $null).
function Get-GroupField($Result, [string]$Key, [string]$Field) { Get-CatalogueMember (@($Result.groups | Where-Object { $_.key -eq $Key }) | Select-Object -First 1) $Field }

# The Core contracts, read from the C# source (no build needed): catalogue command names, typed refusal codes, the
# client-side codes (refused by the CLI before the pipe) and the document.save_copy reason prefixes.
$coreSource = (Get-ChildItem -LiteralPath (Join-Path $root 'core/Bim.Core') -Filter '*.cs' | Sort-Object Name | ForEach-Object { [IO.File]::ReadAllText($_.FullName) }) -join "`n"
function Get-CoreClassBody([string]$Class) {
    $match = [regex]::Match($coreSource, "(?s)\bclass $Class\b.*?\n\}")
    if ($match.Success) { return $match.Value }
    return ''
}
function Get-CoreConstants([string]$Class) {
    $map = [ordered]@{}
    foreach ($m in [regex]::Matches((Get-CoreClassBody $Class), 'const string (\w+)\s*=\s*"([^"]*)"')) { $map[$m.Groups[1].Value] = $m.Groups[2].Value }
    return $map
}
function Get-CoreList([string]$Class, [string]$Property) {
    $constants = Get-CoreConstants $Class
    $list = [regex]::Match((Get-CoreClassBody $Class), "(?s)\b$Property \{ get; \} = new\[\]\s*\{(.*?)\};")
    $set = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
    foreach ($id in [regex]::Matches($list.Groups[1].Value, '\w+')) { if ($constants.Contains($id.Value)) { $null = $set.Add($constants[$id.Value]) } }
    return , $set
}
$catalogue = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
foreach ($m in [regex]::Matches($coreSource, 'new RevitCommandSpec\(\s*(?:"(?<name>[^"]+)"|(?<class>\w+)\.(?<member>\w+))')) {
    if ($m.Groups['name'].Success) { $null = $catalogue.Add($m.Groups['name'].Value) }
    else { $constants = Get-CoreConstants $m.Groups['class'].Value; if ($constants.Contains($m.Groups['member'].Value)) { $null = $catalogue.Add($constants[$m.Groups['member'].Value]) } }
}
Assert ($catalogue.Count -ge 60 -and $catalogue.Contains('wall.create') -and $catalogue.Contains('element.mirror') -and $catalogue.Contains('document.save_copy') -and $catalogue.Contains('roof.create_extrusion')) "catalogue command names parsed from core/Bim.Core: $($catalogue.Count)"
$codes = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
foreach ($class in 'RevitCommandCodes', 'RevitTransformCodes', 'RevitRotateMirrorCodes', 'RevitViewDuplicateCodes', 'RevitDetailItemCodes', 'RevitFamilyCodes', 'RevitCalloutCodes', 'RevitSlabEdgeCodes', 'RevitArrayCodes', 'RevitRailingCodes', 'RevitWallOpeningCodes', 'RevitWallAttachCodes', 'RevitFoundationSlabCodes') { foreach ($value in (Get-CoreConstants $class).Values) { $null = $codes.Add($value) } }
$clientSide = Get-CoreList 'RevitCommandCodes' 'ClientSide'
$copyReasons = Get-CoreList 'RevitSaveCopyGuard' 'Reasons'
$saveAsReasons = Get-CoreList 'RevitSaveAsGuard' 'Reasons'
Assert ($codes.Contains('element_not_rotatable') -and $codes.Contains('document_conflict') -and $clientSide.Contains('arc_collinear') -and $clientSide.Contains('save_copy_refused') -and $clientSide.Contains('save_as_refused') -and !$clientSide.Contains('reference_not_found')) "refusal codes parsed from core/Bim.Core: $($codes.Count) codes, $($clientSide.Count) client-side"
Assert ($copyReasons.Count -eq 9 -and $copyReasons.Contains('outside_copies_root') -and $copyReasons.Contains('target_exists')) "save_copy reasons parsed from core/Bim.Core: $(@($copyReasons) -join ',')"
Assert ($saveAsReasons.Count -eq 13 -and $saveAsReasons.Contains('outside_copies_root') -and $saveAsReasons.Contains('target_exists') -and $catalogue.Contains('document.save_as')) "save_as reasons parsed from core/Bim.Core: $(@($saveAsReasons) -join ',')"

# Every step of the one-run list against those contracts: a catalogue command (journal.read is the wire line), a typed
# refusal code that exists, client-side refusals only with client-side codes, save_copy reasons that exist, ReuseOf
# naming an earlier step of the same command, unique keys.
$seen = @{}
$clientKeys = [Collections.Generic.List[string]]::new()
foreach ($group in (Get-CatalogueGroups)) {
    foreach ($spec in $group.Steps) {
        $key = [string]$spec.Key
        $isWire = $spec.ContainsKey('Wire') -and $spec.Wire
        $isDocUpdate = $spec.ContainsKey('DocUpdate') -and $spec.DocUpdate
        $isDocRealized = $spec.ContainsKey('DocRealized') -and $spec.DocRealized
        Assert (!($isDocUpdate -and $isDocRealized) -and !($isWire -and $isDocRealized)) "[$($group.Key)] ${key}: one channel per step"
        if ($isWire) { Assert ($spec.Command -eq 'journal.read') "[$($group.Key)] ${key}: only journal.read goes as a wire line" }
        # P4-14: a doc-update step is one call of the CLI verb, not a catalogue envelope.
        elseif ($isDocUpdate) { Assert ($spec.Command -eq 'doc-update' -and $key -in $docUpCalls) "[$($group.Key)] ${key}: only the P4-14 calls go through doc-update" }
        # P4-16: the doc-realized call (offline CLI verb on the run record) is the one step before the first doc-update.
        elseif ($isDocRealized) { Assert ($spec.Command -eq 'doc-realized' -and $key -eq 'doc-up-elements') "[$($group.Key)] ${key}: only doc-up-elements goes through doc-realized" }
        else { Assert ($catalogue.Contains([string]$spec.Command)) "[$($group.Key)] ${key}: $($spec.Command) is not a catalogue command" }
        if ($spec.Expect.ContainsKey('Code')) { Assert ($spec.Expect.Status -eq 'failed' -and $codes.Contains([string]$spec.Expect.Code)) "[$($group.Key)] ${key}: expected code $($spec.Expect.Code) is not a Core refusal code" }
        else { Assert ($spec.Expect.Status -eq 'succeeded') "[$($group.Key)] ${key}: a failure must name its code" }
        if ($spec.ContainsKey('ClientSide') -and $spec.ClientSide) {
            $clientKeys.Add($key)
            Assert (!$isWire -and $spec.Expect.ContainsKey('Code') -and $clientSide.Contains([string]$spec.Expect.Code)) "[$($group.Key)] ${key}: a client-side refusal must expect a RevitCommandCodes.ClientSide code"
        }
        if ($spec.ContainsKey('Reason')) {
            $reasonOk = ($spec.Command -eq 'document.save_copy' -and $spec.Expect.Code -eq 'save_copy_refused' -and $copyReasons.Contains([string]$spec.Reason)) -or ($spec.Command -eq 'document.save_as' -and $spec.Expect.Code -eq 'save_as_refused' -and $saveAsReasons.Contains([string]$spec.Reason))
            Assert $reasonOk "[$($group.Key)] ${key}: reason $($spec.Reason) is not a RevitSaveCopyGuard / RevitSaveAsGuard reason of $($spec.Command)"
        }
        if ($spec.ContainsKey('ReuseOf')) { Assert ($seen.ContainsKey($spec.ReuseOf) -and $seen[$spec.ReuseOf] -eq $spec.Command) "[$($group.Key)] ${key}: ReuseOf $($spec.ReuseOf) must be an earlier step of the same command" }
        Assert (!$seen.ContainsKey($key)) "duplicate step key $key"
        $seen[$key] = $spec.Command
    }
}
Assert (($clientKeys -join ',') -eq 'invalid-arc,f-bowtie,x-closed,r-separator-crossed,r-shaft-one-level,e-pdf-repeated,a-side-repeated,n-region-crossed,col-no-top,l-callout-flat,b-edge-twice,m-count-one,m-angle-zero,h-gap,h-crossed,h-short,o-narrow,o-flat,at-self,at-middle,pl-bowtie,pl-two-points,t-move-zero,t-rotate-full,c-outside,c-save-again,c-as-outside,c-as-save-again') "client-side refusal steps: $($clientKeys -join ',')"

# The new groups: steps in order with their exact outcome (ok or the typed refusal code), each passing in the clean run.
$p111Groups = [ordered]@{
    formas = @('f-box', 'f-extrusion', 'f-bowtie')
    extrusion = @('x-roof-types', 'x-barrel', 'x-barrel-reversed', 'x-barrel-diagonal', 'x-closed')
    transformar = @('t-wall', 't-move', 't-move-retry', 't-move-zero', 't-copy', 't-rotate', 't-rotate-door', 't-rotate-full', 't-mirror')
    copia = @('c-outside', 'c-save', 'c-save-again', 'c-levels-copy', 'c-levels-source', 'c-pdf-clean', 'c-as-outside', 'c-as-save', 'c-as-save-again', 'c-as-levels-new', 'c-as-levels-previous')
}
foreach ($entry in $p111Groups.GetEnumerator()) {
    $inGroup = (@($full.steps | Where-Object { $_.group -eq $entry.Key } | ForEach-Object { $_.key }) -join ',')
    Assert ($inGroup -eq ($entry.Value -join ',')) "group $($entry.Key) steps in order: $inGroup"
}
$p111Outcomes = [ordered]@{
    'f-box' = 'ok'; 'f-extrusion' = 'ok'; 'f-bowtie' = 'boundary_self_intersecting'
    'x-roof-types' = 'ok'; 'x-barrel' = 'ok'; 'x-barrel-reversed' = 'ok'; 'x-barrel-diagonal' = 'ok'; 'x-closed' = 'args_invalid'
    't-wall' = 'ok'; 't-move' = 'ok'; 't-move-retry' = 'ok'; 't-move-zero' = 'length_invalid'; 't-copy' = 'ok'; 't-rotate' = 'ok'; 't-rotate-door' = 'element_not_rotatable'; 't-rotate-full' = 'angle_invalid'; 't-mirror' = 'ok'
    'c-outside' = 'save_copy_refused'; 'c-save' = 'ok'; 'c-save-again' = 'save_copy_refused'; 'c-levels-copy' = 'ok'; 'c-levels-source' = 'document_conflict'; 'c-pdf-clean' = 'ok'
    'c-as-outside' = 'save_as_refused'; 'c-as-save' = 'ok'; 'c-as-save-again' = 'save_as_refused'; 'c-as-levels-new' = 'ok'; 'c-as-levels-previous' = 'document_conflict'
}
foreach ($entry in $p111Outcomes.GetEnumerator()) {
    $step = Get-Step $full $entry.Key
    $code = [string](Get-CatalogueMember (Get-CatalogueMember $step 'response') 'code')
    Assert ($null -ne $step -and $step.passed -and $code -eq $entry.Value) "P1-11 step $($entry.Key) must pass answering $($entry.Value): $(if ($step) { "$code / $($step.reason)" } else { 'missing' })"
}
foreach ($command in @('direct_shape.create', 'roof.create_extrusion', 'element.move', 'element.copy', 'element.rotate', 'element.mirror', 'document.save_copy', 'document.save_as')) {
    Assert (@($full.steps | Where-Object { $_.command -eq $command -and $_.passed -and [string](Get-CatalogueMember $_.response 'code') -eq 'ok' }).Count -ge 1) "one-run covers $command with a success"
}
$lastNew = $full.steps | Where-Object { $_.group -in @($p111Groups.Keys) } | Select-Object -Last 1
$firstModify = $full.steps | Where-Object { $_.group -eq 'modificar' } | Select-Object -First 1
$lastJournal = $full.steps | Where-Object { $_.group -eq 'diario' } | Select-Object -Last 1
Assert ($null -ne $lastNew -and $lastNew.index -lt $firstModify.index -and $lastNew.index -gt $lastJournal.index) 'the P1-11 groups run after the journal and before the destructive group'
Assert (@($full.steps | Where-Object { $_.group -in @($p111Groups.Keys) -and $_.command -in 'element.delete', 'element.set_parameter' }).Count -eq 0) 'no delete or parameter change in the P1-11 groups'

# Exact arguments: three barrel planes (axis-aligned, reversed, diagonal) with the same open arc profile and extents.
function Get-PlaneDirection($Result, [string]$Key) {
    $s = @(Get-RequestValue $Result $Key 'args.plane.start'); $e = @(Get-RequestValue $Result $Key 'args.plane.end')
    if ($s.Count -ne 2 -or $e.Count -ne 2) { return @(0, 0) }
    return @(([double]$e[0] - [double]$s[0]), ([double]$e[1] - [double]$s[1]))
}
$axis = Get-PlaneDirection $full 'x-barrel'
$reversed = Get-PlaneDirection $full 'x-barrel-reversed'
$diagonal = Get-PlaneDirection $full 'x-barrel-diagonal'
Assert ($axis[0] -gt 0 -and $axis[1] -eq 0 -and $reversed[0] -lt 0 -and $reversed[1] -eq 0 -and $diagonal[0] -ne 0 -and $diagonal[1] -ne 0) "barrel planes: axis-aligned $($axis -join ','), reversed $($reversed -join ','), diagonal $($diagonal -join ',')"
foreach ($key in 'x-barrel', 'x-barrel-reversed', 'x-barrel-diagonal') {
    $sentProfile = @(Get-RequestValue $full $key 'args.profile')
    Assert ($sentProfile.Count -eq 1 -and (Get-CatalogueMember $sentProfile[0] 'kind') -eq 'arc' -and $null -ne (Get-CatalogueMember $sentProfile[0] 'through') -and (Get-RequestValue $full $key 'args.extrusion_start_mm') -eq 0 -and (Get-RequestValue $full $key 'args.extrusion_end_mm') -eq 4000 -and (Get-RequestValue $full $key 'args.level') -eq $full.picked['level']) "$key sends one open arc, extents 0..4000 on the walls' level"
    Assert (@(Get-StepField $full $key 'comparisons' | Where-Object { $null -ne $_ -and $_.ok }).Count -ge 8) "$key records requested vs observed rows"
}
# Move, copy, rotate and mirror act on their own test wall (the rotation on its copy) and on the v1 door only for the refusal.
$testWall = Get-CatalogueFirstCreated (Get-StepField $full 't-wall' 'response')
$wallCopy = Get-CatalogueFirstCreated (Get-StepField $full 't-copy' 'response')
$doorUid = Get-CatalogueFirstCreated (Get-StepField $full 'door' 'response')
Assert ($testWall -and $wallCopy -and $testWall -ne $wallCopy) 'the copy is a new element'
foreach ($pair in @(@('t-move', $testWall), @('t-move-retry', $testWall), @('t-copy', $testWall), @('t-rotate', $wallCopy), @('t-mirror', $testWall), @('t-rotate-door', $doorUid))) {
    Assert ([string](Get-CatalogueFirst (Get-RequestValue $full $pair[0] 'args.element_uids')) -eq $pair[1]) "$($pair[0]) targets the expected element"
}
Assert ((Get-StepField $full 't-move-retry' 'operation_id') -eq (Get-StepField $full 't-move' 'operation_id') -and (Get-CataloguePath (Get-StepField $full 't-move-retry' 'response') 'receipt.replayed') -eq $true) 'the move retry replays (the wall moves once)'
Assert ((Get-RequestValue $full 't-mirror' 'args.keep_original') -eq $true -and (Get-RequestValue $full 't-rotate' 'args.angle_deg') -eq 90) 'mirror keeps the original, rotation is 90 degrees'

# document.save_copy: copy next to the test document, refusal outside .bim/native-runs, target_exists on the repeat; then
# every later request names the copy (Revit re-points the open document), except the two that name the source on purpose.
$copyPath = [IO.Path]::Combine([IO.Path]::GetDirectoryName($documentPath), "BIM-Agentic-Test-c04-$stamp-r1-copia.rvt")
$saveAsPath = [IO.Path]::Combine([IO.Path]::GetDirectoryName($documentPath), "BIM-Agentic-Test-c04-$stamp-r1-guardado.rvt")
$ownerRootUsed = if (Get-Command Get-CatalogueOwnerRoot -ErrorAction SilentlyContinue) { Get-CatalogueOwnerRoot $documentPath } else { $null }
# S1: the refused target lies in a folder that does not exist under the owner folder, so a guard regression would stop
# at folder_missing (and Revit's SaveAs would fail) instead of writing into the owner's folder.
$asOutsideFolder = if ($ownerRootUsed) { [IO.Path]::Combine($ownerRootUsed, "bim-agentic-no-existe-$stamp-r1") } else { $null }
$asOutsidePath = if ($ownerRootUsed) { [IO.Path]::Combine($asOutsideFolder, "BIM-Agentic-Test-c04-$stamp-r1-fuera-como.rvt") } else { $null }
$outsidePath = [IO.Path]::Combine([IO.Path]::GetDirectoryName([IO.Path]::GetDirectoryName([IO.Path]::GetDirectoryName($documentPath))), "BIM-Agentic-Test-c04-$stamp-r1-fuera.rvt")
Assert ((Get-RequestValue $full 'c-save' 'args.path') -eq $copyPath -and (Get-RequestValue $full 'c-save-again' 'args.path') -eq $copyPath -and (Get-RequestValue $full 'c-outside' 'args.path') -eq $outsidePath) "save_copy targets: $(Get-RequestValue $full 'c-save' 'args.path') / $(Get-RequestValue $full 'c-outside' 'args.path')"
Assert ((Get-StepField $full 'c-save-again' 'operation_id') -eq (Get-StepField $full 'c-save' 'operation_id')) 'the repeat reuses the save operation_id (refused target_exists, not replayed)'
foreach ($key in 'c-outside', 'c-save-again') { Assert (@(Get-StepField $full $key 'comparisons' | Where-Object { $null -ne $_ -and $_.ok }).Count -eq 2) "$key checks the refused field and reason" }
Assert ([string](Get-CataloguePath (Get-StepField $full 'c-outside' 'response') 'detail') -like 'outside_copies_root:*' -and [string](Get-CataloguePath (Get-StepField $full 'c-save-again' 'response') 'detail') -like 'target_exists:*') 'save_copy refusals carry their reason prefix'
$saveChecks = @(Get-StepField $full 'c-save' 'comparisons' | Where-Object { $null -ne $_ })
Assert (@($saveChecks | Where-Object { $_.check -like '*sha256*' -and $_.ok }).Count -ge 2 -and @($saveChecks | Where-Object { !$_.ok }).Count -eq 0) 'c-save compares the read sha256 with the file on disk'
Assert ((Test-Path -LiteralPath $copyPath -PathType Leaf) -and !(Test-Path -LiteralPath $outsidePath)) 'the copy exists next to the test document and nothing was written outside .bim/native-runs'
$saveIndex = [int](Get-StepField $full 'c-save' 'index')
$saveAsIndex = [int](Get-StepField $full 'c-as-save' 'index')
# P4-16: doc-realized (offline, on the run record) names no document path, only the document UniqueId (checked below).
$wrongDocument = @($full.steps | Where-Object { $null -ne $_.request -and $_.command -ne 'doc-realized' } | Where-Object {
    $named = if ($_.command -eq 'journal.read') { [string](Get-CatalogueMember $_.request 'DocumentPath') } elseif ($_.command -eq 'doc-update') { [string](Get-CataloguePath $_.request 'bindings.document.path') } else { [string](Get-CataloguePath $_.request 'document.path') }
    $wanted = if ($_.index -gt $saveAsIndex -and $_.key -notin 'c-as-save-again', 'c-as-levels-previous') { $saveAsPath }
    elseif ($_.index -gt $saveIndex -and $_.key -notin 'c-save-again', 'c-levels-source') { $copyPath } else { $documentPath }
    $named -ne $wanted })
Assert ($wrongDocument.Count -eq 0) "document.path per step (the source until c-save, then the copy, after c-as-save the new file): $(@($wrongDocument | ForEach-Object { $_.key }) -join ',')"

# P1-14 document.save_as: the open copy saved as a new file next to it (hash and post-save path readback), the repeat
# refused target_exists before the pipe, a target in an owner-enabled folder refused outside_copies_root.
Assert ($null -ne $asOutsidePath -and $ownerRootUsed -eq $inProcessOwnerRoot) "an owner-enabled folder outside .bim/native-runs is listed for the outside_copies_root refusal: $ownerRootUsed"
Assert ((Get-RequestValue $full 'c-as-save' 'args.path') -eq $saveAsPath -and (Get-RequestValue $full 'c-as-save-again' 'args.path') -eq $saveAsPath -and (Get-RequestValue $full 'c-as-outside' 'args.path') -eq $asOutsidePath) "save_as targets: $(Get-RequestValue $full 'c-as-save' 'args.path') / $(Get-RequestValue $full 'c-as-outside' 'args.path')"
Assert ((Get-RequestValue $full 'c-as-save' 'document.path') -eq $copyPath -and (Get-RequestValue $full 'c-as-outside' 'document.path') -eq $copyPath) 'save_as is sent naming the copy Revit has open'
Assert ((Get-StepField $full 'c-as-save-again' 'operation_id') -eq (Get-StepField $full 'c-as-save' 'operation_id') -and (Get-RequestValue $full 'c-as-save-again' 'document.path') -eq $copyPath) 'the save_as repeat is the same request (operation_id and previous document path), refused target_exists, not replayed'
foreach ($key in 'c-as-outside', 'c-as-save-again') { Assert (@(Get-StepField $full $key 'comparisons' | Where-Object { $null -ne $_ -and $_.ok }).Count -eq 2) "$key checks the refused field and reason" }
Assert ([string](Get-CataloguePath (Get-StepField $full 'c-as-outside' 'response') 'detail') -like 'outside_copies_root:*' -and [string](Get-CataloguePath (Get-StepField $full 'c-as-save-again' 'response') 'detail') -like 'target_exists:*') 'save_as refusals carry their reason prefix'
$asChecks = @(Get-StepField $full 'c-as-save' 'comparisons' | Where-Object { $null -ne $_ })
Assert (@($asChecks | Where-Object { $_.check -like '*sha256*' -and $_.ok }).Count -ge 2 -and @($asChecks | Where-Object { $_.check -like '*anterior*' -and $_.ok }).Count -ge 2 -and @($asChecks | Where-Object { !$_.ok }).Count -eq 0) "c-as-save compares the hash with the file on disk and reads back the previous path: $(@($asChecks | ForEach-Object { $_.check }) -join ' | ')"
Assert ((Get-RequestValue $full 'c-as-levels-new' 'document.path') -eq $saveAsPath -and (Get-RequestValue $full 'c-as-levels-previous' 'document.path') -eq $copyPath) 'the post-save probes name the new file (ok) and the previous one (document_conflict)'
Assert ((Test-Path -LiteralPath $saveAsPath -PathType Leaf) -and (Test-Path -LiteralPath $copyPath -PathType Leaf) -and @(Get-ChildItem -LiteralPath $inProcessOwnerRoot -Force).Count -eq 0) 'the new file exists next to the copy, the copy is kept and nothing was written in the owner folder'
Assert ($full.picked['document_switched_by'] -eq 'c-as-save' -and $full.picked['document_path'] -eq $saveAsPath -and $full.picked['save_as_path'] -eq $saveAsPath -and $full.picked['save_as_previous'] -eq $copyPath) "the evidence records the switch to the new file: $($full.picked['document_switched_by']) $($full.picked['document_path'])"
$bimRoot = $inProcessBim + [IO.Path]::DirectorySeparatorChar
$runsRoot = [IO.Path]::Combine($inProcessBim, 'native-runs') + [IO.Path]::DirectorySeparatorChar
$pathsNamed = @($full.steps | Where-Object { $null -ne $_.request -and $_.command -notin 'journal.read', 'doc-realized' } | ForEach-Object { if ($_.command -eq 'doc-update') { [string](Get-CataloguePath $_.request 'bindings.document.path') } else { [string](Get-CataloguePath $_.request 'document.path') }; if ($_.command -in 'document.save_copy', 'document.save_as') { [string](Get-CataloguePath $_.request 'args.path') } })
$badPaths = @($pathsNamed | Where-Object { [IO.Path]::GetFileName($_) -cnotmatch '\ABIM-Agentic-Test[A-Za-z0-9._-]*\.rvt\z' -or (!([IO.Path]::GetFullPath($_)).StartsWith($runsRoot, [StringComparison]::Ordinal) -and $_ -ne $outsidePath -and $_ -ne $asOutsidePath) })
Assert ($pathsNamed.Count -gt 0 -and $badPaths.Count -eq 0) "every path a request names is a BIM-Agentic-Test*.rvt under .bim/native-runs (or one of the two refused outside targets): $($badPaths -join ', ')"
Assert ($outsidePath.StartsWith($bimRoot, [StringComparison]::Ordinal)) 'the refused save_copy target lies directly under .bim'

# A document that is not a test copy under .bim/native-runs is never saved as a copy: the copy steps are not sent.
foreach ($notCopy in @([IO.Path]::GetFullPath((Join-Path $root 'Proyectos/Cliente/Modelo.rvt')), [IO.Path]::GetFullPath((Join-Path $root 'otra-carpeta/BIM-Agentic-Test.rvt')))) {
    $otherFake = New-FakeRevitState $documentUid
    $otherInvoke = { param($index, $key, $json) $text = Invoke-FakeRevitCommand $otherFake $json; @{ output = $text; exit_code = $(if (($text | ConvertFrom-Json).status -eq 'succeeded') { 0 } else { 1 }); timed_out = $false } }
    $other = Invoke-CatalogueSequence -Stamp $stamp -Run 1 -DocumentPath $notCopy -DocumentUid $documentUid -Invoke $otherInvoke
    $copySteps = @($other.steps | Where-Object { $_.group -eq 'copia' })
    Assert ($copySteps.Count -eq 11 -and @($copySteps | Where-Object { $null -ne $_.request }).Count -eq 0 -and [string](Get-StepField $other 'c-save' 'reason') -like '*no es una copia de prueba*' -and [string](Get-StepField $other 'c-as-outside' 'reason') -like '*no es una copia de prueba*' -and [string](Get-StepField $other 'c-as-save' 'reason') -like '*no es una copia de prueba*') "no save_copy or save_as for $notCopy : $(@($copySteps | ForEach-Object { "$($_.key)=$($_.reason)" }) -join '; ')"
}

# Faults the checks must notice.
$hashOff = (Invoke-FakeSequence @{ SaveCopyHashOff = $true } -All).Result
Assert (!(Get-StepField $hashOff 'c-save' 'passed') -and [string](Get-StepField $hashOff 'c-save' 'reason') -like '*sha256*' -and $null -eq (Get-StepField $hashOff 'c-save-again' 'request')) "a read sha256 that differs from the file must fail c-save: $(Get-StepField $hashOff 'c-save' 'reason')"
Assert ((Get-StepField $hashOff 'c-levels-copy' 'passed') -and (Get-StepField $hashOff 'c-levels-source' 'passed') -and (Get-GroupField $hashOff 'modificar' 'failed') -eq 0) "Revit re-pointed the document anyway: later steps name the copy: $(Get-FailedSteps $hashOff)"
Assert ((Get-RequestValue $hashOff 'c-as-save' 'document.path') -eq $copyPath -and $hashOff.picked['save_as_previous'] -eq $copyPath -and $full.picked['save_as_previous'] -eq $copyPath) 'after c-save the run names the copy until save_as'
# A save refused before Save As: the probe naming the copy is refused (document_conflict), nothing switches, the
# destructive group runs on the source.
$noCopy = (Invoke-FakeSequence @{ FailCommands = @('document.save_copy') } -All).Result
Assert (!(Get-StepField $noCopy 'c-save' 'passed') -and @('c-save-again', 'c-levels-source' | Where-Object { $null -ne (Get-StepField $noCopy $_ 'request') }).Count -eq 0) "a failed save sends no step that needs the copy: $(Get-FailedSteps $noCopy)"
Assert ((Get-RequestValue $noCopy 'c-levels-copy' 'document.path') -eq $copyPath -and !(Get-StepField $noCopy 'c-levels-copy' 'passed') -and [string](Get-CataloguePath (Get-StepField $noCopy 'c-levels-copy' 'response') 'code') -eq 'document_conflict' -and (Get-RequestValue $noCopy 'c-as-save' 'document.path') -eq $documentPath -and $noCopy.picked['save_as_previous'] -eq $documentPath) "the probe names the copy and is refused when Revit never saved it: $(Get-StepField $noCopy 'c-levels-copy' 'reason')"
Assert ((Get-GroupField $noCopy 'modificar' 'failed') -eq 0 -and (Get-StepField $noCopy 'c-as-save' 'passed') -and (Get-RequestValue $noCopy 'm-delete' 'document.path') -eq $saveAsPath) "without a copy save_as starts from the source and the destructive group runs on the new file: $(Get-FailedSteps $noCopy)"
# A save that fails after Save As already re-pointed the document (CheckWritten or readback failure): the probe
# naming the copy succeeds, the run switches to the copy and records it, the destructive group runs on the copy.
$afterSave = (Invoke-FakeSequence @{ SaveCopyFailsAfterSave = $true } -All).Result
Assert (!(Get-StepField $afterSave 'c-save' 'passed') -and [string](Get-CataloguePath (Get-StepField $afterSave 'c-save' 'response') 'code') -eq 'transaction_failed' -and $null -eq (Get-StepField $afterSave 'c-save-again' 'request')) "a save failing after Save As fails c-save: $(Get-StepField $afterSave 'c-save' 'reason')"
Assert ((Get-StepField $afterSave 'c-levels-copy' 'passed') -and (Get-RequestValue $afterSave 'c-as-save' 'document.path') -eq $copyPath -and $afterSave.picked['save_as_previous'] -eq $copyPath -and @(Get-StepField $afterSave 'c-levels-copy' 'comparisons' | Where-Object { $null -ne $_ -and $_.check -like '*cambia a la copia*' -and $_.ok }).Count -eq 1) "the probe switches the run to the copy and records it: $(Get-FailedSteps $afterSave)"
Assert ((Get-StepField $afterSave 'c-levels-source' 'passed') -and (Get-GroupField $afterSave 'modificar' 'failed') -eq 0 -and (Get-RequestValue $afterSave 'm-delete' 'document.path') -eq $saveAsPath -and $afterSave.overall.failed -eq 2) "after the switch save_as starts from the copy and the destructive group runs on the new file: $(Get-FailedSteps $afterSave)"
# P1-14 save_as faults. A read sha256 that differs from the file fails c-as-save; Revit re-pointed the open document
# anyway, so the probes and the destructive group go to the new file.
$asHashOff = (Invoke-FakeSequence @{ SaveAsHashOff = $true } -All).Result
Assert (!(Get-StepField $asHashOff 'c-as-save' 'passed') -and [string](Get-StepField $asHashOff 'c-as-save' 'reason') -like '*sha256*' -and $null -eq (Get-StepField $asHashOff 'c-as-save-again' 'request')) "a save_as sha256 that differs from the file must fail c-as-save: $(Get-StepField $asHashOff 'c-as-save' 'reason')"
Assert ((Get-StepField $asHashOff 'c-as-levels-new' 'passed') -and (Get-StepField $asHashOff 'c-as-levels-previous' 'passed') -and (Get-RequestValue $asHashOff 'm-delete' 'document.path') -eq $saveAsPath -and $asHashOff.overall.failed -eq 2) "after a re-pointed save_as later steps name the new file: $(Get-FailedSteps $asHashOff)"
# A save_as refused before Save As: the new-file probe is document_conflict, nothing switches, the previous-file probe
# is not sent and the destructive group runs on the copy.
$noSaveAs = (Invoke-FakeSequence @{ FailCommands = @('document.save_as') } -All).Result
Assert (!(Get-StepField $noSaveAs 'c-as-save' 'passed') -and @('c-as-save-again', 'c-as-levels-previous' | Where-Object { $null -ne (Get-StepField $noSaveAs $_ 'request') }).Count -eq 0) "a failed save_as sends no step that needs the new file: $(Get-FailedSteps $noSaveAs)"
Assert ((Get-RequestValue $noSaveAs 'c-as-levels-new' 'document.path') -eq $saveAsPath -and [string](Get-CataloguePath (Get-StepField $noSaveAs 'c-as-levels-new' 'response') 'code') -eq 'document_conflict' -and $noSaveAs.picked['document_path'] -eq $copyPath -and $noSaveAs.picked['document_switched_by'] -eq 'c-save') "the new-file probe is refused when Revit never saved it: $(Get-StepField $noSaveAs 'c-as-levels-new' 'reason')"
Assert ((Get-GroupField $noSaveAs 'modificar' 'failed') -eq 0 -and (Get-RequestValue $noSaveAs 'm-delete' 'document.path') -eq $copyPath -and $noSaveAs.overall.failed -eq 4) "without the new file the destructive group runs on the copy: $(Get-FailedSteps $noSaveAs)"
# A save_as failing after Save As re-pointed the document: the new-file probe switches the run and records it.
$asAfter = (Invoke-FakeSequence @{ SaveAsFailsAfterSave = $true } -All).Result
Assert (!(Get-StepField $asAfter 'c-as-save' 'passed') -and [string](Get-CataloguePath (Get-StepField $asAfter 'c-as-save' 'response') 'code') -eq 'transaction_failed' -and $null -eq (Get-StepField $asAfter 'c-as-save-again' 'request')) "a save_as failing after Save As fails c-as-save: $(Get-StepField $asAfter 'c-as-save' 'reason')"
Assert ((Get-StepField $asAfter 'c-as-levels-new' 'passed') -and $asAfter.picked['document_path'] -eq $saveAsPath -and $asAfter.picked['document_switched_by'] -eq 'c-as-levels-new' -and @(Get-StepField $asAfter 'c-as-levels-new' 'comparisons' | Where-Object { $null -ne $_ -and $_.check -like '*cambia al archivo nuevo*' -and $_.ok }).Count -eq 1) "the new-file probe switches the run and records it: $(Get-FailedSteps $asAfter)"
Assert ((Get-StepField $asAfter 'c-as-levels-previous' 'passed') -and (Get-RequestValue $asAfter 'm-delete' 'document.path') -eq $saveAsPath -and $asAfter.overall.failed -eq 2) "after that switch the destructive group runs on the new file: $(Get-FailedSteps $asAfter)"
# P1-18: the -Catalogue run record names the save_as file. The record writer block of scripts/owner-native-session.ps1
# (extracted the way tests/cli/catalogue-report-record.ps1 extracts it, run with the variables the session sets) writes
# save_as_path and save_as_sha256 right after copy_path: the new file and the sha256 read back (checked = the file on
# disk) when c-as-save passed; both null when it failed (even with a file on disk), was not sent or the run was v1 only.
$sessionWriterMatch = [regex]::Match([IO.File]::ReadAllText((Join-Path $root 'scripts/owner-native-session.ps1')), '(?s)\$cataloguePath = Join-Path \$session "catalogue-run\$i\.json"\r?\n(?<writer>\s*\[ordered\]@\{.*?\| ConvertTo-Json -Depth 24 \| Set-Content -LiteralPath \$cataloguePath)')
Assert $sessionWriterMatch.Success 'P1-18: the catalogue record writer of scripts/owner-native-session.ps1 is found'
$sessionWriter = [scriptblock]::Create($sessionWriterMatch.Groups['writer'].Value)
function Get-TestRunRecord($Sequence, [string]$Document, [string]$Folder = $inProcessTree) {
    $sequence = $Sequence
    $i = 1
    $session = [IO.Path]::Combine($Folder, 'session-' + [guid]::NewGuid())
    New-Item -ItemType Directory -Force $session | Out-Null
    $summary = [ordered]@{ head = 'p118'; catalogue_scope = 'one_run_all_groups' }
    $child = [pscustomobject]@{ Id = 4242 }
    $boot = [pscustomobject]@{ pipeName = 'bim-agentic-os-2025-4242'; documentPath = $Document; documentUniqueId = $documentUid; revitBuild = '25.4.0.32' }
    $cataloguePath = Join-Path $session "catalogue-run$i.json"
    . $sessionWriter
    $text = [IO.File]::ReadAllText($cataloguePath)
    $parsed = $text | ConvertFrom-Json
    return @{ Text = $text; Names = @($parsed.PSObject.Properties.Name); CopyPath = (Get-CatalogueMember $parsed 'copy_path'); SaveAsPath = (Get-CatalogueMember $parsed 'save_as_path'); SaveAsSha = (Get-CatalogueMember $parsed 'save_as_sha256') }
}
function Test-SaveAsMembersFollowCopy($Names) {
    $at = [Array]::IndexOf([string[]]$Names, 'copy_path')
    return $at -ge 0 -and $at + 2 -lt $Names.Count -and $Names[$at + 1] -ceq 'save_as_path' -and $Names[$at + 2] -ceq 'save_as_sha256'
}
if ($sessionWriterMatch.Success) {
    $recordRun = (Invoke-FakeSequence -All).Result
    $recordDiskSha = if (Test-Path -LiteralPath $saveAsPath -PathType Leaf) { Get-CatalogueFileSha256 $saveAsPath } else { $null }
    $passedRecord = Get-TestRunRecord $recordRun $documentPath
    Assert ((Get-StepField $recordRun 'c-as-save' 'passed') -and (Test-SaveAsMembersFollowCopy $passedRecord.Names) -and [string]$passedRecord.SaveAsPath -ceq $saveAsPath -and $null -ne $recordDiskSha -and [string]$passedRecord.SaveAsSha -ceq $recordDiskSha -and [string]$passedRecord.CopyPath -ceq $copyPath) "P1-18: after a passing c-as-save the record names the save_as file and its sha256 next to copy_path: $($passedRecord.Names -join ',') save_as_path=$($passedRecord.SaveAsPath) save_as_sha256=$($passedRecord.SaveAsSha) disk=$recordDiskSha"
    foreach ($case in @(
            @{ Label = 'a save_as sha256 read back wrong'; Faults = @{ SaveAsHashOff = $true } },
            @{ Label = 'a save_as failing after Save As'; Faults = @{ SaveAsFailsAfterSave = $true } },
            @{ Label = 'a refused save_as'; Faults = @{ FailCommands = @('document.save_as') } })) {
        $failedRun = (Invoke-FakeSequence $case.Faults -All).Result
        $failedRecord = Get-TestRunRecord $failedRun $documentPath
        Assert (!(Get-StepField $failedRun 'c-as-save' 'passed') -and (Test-SaveAsMembersFollowCopy $failedRecord.Names) -and $null -eq $failedRecord.SaveAsPath -and $null -eq $failedRecord.SaveAsSha) "P1-18: with $($case.Label) the record keeps save_as_path and save_as_sha256 null: $($failedRecord.Names -join ',') $($failedRecord.SaveAsPath) $($failedRecord.SaveAsSha)"
    }
    $v1Record = Get-TestRunRecord (Invoke-FakeSequence).Result $documentPath
    Assert ((Test-SaveAsMembersFollowCopy $v1Record.Names) -and $null -eq $v1Record.SaveAsPath -and $null -eq $v1Record.SaveAsSha -and $null -eq $v1Record.CopyPath) "P1-18: a v1-only record has save_as_path and save_as_sha256 null: $($v1Record.Names -join ',')"
}

# Without an owner-enabled folder the outside_copies_root step is blocked (not failed) and names the owner file.
$noOwnerFake = New-FakeRevitState $documentUid
$noOwnerFake.DocumentPath = $documentPath
$noOwnerInvoke = { param($index, $key, $json) $text = Invoke-FakeRevitCommand $noOwnerFake $json; @{ output = $text; exit_code = $(if (($text | ConvertFrom-Json).status -eq 'succeeded') { 0 } else { 1 }); timed_out = $false } }
$noOwnerWire = { param($index, $key, $line) $text = Invoke-FakeRevitWire $noOwnerFake $line; @{ output = $text; exit_code = $(if (($text | ConvertFrom-Json).status -eq 'succeeded') { 0 } else { 1 }); timed_out = $false } }
$noOwnerDoc = New-FakeDocUpdate $noOwnerFake $inProcessDirectory
$noOwnerDocInvoke = { param($index, $key, $json) Invoke-FakeDocUpdate $noOwnerDoc $index $key $json }
$savedOwnerRoot = ${function:Get-CatalogueOwnerRoot}
try {
    ${function:Get-CatalogueOwnerRoot} = { param([string]$Path) $null }
    $noOwner = Invoke-CatalogueSequence -Stamp $stamp -Run 2 -DocumentPath $documentPath -DocumentUid $documentUid -Invoke $noOwnerInvoke -InvokeWire $noOwnerWire -InvokeDocUpdate $noOwnerDocInvoke
} finally { if ($savedOwnerRoot) { ${function:Get-CatalogueOwnerRoot} = $savedOwnerRoot } else { Remove-Item -LiteralPath function:Get-CatalogueOwnerRoot -ErrorAction SilentlyContinue } }
Assert ((Get-StepField $noOwner 'c-as-outside' 'blocked') -and $null -eq (Get-StepField $noOwner 'c-as-outside' 'request') -and [string](Get-StepField $noOwner 'c-as-outside' 'reason') -like '*revit-enabled-roots.txt*' -and $noOwner.overall.failed -eq 0 -and $noOwner.overall.blocked -eq 1) "no owner-enabled folder blocks only c-as-outside: $(Get-FailedSteps $noOwner)"
Assert ($null -ne $asOutsideFolder -and !(Test-Path -LiteralPath $asOutsideFolder)) "the c-as-outside target folder does not exist: $asOutsideFolder"
# S1 safety net (Test-CatalogueSaveTarget, applied by Invoke-CatalogueSequence before sending any document.save_as): a
# save_as that is not a client-side refusal goes only into the test copy's .bim/native-runs; a client-side refusal
# outside it only into a folder that does not exist.
$guardOk = Get-Command Test-CatalogueSaveTarget -ErrorAction SilentlyContinue
$runsFolder = [IO.Path]::GetDirectoryName($inProcessDirectory)
$guardCases = @(
    @{ What = 'a real save_as inside .bim/native-runs'; Spec = @{ Command = 'document.save_as' }; Path = [IO.Path]::Combine($inProcessDirectory, 'BIM-Agentic-Test-x.rvt'); Sent = $true },
    @{ What = 'a real save_as into the owner folder'; Spec = @{ Command = 'document.save_as' }; Path = [IO.Path]::Combine($inProcessOwnerRoot, 'BIM-Agentic-Test-x.rvt'); Sent = $false },
    @{ What = 'a real save_as into .bim next to native-runs'; Spec = @{ Command = 'document.save_as' }; Path = [IO.Path]::Combine($inProcessBim, 'BIM-Agentic-Test-x.rvt'); Sent = $false },
    @{ What = 'a real save_as into a sibling spelled native-runs-x'; Spec = @{ Command = 'document.save_as' }; Path = $runsFolder + '-x' + [IO.Path]::DirectorySeparatorChar + 'BIM-Agentic-Test-x.rvt'; Sent = $false },
    @{ What = 'a client-side refusal into an existing owner folder'; Spec = @{ Command = 'document.save_as'; ClientSide = $true }; Path = [IO.Path]::Combine($inProcessOwnerRoot, 'BIM-Agentic-Test-x.rvt'); Sent = $false },
    @{ What = 'a client-side refusal into a missing subfolder'; Spec = @{ Command = 'document.save_as'; ClientSide = $true }; Path = [IO.Path]::Combine($inProcessOwnerRoot, 'no-existe', 'BIM-Agentic-Test-x.rvt'); Sent = $true },
    @{ What = 'a client-side repeat inside .bim/native-runs'; Spec = @{ Command = 'document.save_as'; ClientSide = $true }; Path = [IO.Path]::Combine($inProcessDirectory, 'BIM-Agentic-Test-x.rvt'); Sent = $true })
foreach ($case in $guardCases) {
    $verdict = if ($guardOk) { Test-CatalogueSaveTarget $case.Spec ([ordered]@{ path = $case.Path }) $documentPath } else { 'missing Test-CatalogueSaveTarget' }
    Assert (($null -eq $verdict) -eq $case.Sent) "save target guard, $($case.What): $(if ($null -eq $verdict) { 'sent' } else { $verdict })"
}
# Through the sequence: when the would-be-missing folder exists, c-as-outside is not sent and says why.
$existingFolder = [IO.Path]::Combine($inProcessOwnerRoot, "bim-agentic-no-existe-$stamp-r3")
New-Item -ItemType Directory -Force $existingFolder | Out-Null
$existsFake = New-FakeRevitState $documentUid
$existsFake.DocumentPath = $documentPath
$existsInvoke = { param($index, $key, $json) $text = Invoke-FakeRevitCommand $existsFake $json; @{ output = $text; exit_code = $(if (($text | ConvertFrom-Json).status -eq 'succeeded') { 0 } else { 1 }); timed_out = $false } }
$existsWire = { param($index, $key, $line) $text = Invoke-FakeRevitWire $existsFake $line; @{ output = $text; exit_code = $(if (($text | ConvertFrom-Json).status -eq 'succeeded') { 0 } else { 1 }); timed_out = $false } }
$existsDoc = New-FakeDocUpdate $existsFake $inProcessDirectory
$existsDocInvoke = { param($index, $key, $json) Invoke-FakeDocUpdate $existsDoc $index $key $json }
$exists = Invoke-CatalogueSequence -Stamp $stamp -Run 3 -DocumentPath $documentPath -DocumentUid $documentUid -Invoke $existsInvoke -InvokeWire $existsWire -InvokeDocUpdate $existsDocInvoke
Remove-Item -LiteralPath $existingFolder -Force
Assert ($null -eq (Get-StepField $exists 'c-as-outside' 'request') -and [string](Get-StepField $exists 'c-as-outside' 'reason') -like '*no enviado*existe*' -and $exists.overall.failed -eq 1 -and (Get-StepField $exists 'c-as-save' 'passed')) "c-as-outside is not sent when its target folder exists: $(Get-FailedSteps $exists)"

# S4: owner entries as the CLI reads them, '/' normalised on drive paths, unusable entries skipped (Select-CatalogueOwnerRoot).
$selectOk = Get-Command Select-CatalogueOwnerRoot -ErrorAction SilentlyContinue
$ownerCases = @(
    @{ Lines = @('# owner folders', '', '  C:/repo/.bim/native-runs/  ', 'C:/Proyectos/Owner/'); Runs = 'C:\repo\.bim\native-runs'; Want = 'C:\Proyectos\Owner' },
    @{ Lines = @('c:/REPO/.bim/native-runs/sub', 'C:\repo\.BIM\Native-Runs', 'D:\Other'); Runs = 'C:\repo\.bim\native-runs'; Want = 'D:\Other' },
    @{ Lines = @('\\server\share\x', 'C:\a\..\b', 'relative\x', 'C:\ok.', 'C:\a\b.\c', 'C:', 'C:\x?y'); Runs = 'C:\repo\.bim\native-runs'; Want = $null },
    @{ Lines = @('/repo/.bim/native-runs/x', '/srv/owner/'); Runs = '/repo/.bim/native-runs'; Want = '/srv/owner' })
foreach ($case in $ownerCases) {
    $got = if ($selectOk) { Select-CatalogueOwnerRoot $case.Lines $case.Runs } else { 'missing Select-CatalogueOwnerRoot' }
    Assert ($got -ceq $case.Want) "owner root from [$($case.Lines -join ' | ')]: want '$($case.Want)', got '$got'"
}
$joinOk = Get-Command Join-CatalogueOwnerTarget -ErrorAction SilentlyContinue
Assert ($joinOk -and (Join-CatalogueOwnerTarget 'C:\Proyectos\Owner' 'sub' 'f.rvt') -ceq 'C:\Proyectos\Owner\sub\f.rvt' -and (Join-CatalogueOwnerTarget '/srv/owner' 'sub' 'f.rvt') -ceq '/srv/owner/sub/f.rvt') 'owner targets use the entry''s own separator'

# N1: a save_as Revit wrote outside the enabled roots or through a link (WrittenElsewhereDetail: "do not continue")
# stops the run: the new-file probe never switches to it and nothing more is sent.
Assert ($coreSource.Contains($script:CatalogueWrittenElsewhereMarker)) 'the stop marker is the closing sentence of core RevitSaveAsRules.WrittenElsewhereDetail'
$elsewhere = (Invoke-FakeSequence @{ SaveAsWrittenElsewhere = $true } -All).Result
Assert (!(Get-StepField $elsewhere 'c-as-save' 'passed') -and $null -eq (Get-StepField $elsewhere 'c-as-levels-new' 'request') -and @($elsewhere.steps | Where-Object { $_.index -gt [int](Get-StepField $elsewhere 'c-as-save' 'index') -and $null -ne $_.request }).Count -eq 0) "a save_as written elsewhere sends nothing more: $(Get-FailedSteps $elsewhere)"
Assert ($elsewhere.picked['document_path'] -eq $copyPath -and $elsewhere.picked['document_switched_by'] -eq 'c-save' -and $null -eq $elsewhere.picked['save_as_document'] -and [string]$elsewhere.aborted -like '*fuera de las carpetas habilitadas*' -and (Format-CatalogueSummary $elsewhere) -like '*DETENIDO*') "the run stops on the copy without switching to the new file: $($elsewhere.aborted)"
# Behind the real CLI a client-side case must never reach the pipe: the pipe fake answers it with its own code.
$leakFake = New-FakeRevitState $documentUid
$leakFake.BehindCli = $true
$leakLine = New-CatalogueEnvelope 'leak-1' $documentPath $documentUid 'element.move' ([ordered]@{ element_uids = @('0f1e2d3c-4b5a-6978-8796-a5b4c3d2e1f0-00001001'); vector_mm = @(0, 0, 0) })
$leak = Invoke-FakeRevitCommand $leakFake $leakLine | ConvertFrom-Json
Assert ($leak.code -eq 'fake_client_side_leak' -and [string]$leak.detail -like '*length_invalid*') "a client-side case that reaches the pipe answers fake_client_side_leak: $($leak.code)"
$wrongSide = (Invoke-FakeSequence @{ RoofExtrusionMirrored = $true } -All).Result
Assert ((Get-GroupField $wrongSide 'extrusion' 'failed') -eq 3 -and $wrongSide.overall.failed -eq 3 -and @('x-barrel', 'x-barrel-reversed', 'x-barrel-diagonal' | Where-Object { [string](Get-StepField $wrongSide $_ 'reason') -notlike '*caja*' }).Count -eq 0) "a roof extruded to the wrong side must fail the three barrels on the box: $(Get-FailedSteps $wrongSide)"
$copyFails = (Invoke-FakeSequence @{ FailCommands = @('element.copy') } -All).Result
Assert (!(Get-StepField $copyFails 't-copy' 'passed') -and $null -eq (Get-StepField $copyFails 't-rotate' 'request') -and (Get-StepField $copyFails 't-mirror' 'passed') -and (Get-GroupField $copyFails 'transformar' 'failed') -eq 2) "a failed copy leaves its rotation unsent and the mirror running: $(Get-FailedSteps $copyFails)"
$shapeOff = (Invoke-FakeSequence @{ DirectShapeBoxOff = $true } -All).Result
Assert ((Get-GroupField $shapeOff 'formas' 'failed') -eq 2 -and $shapeOff.overall.failed -eq 2) "a DirectShape box off by 5 mm must fail both shapes: $(Get-FailedSteps $shapeOff)"
$rotateOff = (Invoke-FakeSequence @{ RotateWrongWay = $true } -All).Result
Assert (!(Get-StepField $rotateOff 't-rotate' 'passed') -and $rotateOff.overall.failed -eq 1) "a clockwise turn must fail t-rotate: $(Get-FailedSteps $rotateOff)"

# --- P9-13: raised and sloped floors and ceilings (suelos, after extrusion) ---
$p913Keys = @('p-floor-raised', 'p-floor-sloped', 'p-ceiling-types', 'p-ceiling')
$p913Order = (@($full.steps | Where-Object { $_.group -eq 'suelos' } | ForEach-Object { $_.key }) -join ',')
Assert ($p913Order -eq ($p913Keys -join ',')) "P9-13: group suelos steps in order: got '$p913Order'"
foreach ($key in $p913Keys) { Assert ((Get-StepField $full $key 'passed') -eq $true) "P9-13 step $key must pass in the clean run: $(Get-StepField $full $key 'reason')" }
Assert ((Get-RequestValue $full 'p-floor-raised' 'args.height_offset_mm') -eq 500 -and $null -eq (Get-RequestValue $full 'p-floor-raised' 'args.slope') -and $null -eq (Get-RequestValue $full 'p-floor-sloped' 'args.height_offset_mm') -and [double](Get-RequestValue $full 'p-floor-sloped' 'args.slope.slope_deg') -ge 10) 'P9-13: one floor asks only an offset, the other only a slope of at least 10 degrees'
Assert ((Get-RequestValue $full 'p-ceiling' 'args.type') -and (Get-RequestValue $full 'p-ceiling' 'args.type') -eq [string](Get-CatalogueMember (Get-CatalogueFirst (Get-CatalogueArray (Get-StepField $full 'p-ceiling-types' 'response') 'readback.ceiling_types')) 'unique_id')) 'P9-13: the ceiling uses a type the query listed'
# 4000 mm of arrow at 30 degrees rises 2309.401 mm; 4000 x 3000 mm over cos 30 is 13856406.46 mm2.
$slopeRows = @(Get-StepField $full 'p-floor-sloped' 'comparisons' | Where-Object { $null -ne $_ })
Assert (@($slopeRows | Where-Object { $_.ok -and [Math]::Abs([double]($_.requested -as [double]) - 2309.401) -lt 0.001 }).Count -eq 1 -and @($slopeRows | Where-Object { $_.ok -and [Math]::Abs([double]($_.requested -as [double]) - 13856406.46) -lt 0.01 }).Count -eq 1) "P9-13: the sloped floor is checked against the height at the arrow head and the sloped area: $(ConvertTo-CatalogueText $slopeRows)"
# Clear of every other group (x up to 55000) and of each other.
$p913X = (@(foreach ($key in 'p-floor-raised', 'p-floor-sloped', 'p-ceiling') { @(Get-RequestValue $full $key 'args.boundary' | ForEach-Object { if ($null -ne $_) { [string]$_[0] } }) -join ',' }) -join ' ')
Assert ($p913X -eq '60000,64000,64000,60000 66000,70000,70000,66000 72000,76000,76000,72000') "P9-13: the two floors and the ceiling are clear of the other groups and of each other: x $p913X"
# One wrong readback per check, all in one run: exactly these four steps fail, each naming what was read.
$p913Off = (Invoke-FakeSequence @{ FloorOffsetIgnored = $true; FloorSlopeUnit = 'degrees'; CeilingReferenceOff = $true; CeilingOffsetIgnored = $true } -All).Result
$p913Failed = (@($p913Off.steps | Where-Object { !$_.passed } | ForEach-Object { $_.key }) -join ',')
Assert ($p913Failed -eq ($p913Keys -join ',')) "P9-13: wrong readbacks fail the four steps and nothing else: $(Get-FailedSteps $p913Off)"
foreach ($pair in @(@('p-floor-raised', '*desfase*500*se observó 0*'), @('p-floor-sloped', '*pendiente*30*se observó 0.577*'), @('p-ceiling-types', '*referencia*Basic Ceiling: Generic*'), @('p-ceiling', '*desfase*2600*se observó 0*'))) {
    Assert ([string](Get-StepField $p913Off $pair[0] 'reason') -like $pair[1]) "P9-13 $($pair[0]) names the wrong readback: $(Get-StepField $p913Off $pair[0] 'reason')"
}
$p913Radians = (Invoke-FakeSequence @{ FloorSlopeUnit = 'radians' } -All).Result
Assert ($p913Radians.overall.failed -eq 1 -and [string](Get-StepField $p913Radians 'p-floor-sloped' 'reason') -like '*pendiente*30*se observó 33.07*') "P9-13: a slope number read as radians fails the sloped floor only: $(Get-FailedSteps $p913Radians)"
# No ceiling type in the template: the query and the ceiling are blocked, not failed, and the run goes on.
$noCeilings = (Invoke-FakeSequence @{ NoCeilingTypes = $true } -All).Result
Assert ($noCeilings.overall.failed -eq 0 -and (@($noCeilings.steps | Where-Object { $_.blocked } | ForEach-Object { $_.key }) -join ',') -eq 'p-ceiling-types,p-ceiling' -and (Format-CatalogueSummary $noCeilings) -like '*suelos 2/4 (2 bloqueados)*resultado: OK con bloqueados: suelos (2)') "P9-13: a template without ceiling types blocks the two ceiling steps: $(Format-CatalogueSummary $noCeilings) $(Get-FailedSteps $noCeilings)"

# --- P9-11: room separators and shafts (recintos, after suelos) ---
$p911Keys = @('r-separator', 'r-room', 'r-separator-open', 'r-separator-crossed', 'r-floor', 'r-shaft', 'r-floor-cut', 'r-shaft-one-level')
$p911Order = (@($full.steps | Where-Object { $_.group -eq 'recintos' } | ForEach-Object { $_.key }) -join ',')
Assert ($p911Order -eq ($p911Keys -join ',')) "P9-11: group recintos steps in order: got '$p911Order'"
foreach ($key in $p911Keys) { Assert ((Get-StepField $full $key 'passed') -eq $true) "P9-11 step $key must pass in the clean run: $(Get-StepField $full $key 'reason')" }
foreach ($pair in @(@('r-separator-crossed', 'boundary_self_intersecting'), @('r-shaft-one-level', 'levels_not_distinct'))) { Assert ([string](Get-CatalogueMember (Get-StepField $full $pair[0] 'response') 'code') -eq $pair[1]) "P9-11 $($pair[0]) is refused $($pair[1])" }
Assert ((Get-RequestValue $full 'r-separator' 'args.closed') -eq $true -and $null -eq (Get-RequestValue $full 'r-separator-open' 'args.closed') -and @(Get-RequestValue $full 'r-separator-open' 'args.points').Count -eq 3) 'P9-11: one loop and one open polyline of three points'
Assert ([double](Get-RequestValue $full 'r-shaft' 'args.base_offset_mm') -lt 0 -and [double](Get-RequestValue $full 'r-shaft' 'args.top_offset_mm') -gt 0 -and [string](Get-RequestValue $full 'r-floor' 'args.level') -eq [string](Get-RequestValue $full 'r-shaft' 'args.top_level') -and [string](Get-RequestValue $full 'r-shaft' 'args.base_level') -ne [string](Get-RequestValue $full 'r-shaft' 'args.top_level')) 'P9-11: the shaft passes both levels and the floor it cuts is on its top level'
# Clear of every other group (x up to 76000) and of each other.
$p911X = (@(foreach ($pair in @(@('r-separator', 'args.points'), @('r-separator-open', 'args.points'), @('r-floor', 'args.boundary'), @('r-shaft', 'args.boundary'))) { @(Get-RequestValue $full $pair[0] $pair[1] | ForEach-Object { if ($null -ne $_) { [string]$_[0] } }) -join ',' }) -join ' ')
Assert ($p911X -eq '80000,84000,84000,80000 86000,88000,88000 90000,94000,94000,90000 91000,92000,92000,91000') "P9-11: separators, floor and shaft are clear of the other groups: x $p911X"
# One wrong effect per check: a lost line, a room the loop does not bound, ignored offsets, a floor left whole.
foreach ($case in @(
        @{ Fault = 'SeparatorLineLost'; Steps = 'r-separator,r-separator-open'; Reason = '*líneas*4*se observó 3*' },
        @{ Fault = 'SeparatorsNotBounding'; Steps = 'r-room'; Reason = '*área*12000000*se observó 23000000*' },
        @{ Fault = 'ShaftOffsetsIgnored'; Steps = 'r-shaft,r-floor-cut'; Reason = '*desfase inferior*-200*se observó 0*desfase superior*300*se observó 0*altura*4500*se observó 4000*' },
        @{ Fault = 'ShaftCutsNothing'; Steps = 'r-floor-cut'; Reason = '*área*11*se observó 12*' })) {
    $p911Off = (Invoke-FakeSequence @{ ($case.Fault) = $true } -All).Result
    $p911Failed = (@($p911Off.steps | Where-Object { !$_.passed } | ForEach-Object { $_.key }) -join ',')
    Assert ($p911Failed -eq $case.Steps -and [string](Get-StepField $p911Off (@($case.Steps -split ',')[0]) 'reason') -like $case.Reason) "P9-11 $($case.Fault) fails exactly $($case.Steps) naming what was read: $(Get-FailedSteps $p911Off)"
}
# One level: the floor, the shaft and what reads them are blocked, the separators still run.
Assert ((@($oneLevel.steps | Where-Object { $_.group -eq 'recintos' -and $_.blocked } | ForEach-Object { $_.key }) -join ',') -eq 'r-floor,r-shaft,r-floor-cut' -and (Get-GroupField $oneLevel 'recintos' 'failed') -eq 0) "P9-11: one level blocks the shaft steps only: $(Get-FailedSteps $oneLevel)"

# --- P9-12: sheets and views to PDF (pdf, after recintos) ---
$p912Keys = @('e-plan', 'e-sheet', 'e-place', 'e-pdf', 'e-pdf-one', 'e-pdf-repeated', 'e-pdf-same-sheet')
$p912Order = (@($full.steps | Where-Object { $_.group -eq 'pdf' } | ForEach-Object { $_.key }) -join ',')
Assert ($p912Order -eq ($p912Keys -join ',')) "P9-12: group pdf steps in order: got '$p912Order'"
foreach ($key in $p912Keys) { Assert ((Get-StepField $full $key 'passed') -eq $true) "P9-12 step $key must pass in the clean run: $(Get-StepField $full $key 'reason')" }
$p912Sheet = Get-CatalogueFirstCreated (Get-StepField $full 'e-sheet' 'response')
$p912Plan = Get-CatalogueFirstCreated (Get-StepField $full 'e-plan' 'response')
Assert ($p912Sheet -and $p912Plan -and (@(Get-RequestValue $full 'e-pdf' 'args.views') -join ',') -eq "$p912Sheet,$p912Plan" -and (@(Get-RequestValue $full 'e-pdf-one' 'args.views') -join ',') -eq $p912Sheet -and $null -eq (Get-RequestValue $full 'e-pdf-one' 'args.output_name')) 'P9-12: one export of the sheet and the plan, one of the sheet alone with the default name'
foreach ($pair in @(@('e-pdf-repeated', 'args.views[1]'), @('e-pdf-same-sheet', 'args.views[1]'))) { Assert ([string](Get-CataloguePath (Get-StepField $full $pair[0] 'response') 'code') -eq 'args_invalid' -and [string](Get-CataloguePath (Get-StepField $full $pair[0] 'response') 'field') -eq $pair[1]) "P9-12 $($pair[0]) is refused args_invalid at $($pair[1])" }
$p912Exports = [IO.Path]::Combine($inProcessBim, 'exports')
$p912Files = @(foreach ($key in 'e-pdf', 'e-pdf-one') { [string](Get-CatalogueMember (Get-CatalogueFirst (Get-CatalogueArray (Get-StepField $full $key 'response') 'readback.export.files')) 'path') })
Assert (@($p912Files | Where-Object { $_ -and $_.StartsWith($p912Exports + [IO.Path]::DirectorySeparatorChar, [StringComparison]::Ordinal) -and (Test-Path -LiteralPath $_ -PathType Leaf) }).Count -eq 2 -and (@($p912Files | ForEach-Object { [IO.Path]::GetFileName($_) }) -join ',') -eq 'C04-r1-laminas.pdf,export.pdf') "P9-12: both PDF files are under .bim/exports: $($p912Files -join ' | ')"
# One wrong effect per check: a page missing, another hash, a changed model, a file outside .bim/exports, pages swapped; an unreadable page count passes.
foreach ($case in @(
        @{ Fault = 'PdfPageLost'; Steps = 'e-pdf,e-pdf-one,c-pdf-clean'; Reason = '*páginas*2*se observó 1*' },
        @{ Fault = 'PdfHashOff'; Steps = 'e-pdf,e-pdf-one,c-pdf-clean'; Reason = '*sha256*' },
        @{ Fault = 'PdfModelChanged'; Steps = 'e-pdf,e-pdf-one,c-pdf-clean'; Reason = '*modelo sin cambios*' },
        @{ Fault = 'PdfElsewhere'; Steps = 'e-pdf,e-pdf-one,c-pdf-clean'; Reason = '*.bim/exports*' },
        @{ Fault = 'PdfViewsSwapped'; Steps = 'e-pdf'; Reason = '*vistas*' },
        @{ Fault = 'PdfPagesUnknown'; Steps = ''; Reason = '' })) {
    $p912Off = (Invoke-FakeSequence @{ ($case.Fault) = $true } -All).Result
    $p912Failed = (@($p912Off.steps | Where-Object { !$_.passed } | ForEach-Object { $_.key }) -join ',')
    Assert ($p912Failed -eq $case.Steps -and (!$case.Steps -or [string](Get-StepField $p912Off 'e-pdf' 'reason') -like $case.Reason)) "P9-12 $($case.Fault) fails exactly '$($case.Steps)': $(Get-FailedSteps $p912Off)"
}
# The unchanged-model check needs a document without unsaved changes: c-pdf-clean exports right after the save_copy, before
# any other write. An export that dirties the document is refused there and nowhere else (group pdf runs after unsaved
# writes, where the add-in cannot see it), and an export that already started with unsaved changes proves nothing: it fails.
Assert ((Get-RequestValue $full 'c-pdf-clean' 'document.path') -eq $copyPath -and (@(Get-RequestValue $full 'c-pdf-clean' 'args.views') -join ',') -eq $p912Sheet -and (Get-CataloguePath (Get-StepField $full 'c-pdf-clean' 'response') 'readback.export.had_unsaved_changes') -eq $false -and (Get-CataloguePath (Get-StepField $full 'e-pdf' 'response') 'readback.export.had_unsaved_changes') -eq $true) "P9-12: c-pdf-clean exports the saved copy without unsaved changes, e-pdf runs with them: $(Get-StepField $full 'c-pdf-clean' 'reason')"
foreach ($case in @(@{ Fault = 'PdfDirtiesDocument'; Reason = '*transaction_failed*unsaved changes that were not there before*' }, @{ Fault = 'PdfReportsUnsaved'; Reason = '*sin cambios pendientes antes de exportar*se pidió false*se observó true*' })) {
    $p912Dirty = (Invoke-FakeSequence @{ ($case.Fault) = $true } -All).Result
    Assert ((@($p912Dirty.steps | Where-Object { !$_.passed } | ForEach-Object { $_.key }) -join ',') -eq 'c-pdf-clean' -and [string](Get-StepField $p912Dirty 'c-pdf-clean' 'reason') -like $case.Reason) "P9-12 $($case.Fault) fails exactly c-pdf-clean: $(Get-FailedSteps $p912Dirty)"
}

# --- P9-14: elevation views (alzados, after pdf) ---
$p914Keys = @('a-types', 'a-four', 'a-one', 'a-name-taken', 'a-side-repeated')
$p914Order = (@($full.steps | Where-Object { $_.group -eq 'alzados' } | ForEach-Object { $_.key }) -join ',')
Assert ($p914Order -eq ($p914Keys -join ',')) "P9-14: group alzados steps in order: got '$p914Order'"
foreach ($key in $p914Keys) { Assert ((Get-StepField $full $key 'passed') -eq $true) "P9-14 step $key must pass in the clean run: $(Get-StepField $full $key 'reason')" }
foreach ($pair in @(@('a-name-taken', 'args.sides[1].name'), @('a-side-repeated', 'args.sides[1].looking'))) { Assert ([string](Get-CataloguePath (Get-StepField $full $pair[0] 'response') 'code') -eq 'args_invalid' -and [string](Get-CataloguePath (Get-StepField $full $pair[0] 'response') 'field') -eq $pair[1]) "P9-14 $($pair[0]) is refused args_invalid at $($pair[1])" }
Assert ((@(Get-RequestValue $full 'a-four' 'args.sides' | ForEach-Object { $_.looking } | Sort-Object) -join ',') -eq 'east,north,south,west' -and @(Get-RequestValue $full 'a-one' 'args.sides').Count -eq 1 -and $null -eq (Get-RequestValue $full 'a-one' 'args.scale') -and $null -eq (Get-RequestValue $full 'a-one' 'args.type')) 'P9-14: one marker opens the four sides, the other one side with every default'
$p914A = @(Get-RequestValue $full 'a-four' 'args.point'); $p914B = @(Get-RequestValue $full 'a-one' 'args.point')
Assert ($p914A.Count -eq 2 -and [Math]::Abs($p914A[0] - $p914B[0]) -gt $script:CatalogueMarkerToleranceMm -and [Math]::Abs($p914A[1] - $p914B[1]) -gt $script:CatalogueMarkerToleranceMm -and $p914A[0] - $script:CatalogueMarkerToleranceMm -gt 94000) 'P9-14: the two markers are farther apart than the position tolerance and clear of the other groups'
# One wrong effect per check; a-name-taken needs the view a-four made, so it is not sent when a-four fails.
foreach ($case in @(
        @{ Fault = 'ElevationSidesSwapped'; Steps = 'a-four,a-name-taken'; First = 'a-four'; Reason = '*south: dirección de vista*north: dirección de vista*' },
        @{ Fault = 'ElevationSideMismatch'; Steps = 'a-four,a-one,a-name-taken'; First = 'a-one'; Reason = '*elevation_side_mismatch*looks west, not east*' },
        @{ Fault = 'ElevationMarkerFixed'; Steps = 'a-one'; First = 'a-one'; Reason = '*posición del marcador*106000*100100*' },
        @{ Fault = 'ElevationScaleIgnored'; Steps = 'a-four,a-name-taken'; First = 'a-four'; Reason = '*escala*50*se observó 100*' },
        @{ Fault = 'ElevationNamesIgnored'; Steps = 'a-four,a-name-taken'; First = 'a-four'; Reason = '*nombre*alzado south*' },
        @{ Fault = 'ElevationTypeOff'; Steps = 'a-four,a-one,a-name-taken'; First = 'a-one'; Reason = '*tipo de alzado*' })) {
    $p914Off = (Invoke-FakeSequence @{ ($case.Fault) = $true } -All).Result
    $p914Failed = (@($p914Off.steps | Where-Object { !$_.passed } | ForEach-Object { $_.key }) -join ',')
    Assert ($p914Failed -eq $case.Steps -and [string](Get-StepField $p914Off $case.First 'reason') -like $case.Reason) "P9-14 $($case.Fault) fails exactly $($case.Steps) naming what was read: $(Get-FailedSteps $p914Off)"
}
# No elevation view type in the template: the steps that need it are blocked, not failed.
$p914None = (Invoke-FakeSequence @{ NoElevationTypes = $true } -All).Result
Assert ($p914None.overall.failed -eq 0 -and (@($p914None.steps | Where-Object { $_.blocked } | ForEach-Object { $_.key }) -join ',') -eq 'a-types,a-four,a-one,a-name-taken') "P9-14: a template without an elevation type blocks four steps: $(Get-FailedSteps $p914None)"

# --- P9-15: view duplicates (duplicados, after alzados), of the annotated plan of documentacion and the 3D view of vistas ---
$p915Outcomes = [ordered]@{ 'u-plain' = 'ok'; 'u-plain-retry' = 'ok'; 'u-detailing' = 'ok'; 'u-dependent' = 'ok'; 'u-3d' = 'ok'; 'u-3d-dependent' = 'view_duplicate_mode_not_allowed'; 'u-name-taken' = 'args_invalid' }
$p915Order = (@($full.steps | Where-Object { $_.group -eq 'duplicados' } | ForEach-Object { $_.key }) -join ',')
Assert ($p915Order -eq (@($p915Outcomes.Keys) -join ',')) "P9-15: group duplicados steps in order: got '$p915Order'"
foreach ($entry in $p915Outcomes.GetEnumerator()) { Assert ((Get-StepField $full $entry.Key 'passed') -eq $true -and [string](Get-CataloguePath (Get-StepField $full $entry.Key 'response') 'code') -eq $entry.Value) "P9-15 step $($entry.Key) must end $($entry.Value): $(Get-StepField $full $entry.Key 'reason')" }
# One wrong effect per check.
foreach ($case in @(
        @{ Fault = 'DuplicateAnnotationsLost'; Steps = 'u-detailing'; First = 'u-detailing'; Reason = '*anotaciones*' },
        @{ Fault = 'DuplicateAnnotationsKept'; Steps = 'u-plain,u-plain-retry'; First = 'u-plain'; Reason = '*anotaciones*0*' },
        @{ Fault = 'DuplicateNotDependent'; Steps = 'u-dependent'; First = 'u-dependent'; Reason = '*vista principal*' },
        @{ Fault = 'DuplicateAlwaysDependent'; Steps = 'u-plain,u-plain-retry,u-detailing,u-3d'; First = 'u-detailing'; Reason = '*vista principal*ninguna*' },
        @{ Fault = 'DuplicateNamesIgnored'; Steps = 'u-plain,u-plain-retry,u-detailing,u-dependent'; First = 'u-dependent'; Reason = '*nombre*dependiente*' },
        @{ Fault = 'DuplicateAlwaysPlan'; Steps = 'u-3d'; First = 'u-3d'; Reason = '*tipo de vista*ThreeD*FloorPlan*' },
        @{ Fault = 'DuplicateModeUnchecked'; Steps = 'u-3d-dependent'; First = 'u-3d-dependent'; Reason = '*succeeded*' })) {
    $p915Off = (Invoke-FakeSequence @{ ($case.Fault) = $true } -All).Result
    $p915Failed = (@($p915Off.steps | Where-Object { !$_.passed } | ForEach-Object { $_.key }) -join ',')
    Assert ($p915Failed -eq $case.Steps -and [string](Get-StepField $p915Off $case.First 'reason') -like $case.Reason) "P9-15 $($case.Fault) fails exactly $($case.Steps) naming what was read: $(Get-FailedSteps $p915Off)"
}

# --- P9-16: text, detail lines and filled regions (detalle, after duplicados), in the plan of documentacion and the section of vistas ---
$p916Outcomes = [ordered]@{ 'n-text' = 'ok'; 'n-text-retry' = 'ok'; 'n-text-section' = 'ok'; 'n-lines' = 'ok'; 'n-lines-section' = 'ok'; 'n-region' = 'ok'; 'n-region-section' = 'ok'; 'n-3d' = 'view_cannot_hold_detail_items'; 'n-flat-point' = 'point_not_mapped_in_view'; 'n-type-missing' = 'reference_not_found'; 'n-region-crossed' = 'boundary_self_intersecting' }
$p916Order = (@($full.steps | Where-Object { $_.group -eq 'detalle' } | ForEach-Object { $_.key }) -join ',')
Assert ($p916Order -eq (@($p916Outcomes.Keys) -join ',')) "P9-16: group detalle steps in order: got '$p916Order'"
foreach ($entry in $p916Outcomes.GetEnumerator()) { Assert ((Get-StepField $full $entry.Key 'passed') -eq $true -and [string](Get-CataloguePath (Get-StepField $full $entry.Key 'response') 'code') -eq $entry.Value) "P9-16 step $($entry.Key) must end $($entry.Value): $(Get-StepField $full $entry.Key 'reason')" }
# Every item in the section is asked off its plane (y = 0), so reading the request back does not pass.
Assert ([double]@(Get-RequestValue $full 'n-text-section' 'args.point')[1] -ne 0 -and [double]@(Get-RequestValue $full 'n-lines-section' 'args.points')[0][1] -ne 0 -and [double]@(Get-RequestValue $full 'n-region-section' 'args.boundary')[0][1] -ne 0) 'P9-16: the section items are asked off the section plane'
# One wrong effect per check.
foreach ($case in @(
        @{ Fault = 'DetailBreakLost'; Steps = 'n-text,n-text-retry'; First = 'n-text'; Reason = '*contenido*' },
        @{ Fault = 'DetailTextNewline'; Steps = 'n-text,n-text-retry'; First = 'n-text'; Reason = '*contenido*\r*\n*' },
        @{ Fault = 'DetailViewFixed'; Steps = 'n-text-section,n-lines-section,n-region-section'; First = 'n-lines-section'; Reason = '*vista*' },
        @{ Fault = 'DetailPointNotProjected'; Steps = 'n-text-section,n-lines-section,n-region-section'; First = 'n-text-section'; Reason = '*posici*2000*' },
        @{ Fault = 'DetailLineLost'; Steps = 'n-lines,n-lines-section'; First = 'n-lines'; Reason = '*3*se observ* 2*' },
        @{ Fault = 'DetailRegionMoved'; Steps = 'n-region,n-region-section'; First = 'n-region'; Reason = '*-8995*' },
        @{ Fault = 'DetailTypeIgnored'; Steps = 'n-type-missing'; First = 'n-type-missing'; Reason = '*succeeded*' },
        @{ Fault = 'DetailViewUnchecked'; Steps = 'n-3d'; First = 'n-3d'; Reason = '*succeeded*' },
        @{ Fault = 'DetailPointUnchecked'; Steps = 'n-flat-point'; First = 'n-flat-point'; Reason = '*succeeded*' })) {
    $p916Off = (Invoke-FakeSequence @{ ($case.Fault) = $true } -All).Result
    $p916Failed = (@($p916Off.steps | Where-Object { !$_.passed } | ForEach-Object { $_.key }) -join ',')
    Assert ($p916Failed -eq $case.Steps -and [string](Get-StepField $p916Off $case.First 'reason') -like $case.Reason) "P9-16 $($case.Fault) fails exactly $($case.Steps) naming what was read: $(Get-FailedSteps $p916Off)"
}

# --- P9-17: architectural columns (columnas, after detalle), from the lower to the upper level with offsets and rotation ---
$p917Outcomes = [ordered]@{ 'col-levels' = 'ok'; 'col-types' = 'ok'; 'col-structural-types' = 'ok'; 'col-place' = 'ok'; 'col-place-retry' = 'ok'; 'col-turned' = 'ok'; 'col-structural-as-arch' = 'column_category_mismatch'; 'col-arch-as-structural' = 'column_category_mismatch'; 'col-no-top' = 'args_invalid' }
$p917Order = (@($full.steps | Where-Object { $_.group -eq 'columnas' } | ForEach-Object { $_.key }) -join ',')
Assert ($p917Order -eq (@($p917Outcomes.Keys) -join ',')) "P9-17: group columnas steps in order: got '$p917Order'"
foreach ($entry in $p917Outcomes.GetEnumerator()) { Assert ((Get-StepField $full $entry.Key 'passed') -eq $true -and [string](Get-CataloguePath (Get-StepField $full $entry.Key 'response') 'code') -eq $entry.Value) "P9-17 step $($entry.Key) must end $($entry.Value): $(Get-StepField $full $entry.Key 'reason')" }
Assert ((Get-StepField $full 'col-no-top' 'request') -eq $null -or [string](Get-CataloguePath (Get-StepField $full 'col-no-top' 'response') 'field') -eq 'args.top_level') 'P9-17: the column without a top level is refused at args.top_level'
# The two columns ask different offsets and rotations (one of them negative), so a readback that repeats a constant cannot pass.
Assert ([double](Get-RequestValue $full 'col-place' 'args.rotation_deg') -ne [double](Get-RequestValue $full 'col-turned' 'args.rotation_deg') -and [double](Get-RequestValue $full 'col-turned' 'args.rotation_deg') -lt 0 -and [double](Get-RequestValue $full 'col-place' 'args.offset_mm') -ne 0 -and [double](Get-RequestValue $full 'col-place' 'args.top_offset_mm') -ne 0) 'P9-17: the columns ask distinct, non-zero offsets and a negative rotation'
Assert ([string](Get-RequestValue $full 'col-structural-as-arch' 'args.symbol') -eq [string]$full.picked['column_structural'] -and [string](Get-RequestValue $full 'col-arch-as-structural' 'args.type') -eq [string]$full.picked['arch_column'] -and [string]$full.picked['arch_column'] -ne [string]$full.picked['column_structural']) 'P9-17: each crossed request names the type of the other category'
# One wrong effect per check (a failed col-place leaves its replay without the column to compare).
foreach ($case in @(
        @{ Fault = 'ColumnRotationIgnored'; Steps = 'col-place,col-place-retry,col-turned'; First = 'col-place'; Reason = '*rotaci*30*se observ* 0*' },
        @{ Fault = 'ColumnOffsetsIgnored'; Steps = 'col-place,col-place-retry'; First = 'col-place'; Reason = '*desfase base*150*' },
        @{ Fault = 'ColumnTopIgnored'; Steps = 'col-place,col-place-retry,col-turned'; First = 'col-turned'; Reason = '*nivel superior*' },
        @{ Fault = 'ColumnCategoryOff'; Steps = 'col-place,col-place-retry,col-turned'; First = 'col-place'; Reason = '*OST_StructuralColumns*' },
        @{ Fault = 'ColumnCategoryUnchecked'; Steps = 'col-structural-as-arch,col-arch-as-structural'; First = 'col-structural-as-arch'; Reason = '*succeeded*' })) {
    $p917Off = (Invoke-FakeSequence @{ ($case.Fault) = $true } -All).Result
    $p917Failed = (@($p917Off.steps | Where-Object { !$_.passed } | ForEach-Object { $_.key }) -join ',')
    Assert ($p917Failed -eq $case.Steps -and [string](Get-StepField $p917Off $case.First 'reason') -like $case.Reason) "P9-17 $($case.Fault) fails exactly $($case.Steps) naming what was read: $(Get-FailedSteps $p917Off)"
}
# No architectural column type in the template: the steps that need one are blocked, not failed.
$p917None = (Invoke-FakeSequence @{ NoColumnTypes = $true } -All).Result
Assert ($p917None.overall.failed -eq 0 -and (@($p917None.steps | Where-Object { $_.blocked } | ForEach-Object { $_.key }) -join ',') -eq 'col-types,col-place,col-place-retry,col-turned,col-arch-as-structural') "P9-17: a template without an architectural column type blocks five steps: $(Get-FailedSteps $p917None)"

# --- P9-18: drafting views and callouts (llamadas, after columnas), of the plan of documentacion and the section of vistas ---
$p918Outcomes = [ordered]@{ 'l-drafting' = 'ok'; 'l-drafting-retry' = 'ok'; 'l-drafting-name-taken' = 'args_invalid'; 'l-types' = 'ok'; 'l-callout-plan' = 'ok'; 'l-callout-section' = 'ok'; 'l-callout-3d' = 'view_cannot_hold_callout'; 'l-callout-flat' = 'length_invalid' }
$p918Order = (@($full.steps | Where-Object { $_.group -eq 'llamadas' } | ForEach-Object { $_.key }) -join ',')
Assert ($p918Order -eq (@($p918Outcomes.Keys) -join ',')) "P9-18: group llamadas steps in order: got '$p918Order'"
foreach ($entry in $p918Outcomes.GetEnumerator()) { Assert ((Get-StepField $full $entry.Key 'passed') -eq $true -and [string](Get-CataloguePath (Get-StepField $full $entry.Key 'response') 'code') -eq $entry.Value) "P9-18 step $($entry.Key) must end $($entry.Value): $(Get-StepField $full $entry.Key 'reason')" }
# The section callout is asked off the section plane (y = 0) and the plan one by its other diagonal, so reading the request back does not pass.
Assert ([double]@(Get-RequestValue $full 'l-callout-section' 'args.rectangle')[0][1] -ne 0 -and [double]@(Get-RequestValue $full 'l-callout-plan' 'args.rectangle')[0][0] -gt [double]@(Get-RequestValue $full 'l-callout-plan' 'args.rectangle')[1][0]) 'P9-18: the section corners are asked off its plane and the plan corners high first'
Assert ([string](Get-RequestValue $full 'l-callout-section' 'args.type') -eq [string]$full.picked['detail_view_type'] -and $null -eq (Get-RequestValue $full 'l-callout-plan' 'args.type')) 'P9-18: the section callout asks the listed Detail type, the plan callout none'
# One wrong effect per check.
foreach ($case in @(
        @{ Fault = 'DraftingScaleIgnored'; Steps = 'l-drafting,l-drafting-retry,l-drafting-name-taken'; First = 'l-drafting'; Reason = '*escala*5*100*' },
        @{ Fault = 'CalloutCropOff'; Steps = 'l-callout-plan,l-callout-section'; First = 'l-callout-plan'; Reason = '*esquina baja*1010*' },
        @{ Fault = 'CalloutNotProjected'; Steps = 'l-callout-section'; First = 'l-callout-section'; Reason = '*esquina baja*-400*' },
        @{ Fault = 'CalloutParentOff'; Steps = 'l-callout-plan,l-callout-section'; First = 'l-callout-plan'; Reason = '*vista madre*Otra vista*' },
        @{ Fault = 'CalloutDetailAsSection'; Steps = 'l-callout-section'; First = 'l-callout-section'; Reason = '*tipo de vista*Detail*Section*' },
        @{ Fault = 'CalloutParentUnchecked'; Steps = 'l-callout-3d'; First = 'l-callout-3d'; Reason = '*succeeded*' })) {
    $p918Off = (Invoke-FakeSequence @{ ($case.Fault) = $true } -All).Result
    $p918Failed = (@($p918Off.steps | Where-Object { !$_.passed } | ForEach-Object { $_.key }) -join ',')
    Assert ($p918Failed -eq $case.Steps -and [string](Get-StepField $p918Off $case.First 'reason') -like $case.Reason) "P9-18 $($case.Fault) fails exactly $($case.Steps) naming what was read: $(Get-FailedSteps $p918Off)"
}
# No Detail view family type in the template: the section callout is blocked, not failed.
$p918None = (Invoke-FakeSequence @{ NoDetailTypes = $true } -All).Result
Assert ($p918None.overall.failed -eq 0 -and (@($p918None.steps | Where-Object { $_.blocked } | ForEach-Object { $_.key }) -join ',') -eq 'l-types,l-callout-section') "P9-18: a template without a Detail view type blocks two steps: $(Get-FailedSteps $p918None)"

# P9-39: the slab edges of one reply that are not exactly as many as asked, each with its index and an index_note
# member that is null (a found index needs no note); empty when they are. Used in process and through the real CLI.
function Get-SlabEdgeNoteProblems($Response, [int]$Count) {
    $edges = Get-CatalogueList (Get-CataloguePath $Response 'readback.slab_edge') 'edges'
    $problems = [Collections.Generic.List[string]]::new()
    if ($edges.Count -ne $Count) { $problems.Add("$($edges.Count) edges, expected $Count") }
    foreach ($edge in $edges) {
        $hasNote = if ($edge -is [Collections.IDictionary]) { $edge.Contains('index_note') } else { $null -ne $edge.PSObject.Properties['index_note'] }
        if (!$hasNote) { $problems.Add('an edge without index_note') }
        elseif ($null -ne (Get-CatalogueMember $edge 'index_note')) { $problems.Add("index_note '$(Get-CatalogueMember $edge 'index_note')' beside an index") }
        if ($null -eq (Get-CatalogueMember $edge 'index')) { $problems.Add('an edge without its index') }
    }
    return $problems.ToArray()
}
# --- P9-19: slab edges (bordes, after llamadas) along the top edges of a floor of their own ---
$p919Outcomes = [ordered]@{ 'b-types' = 'ok'; 'b-floor' = 'ok'; 'b-edge-index' = 'ok'; 'b-edge-retry' = 'ok'; 'b-edge-lines' = 'ok'; 'b-edge-diagonal' = 'edge_not_floor_top_edge'; 'b-edge-wall' = 'edge_not_floor_top_edge'; 'b-type-floor' = 'type_not_slab_edge'; 'b-edge-twice' = 'args_invalid' }
$p919Order = (@($full.steps | Where-Object { $_.group -eq 'bordes' } | ForEach-Object { $_.key }) -join ',')
Assert ($p919Order -eq (@($p919Outcomes.Keys) -join ',')) "P9-19: group bordes steps in order: got '$p919Order'"
foreach ($entry in $p919Outcomes.GetEnumerator()) { Assert ((Get-StepField $full $entry.Key 'passed') -eq $true -and [string](Get-CataloguePath (Get-StepField $full $entry.Key 'response') 'code') -eq $entry.Value) "P9-19 step $($entry.Key) must end $($entry.Value): $(Get-StepField $full $entry.Key 'reason')" }
# The first slab edge names its edge by index and a vertical offset, the second two edges by lines asked the other way round
# and a horizontal offset: a readback that repeats the request or a fixed edge cannot pass both.
$p919Lines = @(Get-RequestValue $full 'b-edge-lines' 'args.edges')
Assert ([int](Get-RequestValue $full 'b-edge-index' 'args.edges')[0].index -eq 0 -and [double](Get-RequestValue $full 'b-edge-index' 'args.vertical_offset_mm') -eq -50 -and $p919Lines.Count -eq 2 -and [double]$p919Lines[0].line[0][1] -eq 3000 -and [double]$p919Lines[1].line[0][0] -eq 130000 -and [double](Get-RequestValue $full 'b-edge-lines' 'args.horizontal_offset_mm') -eq 100) 'P9-19: one edge by index with a vertical offset, two by reversed lines with a horizontal offset'
Assert ([string](Get-RequestValue $full 'b-edge-index' 'args.type') -eq [string]$full.picked['slab_edge_type'] -and [string](Get-RequestValue $full 'b-type-floor' 'args.type') -eq [string]$full.picked['floor_type']) 'P9-19: the slab edges ask the listed slab edge type, the refusal the floor type'
# One wrong effect per check.
foreach ($case in @(
        @{ Fault = 'SlabEdgeIndexShifted'; Steps = 'b-edge-index,b-edge-retry'; First = 'b-edge-index'; Reason = '*índice en el contorno: se pidió 0, se observó 1*' },
        @{ Fault = 'SlabEdgeOffsetIgnored'; Steps = 'b-edge-index,b-edge-retry,b-edge-lines'; First = 'b-edge-lines'; Reason = '*desfase horizontal del perfil (mm): se pidió 100.0, se observó 0*' },
        @{ Fault = 'SlabEdgeHostOff'; Steps = 'b-edge-index,b-edge-retry,b-edge-lines'; First = 'b-edge-index'; Reason = '*suelo anfitrión*' },
        @{ Fault = 'SlabEdgeTypeOff'; Steps = 'b-edge-index,b-edge-retry,b-edge-lines'; First = 'b-edge-lines'; Reason = '*tipo de borde de losa*' },
        @{ Fault = 'SlabEdgeUnchecked'; Steps = 'b-edge-diagonal,b-edge-wall'; First = 'b-edge-wall'; Reason = '*succeeded*' })) {
    $p919Off = (Invoke-FakeSequence @{ ($case.Fault) = $true } -All).Result
    $p919Failed = (@($p919Off.steps | Where-Object { !$_.passed } | ForEach-Object { $_.key }) -join ',')
    Assert ($p919Failed -eq $case.Steps -and [string](Get-StepField $p919Off $case.First 'reason') -like $case.Reason) "P9-19 $($case.Fault) fails exactly $($case.Steps) naming what was read: $(Get-FailedSteps $p919Off)"
}
# P9-39: the in-process reply edges carry index_note, null beside each found index (b-edge-index 1 edge, b-edge-lines 2).
foreach ($p939Case in @(@{ Key = 'b-edge-index'; Count = 1 }, @{ Key = 'b-edge-lines'; Count = 2 })) {
    $p939Problems = @(Get-SlabEdgeNoteProblems (Get-StepField $full $p939Case.Key 'response') $p939Case.Count)
    Assert ($p939Problems.Count -eq 0) "P9-39: the in-process $($p939Case.Key) reply edges carry index_note, null beside their index: $($p939Problems -join '; ')"
}
# No slab edge type in the template: the steps that need one are blocked, not failed; the floor type refusal still runs.
$p919None = (Invoke-FakeSequence @{ NoSlabEdgeTypes = $true } -All).Result
Assert ($p919None.overall.failed -eq 0 -and (@($p919None.steps | Where-Object { $_.blocked } | ForEach-Object { $_.key }) -join ',') -eq 'b-types,b-edge-index,b-edge-retry,b-edge-lines,b-edge-diagonal,b-edge-wall') "P9-19: a template without a slab edge type blocks six steps: $(Get-FailedSteps $p919None)"

# --- P9-21: arrays (matrices, after bordes) of a wall of their own: linear, its replay, radial, grouped ---
$p921Outcomes = [ordered]@{ 'm-wall' = 'ok'; 'm-linear' = 'ok'; 'm-linear-retry' = 'ok'; 'm-radial' = 'ok'; 'm-grouped' = 'ok'; 'm-grouped-member' = 'element_in_group'; 'm-door' = 'element_not_arrayable'; 'm-count-one' = 'args_invalid'; 'm-angle-zero' = 'angle_invalid' }
$p921Order = (@($full.steps | Where-Object { $_.group -eq 'matrices' } | ForEach-Object { $_.key }) -join ',')
Assert ($p921Order -eq (@($p921Outcomes.Keys) -join ',')) "P9-21: group matrices steps in order: got '$p921Order'"
foreach ($entry in $p921Outcomes.GetEnumerator()) { Assert ((Get-StepField $full $entry.Key 'passed') -eq $true -and [string](Get-CataloguePath (Get-StepField $full $entry.Key 'response') 'code') -eq $entry.Value) "P9-21 step $($entry.Key) must end $($entry.Value): $(Get-StepField $full $entry.Key 'reason')" }
# A linear array of 3 by a north step, a radial one of 3 by a quarter turn and a grouped one of 2 by a south step, all of
# the same wall: a readback that repeats the request, a fixed step or a turn the wrong way cannot pass all three.
Assert ([int](Get-RequestValue $full 'm-linear' 'args.count') -eq 3 -and [double]@(Get-RequestValue $full 'm-linear' 'args.linear.vector_mm')[1] -eq 1500 -and [string](Get-RequestValue $full 'm-linear' 'args.grouped') -eq 'False' -and [double](Get-RequestValue $full 'm-radial' 'args.radial.angle_deg') -eq 90 -and [string](Get-RequestValue $full 'm-grouped' 'args.grouped') -eq 'True' -and [double]@(Get-RequestValue $full 'm-grouped' 'args.linear.vector_mm')[1] -eq -2000) 'P9-21: a linear, a radial and a grouped array of the same wall'
Assert ([string]@(Get-RequestValue $full 'm-door' 'args.element_uids')[0] -eq [string](Get-CatalogueFirstCreated (Get-StepField $full 'door' 'response')) -and $null -ne (Get-RequestValue $full 'm-door' 'args.radial')) 'P9-21: the door alone is arrayed radially'
# One wrong effect per check.
foreach ($case in @(
        @{ Fault = 'ArrayLinearOff'; Steps = 'm-linear,m-linear-retry,m-grouped'; First = 'm-linear'; Reason = '*copia 1 (mm): se pidió*' },
        @{ Fault = 'ArrayRadialWrongWay'; Steps = 'm-radial'; First = 'm-radial'; Reason = '*copia 1 (mm): se pidió*' },
        @{ Fault = 'ArrayGroupMissing'; Steps = 'm-grouped'; First = 'm-grouped'; Reason = '*matriz agrupada leída*' },
        @{ Fault = 'ArrayUnchecked'; Steps = 'm-door'; First = 'm-door'; Reason = '*succeeded*' })) {
    $p921Off = (Invoke-FakeSequence @{ ($case.Fault) = $true } -All).Result
    $p921Failed = (@($p921Off.steps | Where-Object { !$_.passed } | ForEach-Object { $_.key }) -join ',')
    Assert ($p921Failed -eq $case.Steps -and [string](Get-StepField $p921Off $case.First 'reason') -like $case.Reason) "P9-21 $($case.Fault) fails exactly $($case.Steps) naming what was read: $(Get-FailedSteps $p921Off)"
}

# --- P9-20: railings (barandas, after matrices) along sketched paths, one hosted by a floor of their own ---
# P9-24: a flipped railing, a stair of the group, a host floor on another level (host_level_mismatch), a floor as stair host
# (host_not_stair_or_ramp) and the gap refused path_not_continuous. Place on Host on that stair runs in modificar (below):
# the railings Revit made with the stair are deleted first, since a host that has railings is refused host_has_railings.
$p920Outcomes = [ordered]@{ 'h-types' = 'ok'; 'h-floor' = 'ok'; 'h-open' = 'ok'; 'h-open-retry' = 'ok'; 'h-hosted' = 'ok'; 'h-flipped' = 'ok'; 'h-stair' = 'ok'; 'h-type-floor' = 'type_not_railing'; 'h-host-wall' = 'host_not_floor'; 'h-host-level' = 'host_level_mismatch'; 'h-on-floor' = 'host_not_stair_or_ramp'; 'h-gap' = 'path_not_continuous'; 'h-crossed' = 'boundary_self_intersecting'; 'h-short' = 'curve_too_short' }
$p920Order = (@($full.steps | Where-Object { $_.group -eq 'barandas' } | ForEach-Object { $_.key }) -join ',')
Assert ($p920Order -eq (@($p920Outcomes.Keys) -join ',')) "P9-20: group barandas steps in order: got '$p920Order'"
foreach ($entry in $p920Outcomes.GetEnumerator()) { Assert ((Get-StepField $full $entry.Key 'passed') -eq $true -and [string](Get-CataloguePath (Get-StepField $full $entry.Key 'response') 'code') -eq $entry.Value) "P9-20 step $($entry.Key) must end $($entry.Value): $(Get-StepField $full $entry.Key 'reason')" }
# An open path of a line, a centre arc and a line with a base offset, and a closed rectangle hosted by the floor without
# one: a readback that repeats the request, drops the arc, the offset or the host cannot pass both.
$p920Open = @(Get-RequestValue $full 'h-open' 'args.path')
$p920Hosted = @(Get-RequestValue $full 'h-hosted' 'args.path')
Assert ($p920Open.Count -eq 3 -and [string]$p920Open[1].kind -eq 'arc' -and [double]$p920Open[1].radius_mm -eq 1000 -and [double](Get-RequestValue $full 'h-open' 'args.base_offset_mm') -eq 150 -and $null -eq (Get-RequestValue $full 'h-open' 'args.host_floor_uid')) 'P9-20: an open railing of a line, an arc and a line, 150 mm up, unhosted'
Assert ($p920Hosted.Count -eq 4 -and [string](Get-RequestValue $full 'h-hosted' 'args.host_floor_uid') -eq [string](Get-CatalogueFirstCreated (Get-StepField $full 'h-floor' 'response')) -and [double]$p920Hosted[3].end[0] -eq [double]$p920Hosted[0].start[0] -and [double]$p920Hosted[3].end[1] -eq [double]$p920Hosted[0].start[1]) 'P9-20: a closed railing hosted by the floor of the group'
Assert ([string](Get-RequestValue $full 'h-open' 'args.type') -eq [string]$full.picked['railing_type'] -and [string](Get-RequestValue $full 'h-type-floor' 'args.type') -eq [string]$full.picked['floor_type'] -and [string](Get-RequestValue $full 'h-host-wall' 'args.host_floor_uid') -eq [string](Get-CatalogueFirstCreated (Get-StepField $full 'wall-arc' 'response'))) 'P9-20: the railings ask the listed railing type, the refusals the floor type and the curved wall'
# P9-24: the flipped railing, the stair and Place on Host on it, the floor on another level and the floor as stair host.
$p924Floor = [string](Get-CatalogueFirstCreated (Get-StepField $full 'h-floor' 'response'))
$p924Stair = [string](Get-CatalogueFirstCreated (Get-StepField $full 'h-stair' 'response'))
Assert ((Get-RequestValue $full 'h-flipped' 'args.flipped') -eq $true -and @(Get-RequestValue $full 'h-flipped' 'args.path').Count -eq 1 -and $null -eq (Get-RequestValue $full 'h-open' 'args.flipped') -and [string](Get-RequestValue $full 'h-flipped' 'args.type') -eq [string]$full.picked['railing_type']) 'P9-24: one railing asks flipped true, the others leave it out'
Assert ([string](Get-RequestValue $full 'h-stair' 'args.base_level') -eq [string]$full.picked['level_low'] -and [string](Get-RequestValue $full 'm-on-stair' 'args.host_uid') -eq $p924Stair -and $p924Stair -ne '' -and [string](Get-RequestValue $full 'm-on-stair' 'args.type') -eq [string]$full.picked['railing_type']) 'P9-24: Place on Host asks the stair of the group and the listed railing type'
# P9-24 review: at the end of modificar, the stair's own railings deleted (dry run, then confirmed), Place on Host on the
# bare stair, then again on the stair that now has railings (host_has_railings).
$p924Modify = [ordered]@{ 'm-stair-railings-dry' = 'ok'; 'm-stair-railings-delete' = 'ok'; 'm-on-stair' = 'ok'; 'm-on-stair-again' = 'host_has_railings' }
# P9-30: those four are followed only by the P9-30 stringer steps (below), so they are the four before the last three.
$p924Tail = (@($full.steps | Where-Object { $_.group -eq 'modificar' } | Select-Object -Last 7 | Select-Object -First 4 | ForEach-Object { $_.key }) -join ',')
Assert ($p924Tail -eq (@($p924Modify.Keys) -join ',')) "P9-24: modificar ends with the stair railings deleted and Place on Host: got '$p924Tail'"
foreach ($entry in $p924Modify.GetEnumerator()) { Assert ((Get-StepField $full $entry.Key 'passed') -eq $true -and [string](Get-CataloguePath (Get-StepField $full $entry.Key 'response') 'code') -eq $entry.Value) "P9-24 step $($entry.Key) must end $($entry.Value): $(Get-StepField $full $entry.Key 'reason')" }
$p924StairRailings = @(Get-CatalogueList (Get-CataloguePath (Get-StepField $full 'h-stair' 'response') 'readback.stairs') 'railing_unique_ids' | ForEach-Object { $_ } | ForEach-Object { [string]$_ })
$p924Deleted = @(Get-CatalogueList (Get-StepField $full 'm-stair-railings-delete' 'response') 'deleted' | ForEach-Object { $_ } | ForEach-Object { [string]$_ })
$p924Placed = @(Get-CatalogueList (Get-StepField $full 'm-on-stair' 'response') 'created' | ForEach-Object { $_ } | ForEach-Object { [string]$_ })
$p924Existing = @(Get-CatalogueList (Get-CataloguePath (Get-StepField $full 'm-on-stair' 'response') 'readback') 'existing_railing_unique_ids' | ForEach-Object { $_ } | ForEach-Object { [string]$_ })
Assert ($p924StairRailings.Count -ge 1 -and (@(Get-RequestValue $full 'm-stair-railings-delete' 'args.element_uids') -join ',') -eq ($p924StairRailings -join ',') -and @($p924StairRailings | Where-Object { $_ -notin $p924Deleted }).Count -eq 0) 'P9-24: the railings stair.create made are deleted before Place on Host'
Assert ($p924Placed.Count -ge 1 -and $p924Existing.Count -eq 0 -and @($p924Placed | Where-Object { $_ -in $p924Existing }).Count -eq 0 -and [string](Get-RequestValue $full 'm-on-stair-again' 'args.host_uid') -eq $p924Stair) 'P9-24: Place on Host on the bare stair, created and existing railings disjoint, then again on the same stair'
# P9-27: the dry run of that delete names neither the stair nor any other element the catalogue made among its
# dependents (checked on the clean run); a dry run that does fails, and the delete is then not sent.
$p927Guard = 'dependientes sin la escalera ni otro elemento del catálogo'
Assert (@(Get-StepField $full 'm-stair-railings-dry' 'comparisons' | ForEach-Object { $_ } | Where-Object { [string]$_.check -eq $p927Guard -and $_.ok -eq $true }).Count -eq 1) "P9-27: the stair railings' dry run checks its dependents against the stair and the catalogue's elements: $(Get-StepField $full 'm-stair-railings-dry' 'reason')"
foreach ($p927Case in @(@{ Key = 'h-stair'; Name = 'the stair' }, @{ Key = 'h-floor'; Name = 'the floor of the railings group' })) {
    $p927State = @{ Uid = $null }
    $p927Run = (Invoke-FakeSequence -All -Wrap {
            param($index, $key, $json, $inner)
            $reply = & $inner $index $key $json
            if ($key -eq $p927Case.Key) { $p927State.Uid = [string](Get-CatalogueFirstCreated ($reply.output | ConvertFrom-Json)) }
            if ($key -eq 'm-stair-railings-dry' -and $p927State.Uid) {
                $tampered = $reply.output | ConvertFrom-Json
                $tampered.readback.delete.dependents = @($p927State.Uid)
                $reply.output = $tampered | ConvertTo-Json -Depth 64 -Compress
            }
            $reply
        }).Result
    Assert ($p927State.Uid -and (Get-StepField $p927Run 'm-stair-railings-dry' 'passed') -ne $true -and [string](Get-StepField $p927Run 'm-stair-railings-dry' 'reason') -like "*$p927Guard*$($p927State.Uid)*" -and $null -eq (Get-StepField $p927Run 'm-stair-railings-delete' 'request')) "P9-27: a dry run naming $($p927Case.Name) among the stair railings' dependents fails and nothing is deleted: $(Get-StepField $p927Run 'm-stair-railings-dry' 'reason')"
}
# P9-30: modificar ends with the railings Place on Host put on the stair deleted again (dry run, then confirmed) and
# Place on Host on the bare stair with position stringer; every reply names the position asked and whether each railing
# was verified on it, and the rails returned with their host railing.
$p930Modify = [ordered]@{ 'm-placed-railings-dry' = 'ok'; 'm-placed-railings-delete' = 'ok'; 'm-on-stair-stringer' = 'ok' }
$p930Tail = (@($full.steps | Where-Object { $_.group -eq 'modificar' } | Select-Object -Last 3 | ForEach-Object { $_.key }) -join ',')
Assert ($p930Tail -eq (@($p930Modify.Keys) -join ',')) "P9-30: modificar ends with the placed railings deleted and Place on Host on the stringer: got '$p930Tail'"
foreach ($entry in $p930Modify.GetEnumerator()) { Assert ((Get-StepField $full $entry.Key 'passed') -eq $true -and [string](Get-CataloguePath (Get-StepField $full $entry.Key 'response') 'code') -eq $entry.Value) "P9-30 step $($entry.Key) must end $($entry.Value): $(Get-StepField $full $entry.Key 'reason')" }
$p930Deleted = @(Get-CatalogueList (Get-StepField $full 'm-placed-railings-delete' 'response') 'deleted' | ForEach-Object { $_ } | ForEach-Object { [string]$_ })
$p930Asked = @(Get-RequestValue $full 'm-placed-railings-delete' 'args.element_uids' | ForEach-Object { $_ } | ForEach-Object { [string]$_ })
Assert ($p924Placed.Count -ge 1 -and ($p930Asked -join ',') -eq ($p924Placed -join ',') -and (Get-RequestValue $full 'm-placed-railings-dry' 'args.dry_run') -eq $true -and @($p924Placed | Where-Object { $_ -notin $p930Deleted }).Count -eq 0) 'P9-30: every railing m-on-stair placed is deleted (dry run, then confirmed) before the stringer step'
$p930Stringer = Get-StepField $full 'm-on-stair-stringer' 'response'
$p930Railings = @(Get-CatalogueList (Get-CataloguePath $p930Stringer 'readback') 'railings' | ForEach-Object { $_ })
$p930Rails = @(Get-CatalogueList (Get-CataloguePath $p930Stringer 'readback') 'rails' | ForEach-Object { $_ })
Assert ([string](Get-RequestValue $full 'm-on-stair-stringer' 'args.position') -eq 'stringer' -and [string](Get-RequestValue $full 'm-on-stair-stringer' 'args.host_uid') -eq $p924Stair -and $null -eq (Get-RequestValue $full 'm-on-stair' 'args.position')) 'P9-30: the stringer step asks position stringer on the stair of the group; m-on-stair leaves it out (treads)'
Assert ([string](Get-CataloguePath $p930Stringer 'readback.position_requested') -eq 'stringer' -and (Get-CataloguePath $p930Stringer 'readback.position_verified') -eq $true -and $p930Railings.Count -ge 1 -and @($p930Railings | Where-Object { [string]$_.position -ne 'stringer' -or $_.position_verified -ne $true }).Count -eq 0 -and [string](Get-CataloguePath (Get-StepField $full 'm-on-stair' 'response') 'readback.position_requested') -eq 'treads') 'P9-30: the fake echoes the position asked and every railing verified on it'
Assert ($p930Rails.Count -ge 1 -and @($p930Rails | Where-Object { [string]$_.kind -notin 'top_rail', 'handrail' -or [string]$_.host_railing_unique_id -notin @($p930Railings | ForEach-Object { [string]$_.unique_id }) }).Count -eq 0) 'P9-30: the fake echoes the rails returned, each hosted by a railing placed'
Assert ([string](Get-RequestValue $full 'h-host-level' 'args.host_floor_uid') -eq $p924Floor -and [string](Get-RequestValue $full 'h-host-level' 'args.level') -ne [string]$full.picked['level'] -and [string](Get-RequestValue $full 'h-on-floor' 'args.host_uid') -eq $p924Floor) 'P9-24: the floor of the group asked on another level, and as a stair host'
# One wrong effect per check.
$p933Unchecked = $null
foreach ($case in @(
        @{ Fault = 'RailingPathOff'; Steps = 'h-open,h-open-retry,h-hosted,h-flipped'; First = 'h-open'; Reason = '*tramo 1 (mm, 0.5)*' },
        @{ Fault = 'RailingOffsetIgnored'; Steps = 'h-open,h-open-retry'; First = 'h-open'; Reason = '*desfase de la base (mm): se pidió 150.0, se observó 0*' },
        @{ Fault = 'RailingTypeOff'; Steps = 'h-open,h-open-retry,h-hosted,h-flipped,m-on-stair,m-placed-railings-dry,m-placed-railings-delete,m-on-stair-stringer'; First = 'h-hosted'; Reason = '*tipo de baranda*' },
        @{ Fault = 'RailingHostOff'; Steps = 'h-hosted'; First = 'h-hosted'; Reason = '*suelo anfitrión*' },
        @{ Fault = 'RailingFlipIgnored'; Steps = 'h-flipped'; First = 'h-flipped'; Reason = '*lado del recorrido*' },
        @{ Fault = 'RailingHostUnrequested'; Steps = 'h-open,h-open-retry,h-flipped'; First = 'h-open'; Reason = '*sin anfitrión*' },
        @{ Fault = 'RailingOnHostOff'; Steps = 'm-on-stair,m-placed-railings-dry,m-placed-railings-delete,m-on-stair-stringer'; First = 'm-on-stair'; Reason = '*escalera anfitriona*' },
        @{ Fault = 'RailingOnHostOverlap'; Steps = 'm-on-stair,m-placed-railings-dry,m-placed-railings-delete,m-on-stair-stringer'; First = 'm-on-stair'; Reason = '*ya existentes*' },
        # P9-30: a railing read on the treads when asked on the stringer, and a rail hosted by the stair instead of a railing.
        @{ Fault = 'RailingPositionIgnored'; Steps = 'm-on-stair-stringer'; First = 'm-on-stair-stringer'; Reason = '*posición*stringer*treads*' },
        @{ Fault = 'RailingRailHostOff'; Steps = 'm-on-stair,m-placed-railings-dry,m-placed-railings-delete,m-on-stair-stringer'; First = 'm-on-stair'; Reason = '*baranda anfitriona del pasamanos*' },
        @{ Fault = 'RailingPathReversedUnflipped'; Steps = 'h-open,h-open-retry,h-hosted,h-flipped'; First = 'h-hosted'; Reason = '*lado del recorrido*' },
        @{ Fault = 'RailingUnchecked'; Steps = 'h-type-floor,h-host-wall,h-host-level,h-on-floor,m-on-stair-again,m-on-stair-stringer'; First = 'h-host-wall'; Reason = '*succeeded*' })) {
    $p920Off = (Invoke-FakeSequence @{ ($case.Fault) = $true } -All).Result
    $p920Failed = (@($p920Off.steps | Where-Object { !$_.passed } | ForEach-Object { $_.key }) -join ',')
    Assert ($p920Failed -eq $case.Steps -and [string](Get-StepField $p920Off $case.First 'reason') -like $case.Reason) "P9-20 $($case.Fault) fails exactly $($case.Steps) naming what was read: $(Get-FailedSteps $p920Off)"
    if ($case.Fault -eq 'RailingUnchecked') { $p933Unchecked = $p920Off }
}
# P9-33: with RailingUnchecked, m-on-stair-again is not refused host_has_railings (it places railings on the stair that
# m-placed-railings-delete never deletes), so m-on-stair-stringer is not sent: it never reaches a stair that still has railings.
Assert ($null -ne $p933Unchecked -and $null -eq (Get-StepField $p933Unchecked 'm-on-stair-stringer' 'request') -and $null -eq (Get-StepField $p933Unchecked 'm-on-stair-stringer' 'response') -and [string](Get-StepField $p933Unchecked 'm-on-stair-stringer' 'reason') -like '*no enviado*m-on-stair-again*host_has_railings*' -and (Get-StepField $p933Unchecked 'm-placed-railings-delete' 'passed') -eq $true) "P9-33: RailingUnchecked: m-on-stair-stringer is not sent after m-on-stair-again was not refused host_has_railings: $(Get-StepField $p933Unchecked 'm-on-stair-stringer' 'reason')"
Assert ($full.picked['m_on_stair_again_refused'] -eq $true -and $null -ne (Get-StepField $full 'm-on-stair-stringer' 'request')) 'P9-33: in the full run m-on-stair-again is refused host_has_railings, recorded, and the stringer step is sent'
# P9-33: a railing position or a rail host Revit gives none to read passes (as the add-in accepts it) but is never silent:
# each Place on Host step records a 'sin verificar' row per unverified railing or rail, with Revit's note; the full run none.
$p933Unread = (Invoke-FakeSequence @{ RailingPositionUnread = $true; RailingRailHostUnread = $true } -All).Result
Assert ($p933Unread.all_passed -and $p933Unread.overall.failed -eq 0) "P9-33: an unread position and unread rail hosts fail nothing: $(Get-FailedSteps $p933Unread)"
foreach ($p933Key in 'm-on-stair', 'm-on-stair-stringer') {
    $p933Rows = @(Get-StepField $p933Unread $p933Key 'comparisons' | ForEach-Object { $_ } | Where-Object { $null -ne $_ -and [string]$_.check -like 'sin verificar*' })
    $p933Position = @($p933Rows | Where-Object { [string]$_.check -like '*posición*' -and [string]$_.observed -like '*no placement position to read*unverified*' -and $_.ok -eq $true })
    $p933Host = @($p933Rows | Where-Object { [string]$_.check -like '*pasamanos*' -and $_.ok -eq $true })
    $p933Railings = @(Get-CatalogueList (Get-CataloguePath (Get-StepField $p933Unread $p933Key 'response') 'readback') 'railings' | ForEach-Object { $_ })
    $p933Rails = @(Get-CatalogueList (Get-CataloguePath (Get-StepField $p933Unread $p933Key 'response') 'readback') 'rails' | ForEach-Object { $_ })
    Assert ($p933Railings.Count -ge 1 -and $p933Position.Count -eq $p933Railings.Count -and $p933Rails.Count -ge 1 -and $p933Host.Count -eq $p933Rails.Count) "P9-33: $p933Key records one 'sin verificar' row per unverified railing position and rail host: $(ConvertTo-CatalogueText $p933Rows)"
    Assert (@(Get-StepField $full $p933Key 'comparisons' | ForEach-Object { $_ } | Where-Object { $null -ne $_ -and [string]$_.check -like 'sin verificar*' }).Count -eq 0) "P9-33: $p933Key in the full run (every position and host verified) records no 'sin verificar' row"
}
Assert ([string]$p933Unread.picked['railing_unverified'] -like '*m-on-stair-stringer*' -and $null -eq $full.picked['railing_unverified']) "P9-33: the run record's picked names the steps with something unverified, none in the full run: $(ConvertTo-CatalogueText $p933Unread.picked['railing_unverified'])"
# P9-36: the rail-host 'sin verificar' row names the railings placed as one string (their ids joined), not an array.
# P9-38: the rows that break it, and the message naming each row's requested type and value.
function Get-TestRailHostBad($Rows, [string[]]$Ids) { return @($Rows | Where-Object { $row = $_; $row.requested -isnot [string] -or @($Ids | Where-Object { !([string]$row.requested).Contains($_) }).Count }) }
function Format-TestRailHostRequested($Rows) { return (@($Rows | ForEach-Object { "$(if ($null -eq $_.requested) { "'null'" } else { $_.requested.GetType().Name }) $(ConvertTo-CatalogueText $_.requested)" }) -join '; ') }
foreach ($p936Key in 'm-on-stair', 'm-on-stair-stringer') {
    $p936Ids = @(Get-CatalogueList (Get-CataloguePath (Get-StepField $p933Unread $p936Key 'response') 'readback') 'railings' | ForEach-Object { $_ } | ForEach-Object { [string]$_.unique_id })
    $p936HostRows = @(Get-StepField $p933Unread $p936Key 'comparisons' | ForEach-Object { $_ } | Where-Object { $null -ne $_ -and [string]$_.check -like 'sin verificar*pasamanos*' })
    $p936Bad = @(Get-TestRailHostBad $p936HostRows $p936Ids)
    Assert ($p936Ids.Count -ge 1 -and $p936HostRows.Count -ge 1 -and $p936Bad.Count -eq 0) "P9-36: $p936Key rail-host 'sin verificar' rows name the railings placed as one joined string: $(Format-TestRailHostRequested $p936HostRows)"
}
# P9-38: a planted rail-host row with a null requested value fails the check, and its message quotes 'null' (a bare null
# word would run as a command and throw instead of naming the value).
$p938Planted = @([pscustomobject]@{ check = 'sin verificar: baranda anfitriona del pasamanos p938-rail'; requested = $null; observed = 'p938'; ok = $true })
$p938PlantedBad = @(Get-TestRailHostBad $p938Planted @('p938-railing'))
$p938Message = try { Format-TestRailHostRequested $p938Planted } catch { "threw $($_.Exception.GetType().Name): $($_.Exception.Message)" }
Assert ($p938PlantedBad.Count -eq 1 -and $p938Message -ceq "'null' null") "P9-38: a rail-host row with a null requested value fails with a clean message quoting 'null': $p938Message"
# P9-36: the owner console of the -Catalogue (the block of scripts/owner-native-session.ps1 after the run outcome, run with
# the variables the session sets) prints every picked.railing_unverified note, and the run line never ends in a silent
# TODO OK when railing evidence is unverified; a failing railing step's unverified notes are kept and printed too.
$p936ConsoleMatch = [regex]::Match([IO.File]::ReadAllText((Join-Path $root 'scripts/owner-native-session.ps1')), '(?s)\$run\.outcome = Format-CatalogueSummary \$sequence\r?\n(?<console>.*?Say ">>> Ejecución \$\{i\}: [^\r\n]*)')
Assert $p936ConsoleMatch.Success 'P9-36: the catalogue console block of scripts/owner-native-session.ps1 is found'
$p936Console = [scriptblock]::Create($p936ConsoleMatch.Groups['console'].Value)
function Get-TestConsoleLines($Sequence) {
    $sequence = $Sequence
    $i = 1
    $cataloguePath = 'catalogue-run1.json'
    $catalogueRailingUnverified = 0
    $run = [ordered]@{ outcome = (Format-CatalogueSummary $Sequence) }
    $consoleLines = [Collections.Generic.List[string]]::new()
    function Say([string]$text) { $consoleLines.Add($text) }
    . $p936Console
    # Unrolled: the callers collect the lines with @(), which would nest an array returned whole.
    return $consoleLines.ToArray()
}
$p936Notes = @($p933Unread.picked['railing_unverified'] | Where-Object { $null -ne $_ } | ForEach-Object { [string]$_ })
$p936Lines = @(Get-TestConsoleLines $p933Unread)
$p936Missing = @($p936Notes | Where-Object { $note = $_; @($p936Lines | Where-Object { $_ -like '*Sin verificar*' -and $_.Contains($note) }).Count -eq 0 })
$p936RunLine = [string](@($p936Lines | Where-Object { $_ -like '>>> Ejecución 1:*' }) | Select-Object -Last 1)
Assert ($p936Notes.Count -ge 2 -and $p936Missing.Count -eq 0 -and $p936RunLine -like "*TODO OK*$($p936Notes.Count) sin verificar en barandas*") "P9-36: the owner console prints every unverified railing note and the run line counts them: $($p936Lines -join ' / ')"
$p936FullLines = @(Get-TestConsoleLines $full)
Assert (@($p936FullLines | Where-Object { $_ -like '*sin verificar*' }).Count -eq 0 -and @($p936FullLines | Where-Object { $_ -like '>>> Ejecución 1:*' }).Count -eq 1) "P9-36: with every railing verified the owner console prints no 'sin verificar' line: $($p936FullLines -join ' / ')"
$p936Fail = (Invoke-FakeSequence @{ RailingOnHostOverlap = $true; RailingPositionUnread = $true } -All).Result
$p936FailNotes = @($p936Fail.picked['railing_unverified'] | Where-Object { $null -ne $_ } | ForEach-Object { [string]$_ } | Where-Object { $_ -like 'm-on-stair (paso fallido): posición de la baranda*sin verificar*' })
$p936FailRailings = @(Get-CatalogueList (Get-CataloguePath (Get-StepField $p936Fail 'm-on-stair' 'response') 'readback') 'railings' | ForEach-Object { $_ })
$p936FailLines = @(Get-TestConsoleLines $p936Fail)
Assert (!(Get-StepField $p936Fail 'm-on-stair' 'passed') -and $p936FailRailings.Count -ge 1 -and $p936FailNotes.Count -eq $p936FailRailings.Count -and @($p936FailNotes | Where-Object { $note = $_; @($p936FailLines | Where-Object { $_.Contains($note) }).Count -eq 0 }).Count -eq 0 -and @($p936FailLines | Where-Object { $_ -like '*Falló el paso*' -and $_.Contains("($(Get-StepField $p936Fail 'm-on-stair' 'description'))") }).Count -eq 1) "P9-36: a failing m-on-stair keeps and prints its unverified notes: $(ConvertTo-CatalogueText $p936Fail.picked['railing_unverified']) / $($p936FailLines -join ' / ')"
# P9-36: the contracts railing paragraph names MissingHostRailingId and the rollback of a host railing id naming no element.
$p936Contract = @([IO.File]::ReadAllLines((Join-Path $root 'docs/contracts/module-contracts.md')) | Where-Object { $_.StartsWith('Railings (`RevitCommandCatalogue.Railings`', [StringComparison]::Ordinal) })
Assert ($p936Contract.Count -eq 1 -and $p936Contract[0].Contains('MissingHostRailingId') -and $p936Contract[0] -match 'names no element[^.]*rolled back') "P9-36: the contracts railing paragraph names MissingHostRailingId and rolls back a host railing id that names no element"
# P9-38: the railing step comment says why a step that fails before its check has no unverified notes.
$p938Steps = [IO.File]::ReadAllText((Join-Path $root 'scripts/owner-catalogue-steps.ps1'))
$p938Comment = [regex]::Match($p938Steps, '(?m)((?:^#[^\r\n]*\r?\n)+)function Test-CatalogueRailingOnHost\b').Groups[1].Value -replace '\r?\n# ?', ' '
Assert ($p938Comment -match 'fails before its check \(wrong status, no reply\)[^.]*no readback[^.]*no notes') "P9-38: the Test-CatalogueRailingOnHost comment says a step failing before its check (wrong status, no reply) has no readback and so no notes: $p938Comment"
# P9-40: the in-process -Catalogue total is pinned, not only reported (the real-CLI railing run is checked against it).
Assert ($full.overall.total -eq 247 -and @($full.steps).Count -eq 247) "P9-40: the in-process -Catalogue runs exactly 247 steps (P9-80: 221 and the ten of aberturas; P9-81: and the ten of enlazar; P9-82: and the six of platea): $($full.overall.total)"
# P9-40: -RailingFaults refuses a well-formed railing fault the fake executor does not know, before the pipe is ready. The
# typo RailingPositonUnread (for RailingPositionUnread) is planted: the fake pipe exits failing, names it, and never
# writes its ready file (a misspelt fault would otherwise turn nothing on and the faulted run would pass unfaulted).
$p940Pwsh = (Get-Process -Id $PID).Path
$p940Ready = [IO.Path]::Combine([IO.Path]::GetTempPath(), 'bim-p940-ready-' + [guid]::NewGuid() + '.txt')
$p940Log = [IO.Path]::Combine([IO.Path]::GetTempPath(), 'bim-p940-log-' + [guid]::NewGuid() + '.txt')
$p940Start = [Diagnostics.ProcessStartInfo]::new($p940Pwsh)
foreach ($argument in @('-NoProfile', '-File', "$PSScriptRoot/fake-revit-command-pipe.ps1", '-PipeName', ('bim-p940-' + (Get-Random -Minimum 100000 -Maximum 999999)), '-DocumentUid', $documentUid, '-ReadyFile', $p940Ready, '-LogFile', $p940Log, '-MaxRequests', '1', '-TimeoutSeconds', '5', '-RailingFaults', 'RailingPositonUnread')) { $p940Start.ArgumentList.Add($argument) }
$p940Start.UseShellExecute = $false
$p940Start.RedirectStandardOutput = $true
$p940Start.RedirectStandardError = $true
$p940Server = [Diagnostics.Process]::Start($p940Start)
try {
    $null = $p940Server.StandardOutput.ReadToEndAsync()
    $p940Err = $p940Server.StandardError.ReadToEndAsync()
    $p940Exited = $p940Server.WaitForExit(60000)
    $p940Text = if ($p940Exited) { $p940Err.GetAwaiter().GetResult() -replace '[\r\n]+', ' ' } else { 'still running after 60 s' }
    # pwsh may wrap the error message across '|' gutter lines and colour it: compared without colour codes, whitespace or gutters.
    $p940Squashed = $p940Text -replace '\x1b\[[0-9;]*m', '' -replace '[\s|]', ''
    Assert ($p940Exited -and $p940Server.ExitCode -ne 0 -and !(Test-Path -LiteralPath $p940Ready) -and $p940Squashed.Contains("doesnotknow:'RailingPositonUnread'") -and $p940Squashed.Contains('RailingPositionUnread')) "P9-40: -RailingFaults RailingPositonUnread (a typo) is refused before the pipe is ready, naming it and the known faults: $p940Text"
} finally {
    if (!$p940Server.HasExited) { $p940Server.Kill() }
    $p940Server.Dispose()
    foreach ($file in $p940Ready, $p940Log) { if (Test-Path -LiteralPath $file) { Remove-Item -LiteralPath $file -Force } }
}
# P9-42: the fake pipe scrapes the railing faults it knows from the executor's Faults.ContainsKey('Railing<Name>') calls
# and collects the executor's Railing fault keys another way (any quoted Railing<Name> after Faults on a line); when the
# scrape misses one of those, it throws a named error before the pipe is ready. Planted on copies of the pipe and the
# executor in a temporary folder, the copy writing one check as Faults.ContainsKey("RailingPathOff") (double quotes).
# P9-44: the guard compares the sets, not the counts: in a second plant the pipe copy's scrape also finds a key the
# executor never checks (RailingPlantedExtra), so both sets have the same count and only the missed name tells them apart.
# P9-46: on Unix a .NET pipe is a socket at <temp>/CoreFxPipe_<name>; sun_path holds 108 bytes on Linux (104 on macOS)
# including a terminating NUL, so the path is at most 107 characters (103 on macOS). In CI the temp folder is deep (101
# characters with that prefix), so run 51213270773 went red on Linux for that limit, not for the guard. The pipe name is
# now short ('p' and 3 digits, 105 characters in CI) and the socket path length is part of the check, so a red names its
# reason: with the old count guard put back, run 51315082482 went red on Linux for the guard itself (ready True, socket
# path within the limit).
# P9-48: a random 3-digit name could meet a stale CoreFxPipe_ socket left by an earlier run killed before it closed its
# pipe. The name is now 'p' and this process id in base 36 (at most 5 characters for Linux pids up to 4194304; with the
# 101-character '<temp>/CoreFxPipe_' prefix CI had in run 51213270773 that is at most 107 characters, an assumption
# about CI's temp folder, so P9-50 prints the length of each run as a notice too), and any entry already at that socket
# path is removed before the pipe starts. Planted: a stale entry there is removed.
# P9-50: the process id is unique only within this pid namespace, and the path only within this temp folder: a process
# with the same id in another pid namespace (another container) sharing the temp folder could own a live socket there.
# So of the CoreFxPipe_ entries only <temp>/CoreFxPipe_p<this pid in base 36> is touched (the plants' side paths
# <temp>/bim950<letter><pid> are used only when empty, and only what this run created there is deleted), and only a
# socket no listener accepts on (the connect is refused) or a plain file is removed; a live socket, a socket that
# cannot be probed, a directory or any entry that cannot be checked or removed is kept and named by a failed assertion
# (Clear-TestStaleSocket; planted on side paths with a live listener and a directory), and the pipe is then not
# started. The plant leaves a real stale Unix socket there, not a file. The 103-character macOS limit is in the check
# but untested: no CI job runs this file on macOS (macOS runs only the ifc-portable job), so neither it nor the socket
# plant has run there.
# P9-52: the side-path files of the bim950x and bim950t plants are written by Use-TestSideFile, which deletes a file
# only if it wrote it (planted: a file appearing there first is kept). Clear-TestStaleSocket's 'could not be probed'
# status is planted with a full listen queue (bim952w, Linux); its 'still there after removal' status is untested: it
# needs a delete that succeeds while the entry stays, which no plant here can arrange without another process.
# P9-52: the ENTRYNOTSUPPORTED warnings of the core job's artifact zip are not from this file. A one-off diagnostic step
# (run 51648112460) listed the 26 special entries under .bim/verification: all are FIFOs
# <temp>/clr-debug-pipe-<pid>-<n>-in/out of 13 .NET processes (the runtime's debugger pipes, left by a process killed or
# still running when the job uploads), none made while this file ran (in process or through the CLI), and no socket
# was left. The count was 26 on main long before P9-48 (14 in November, growing with other tests), so it is named here
# and not removed.
# P9-54: those FIFOs are out of this file's scope. Their creation times in run 51648112460 against that run's core job
# log put the 13 processes in other verify.ps1 steps, all run with TMPDIR=.bim/verification/<stamp>/tmp
# (Invoke-EvidenceCommand). The counts below are from run 51648112460 (P9-56): 2 in baton-coordination
# (tests/baton/verify.ps1), 2 in puente-modelado (tests/integration/test-puente-modelado.ps1, its bridge processes), 4
# in the build-* steps (dotnet build nodes still running), 3 in mcp-contract (tests/mcp, GenerateTypologyToolTests.cs
# process kills and TwiceReadToolTests.cs packaged server) and 2 in cli-inputs (tests/cli, GenerateTypologyTests.cs and
# SkillListTests.cs); none in catalogue-session or catalogue-session-cli.
$p948PidLeft = [long]$PID
$p948PidText = ''
do {
    $p948PidText = [string]('0123456789abcdefghijklmnopqrstuvwxyz'[[int]($p948PidLeft % 36)]) + $p948PidText
    $p948PidLeft = [long][Math]::Floor($p948PidLeft / 36)
} while ($p948PidLeft -gt 0)
function Test-TestSocketEntry([string]$Path) {
    & /bin/sh -c 'test -S "$1"' sh $Path
    return $LASTEXITCODE -eq 0
}
# P9-54: '<device>:<inode>' of the socket at $Path, or '' when no socket is there (GNU stat on Linux, BSD stat on macOS).
function Get-TestSocketId([string]$Path) {
    $id = & /bin/sh -c 'test -S "$1" && { stat -c %d:%i "$1" 2>/dev/null || stat -f %d:%i "$1"; }' sh $Path
    if ($LASTEXITCODE -ne 0) { return '' }
    return ([string]$id).Trim()
}
# P9-54: deletes the socket a listener of this run bound at $Path once the listener is disposed, only if the socket
# there is still that one ($Id, read right after the bind): between the Dispose and the delete another process may
# have put its own socket at the path, and that one is kept (planted with bim954i). Left open: the check and the
# delete are two steps, an inode number freed and reused in between would pass, and if .NET itself unlinks the bound
# file when the listener is disposed, that unlink is the runtime's and not checked here.
function Remove-TestOwnSocket([string]$Path, [string]$Id) {
    if (!$Id) { return 'kept: no socket id was read after the bind' }
    $now = Get-TestSocketId $Path
    if (!$now) { return 'kept: no socket is at the path' }
    if ($now -cne $Id) { return "kept: the socket at the path is another one ($now, not $Id)" }
    [IO.File]::Delete($Path)
    return 'removed'
}
# P9-56: runs Remove-TestOwnSocket where a plant cleans up after its listener, so what it keeps is not dropped silently.
# 'removed' and 'kept: no socket is at the path' (nothing of this run's is left: the runtime may unlink the bound file
# at Dispose) pass; any other kept status (no socket id was read right after the bind, so the socket there is left; or
# another socket is at the path) is a failed assertion naming the path and the status (planted with bim956k).
# P9-60: when $Record is given, $Record.Status gets the status, so a plant can tell which branch was taken.
function Assert-TestOwnSocketGone([string]$Path, [string]$Id, [hashtable]$Record) {
    $status = [string](Remove-TestOwnSocket $Path $Id)
    if ($Record) { $Record.Status = $status }
    Assert ($status -ceq 'removed' -or $status -ceq 'kept: no socket is at the path') "P9-56: the socket this run bound at $Path was not removed: '$status'"
}
# P9-50: leaves a real Unix socket at $Path with no listener, as a run killed before it closed its pipe leaves one.
# The socket is bound and listening at $Side, its file is moved to $Path, then the socket is closed. If .NET unlinks
# the file it bound when the socket is closed, that is $Side by then, so the moved socket file stays behind either
# way, with no listener. P9-50 review: an entry already at $Side or $Path is not touched (a named throw), and $Side is
# deleted only when this call bound it and did not move it.
# P9-56: and only when the socket at $Side is still the one it bound (Remove-TestOwnSocket with the device and inode
# read right after the bind). $Out.SocketId gets that id when $Out is given; the moved file keeps it, so a caller can
# delete $Path the same way. Left open: if the runtime unlinks the bound path at Dispose, that unlink goes by path, not
# by inode, and is not checked here.
# P9-58: $BeforeMove is a test hook run between the Listen and the move; bim958s uses it to make the move fail, which
# reaches the $Side delete after a failed move (a foreign socket swapped in at $Side is named unplanted at bim958s).
# P9-60: $Out.SideStatus gets the status that delete returned. bim958s prints which one ran: Linux core job
# 160319717812 showed 'kept: no socket is at the path' (.NET 8 unlinks the bound path at Dispose), so there the
# 'removed' branch (the [IO.File]::Delete line in Remove-TestOwnSocket) does not run at bim958s.
# P9-62: $AfterDispose is a test hook run after the Dispose and before that delete; bim962s uses it (with a hard link
# made in $BeforeMove) to put this run's own socket back at $Side, so the 'removed' branch is planted.
# P9-64: an $AfterDispose throw leaves this finally before Assert-TestOwnSocketGone runs (no side status is recorded
# and $Side is not deleted here); the plant's own finally then deletes any of its paths still holding this run's
# socket id (the id-checked loop at bim962s), so nothing of this run is left.
function New-TestStaleSocket([string]$Path, [string]$Side, [hashtable]$Out, [scriptblock]$BeforeMove,
    [scriptblock]$AfterDispose) {
    foreach ($taken in $Side, $Path) { if ([IO.File]::Exists($taken) -or [IO.Directory]::Exists($taken)) { throw "New-TestStaleSocket: an entry is already at $taken; left untouched" } }
    $socket = [Net.Sockets.Socket]::new([Net.Sockets.AddressFamily]::Unix, [Net.Sockets.SocketType]::Stream, [Net.Sockets.ProtocolType]::Unspecified)
    $bound = $false
    $moved = $false
    $sideId = ''
    try {
        $socket.Bind([Net.Sockets.UnixDomainSocketEndPoint]::new($Side))
        $bound = $true
        $sideId = Get-TestSocketId $Side
        if ($Out) { $Out.SocketId = $sideId }
        $socket.Listen(1)
        if ($BeforeMove) { & $BeforeMove }
        [IO.File]::Move($Side, $Path)
        $moved = $true
    } finally {
        $socket.Dispose()
        if ($bound -and !$moved) {
            if ($AfterDispose) { & $AfterDispose }
            $sideRecord = @{ Status = '' }
            Assert-TestOwnSocketGone $Side $sideId $sideRecord
            if ($Out) { $Out.SideStatus = $sideRecord.Status }
        }
    }
    return Test-TestSocketEntry $Path
}
# P9-50 review: true when nothing is at a side path this run wants to plant on; otherwise a named failed assertion, and
# the entry there is left untouched (the plant is skipped).
function Test-TestSidePathFree([string]$Path) {
    $free = !([IO.File]::Exists($Path) -or [IO.Directory]::Exists($Path))
    Assert $free "P9-50: an entry is already at the side path $Path; it is left untouched and the plant on it is skipped"
    return $free
}
# P9-66: the bim962s and bim966s $AfterDispose step, run with this run's hard link of its socket at $Keep. When the
# runtime unlinked $Side at Dispose (nothing is there) it renames the link back to $Side; otherwise it deletes the
# link. The label says which, and names a foreign entry at $Side apart from this run's socket still being there.
function Move-TestLinkBack([string]$Keep, [string]$Side, [string]$Id, [bool]$Linked) {
    $keepOwn = $Linked -and $Id -and (Get-TestSocketId $Keep) -ceq $Id
    if (!$keepOwn) { return 'no link of this run at the keep path' }
    if (!([IO.File]::Exists($Side) -or [IO.Directory]::Exists($Side) -or (Test-TestSocketEntry $Side))) {
        [IO.File]::Move($Keep, $Side)
        return 'renamed back: the runtime unlinked the side path at Dispose'
    }
    [IO.File]::Delete($Keep)
    if ((Get-TestSocketId $Side) -ceq $Id) { return 'link deleted: the runtime left the side path at Dispose' }
    return 'link deleted: a foreign entry is at the side path'
}
# P9-52: writes $Text to a new file at the side path $Path, runs $Body, then deletes the file only if this call wrote it
# (the made flag). The file is opened CreateNew, so an entry that appeared there after the side path was checked free
# makes the write throw ('already exists') before anything is written, and the flag stays false: it is neither
# overwritten nor deleted (planted below with bim952r).
function Use-TestSideFile([string]$Path, [string]$Text, [scriptblock]$Body) {
    $made = $false
    try {
        $stream = [IO.FileStream]::new($Path, [IO.FileMode]::CreateNew, [IO.FileAccess]::Write, [IO.FileShare]::None)
        $made = $true
        try {
            $bytes = [Text.Encoding]::UTF8.GetBytes($Text)
            $stream.Write($bytes, 0, $bytes.Length)
        } finally { $stream.Dispose() }
        & $Body
    } finally { if ($made -and [IO.File]::Exists($Path)) { [IO.File]::Delete($Path) } }
}
# P9-64: writes $Text to a new file at $Path for the bim958s, bim962s and bim964s target writes. The caller sets its
# written flag only after this returns, and its finally deletes the target only when that flag is set.
# It opens the file CreateNew, so an entry that appeared there after the free check makes it throw ('already exists')
# before anything is written: that entry is neither overwritten nor, as the flag stays false, deleted (bim964s).
function Write-TestNewFile([string]$Path, [string]$Text) {
    $stream = [IO.FileStream]::new($Path, [IO.FileMode]::CreateNew, [IO.FileAccess]::Write, [IO.FileShare]::None)
    try {
        $bytes = [Text.Encoding]::UTF8.GetBytes($Text)
        $stream.Write($bytes, 0, $bytes.Length)
    } finally { $stream.Dispose() }
}
# P9-66: the innermost exception of $Err (an ErrorRecord or an exception). PowerShell wraps a .NET method's throw in a
# MethodInvocationException, so the IOException a move or a CreateNew open throws is the inner one.
function Get-TestBaseError($Err) {
    $e = if ($Err -is [Management.Automation.ErrorRecord]) { $Err.Exception } else { $Err }
    if ($null -eq $e) { return $null }
    return $e.GetBaseException()
}
# P9-66: true when $Err is the error .NET throws for an entry already at the path (a CreateNew open or a move onto a
# taken path), tested without the message, which .NET localizes ('already exists' is the English text): the exact
# type IOException (not a subclass such as FileNotFoundException) and its HResult, the EEXIST errno 17 on Linux and
# macOS, or on Windows ERROR_FILE_EXISTS (0x80070050) or ERROR_ALREADY_EXISTS (0x800700B7) as an HRESULT.
# P9-68: the two Windows values are backed only by these literals: every plant that throws a real error into this
# check runs off Windows (core-windows skips those blocks) and the contract test below feeds made-up exceptions, so
# no Windows run has thrown either value here yet.
# P9-72: superseded on core-windows by the two probes below, which throw real errors on every runner and print the
# HResult seen: the P9-70 CreateNew open (ERROR_FILE_EXISTS, -2147024816 seen) and the P9-72 File.Move onto a taken
# path (ERROR_ALREADY_EXISTS, -2147024713 seen). Each core-windows run prints the HResult it sees in the probes' PASS
# lines and the P9-72 notice.
function Test-TestExistsError($Err) {
    $e = Get-TestBaseError $Err
    if ($null -eq $e -or $e.GetType() -ne [IO.IOException]) { return $false }
    return @(17, -2147024816, -2147024713) -contains $e.HResult
}
# P9-68: names $Err for a notice by its innermost exception's type and HResult, without the message (which carries
# the temp path).
function Get-TestErrorKind($Err) {
    $e = Get-TestBaseError $Err
    if ($null -eq $e) { return 'no exception' }
    return "$($e.GetType().FullName) HResult $($e.HResult)"
}
# P9-66 plant: Test-TestExistsError on a non-English message with the EEXIST HResult (bare and wrapped as PowerShell
# wraps a .NET throw), on the English text with another HResult, and on a FileNotFoundException.
$p966Localized = [IO.IOException]::new("Le fichier '/tmp/x' existe deja.", 17)
$p966Wrapped = [Management.Automation.MethodInvocationException]::new('Exception calling "Move"', $p966Localized)
$p966Other = [IO.IOException]::new("The file '/tmp/x' already exists.", 5)
$p966Missing = [IO.FileNotFoundException]::new("The file '/tmp/x' already exists.")
# P9-68: an IOException subclass carrying the EEXIST HResult 17 pins the exact-type check (HResult alone would match).
$p968Subclass = [IO.DirectoryNotFoundException]::new("Le dossier '/tmp/x' existe deja.")
$p968Subclass.HResult = 17
$p966Matches = @($p966Localized, $p966Wrapped, $p966Other, $p966Missing, $p968Subclass |
    ForEach-Object { Test-TestExistsError $_ })
Assert ($p966Matches -join ',' -ceq 'True,True,False,False,False') ("P9-66: Test-TestExistsError matches the" +
    " 'already exists' IOException by type and HResult, not by its English message (localized EEXIST, wrapped," +
    " English text with HResult 5, FileNotFoundException, P9-68: DirectoryNotFoundException with HResult" +
    " $($p968Subclass.HResult)): '$($p966Matches -join ',')', want 'True,True,False,False,False'")
# P9-70 probe: a real 'already exists' error on this runner (core-windows included, where every other plant that
# throws into Test-TestExistsError is skipped): Write-TestNewFile opens an existing temp file with FileMode.CreateNew.
# Test-TestExistsError must return True on the real exception, and the PASS line prints its type and HResult
# (Windows: ERROR_FILE_EXISTS -2147024816 expected; Linux and macOS: EEXIST 17).
$p970Status = 'not run'
$p970Exists = $false
$p970Kind = 'none'
$p970Text = ''
$p970File = [IO.Path]::GetTempFileName()
# P9-74: the existing file's text is one variable, written and compared.
$p970Want = 'p970 existing file'
try {
    [IO.File]::WriteAllText($p970File, $p970Want)
    try {
        Write-TestNewFile $p970File 'p970 overwrite'
        $p970Status = 'returned'
    } catch {
        $p970Status = 'threw'
        $p970Exists = Test-TestExistsError $_
        $p970Kind = Get-TestErrorKind $_
    }
    $p970Text = [IO.File]::ReadAllText($p970File)
} finally { if ([IO.File]::Exists($p970File)) { [IO.File]::Delete($p970File) } }
# P9-72: one condition, $p970Ok, gates both the PASS line and the Assert (status compared with -ceq).
$p970Ok = $p970Status -ceq 'threw' -and $p970Exists -and $p970Text -ceq $p970Want
$p970Os = if ($IsWindows) { 'Windows' } elseif ($IsMacOS) { 'macOS' } else { 'Linux' }
if ($p970Ok) { Write-Host "PASS P9-70 exists-error probe on ${p970Os}: Test-TestExistsError True on $p970Kind" }
Assert $p970Ok ("P9-70: opening" +
    " an existing temp file with FileMode.CreateNew throws an error Test-TestExistsError matches, and the file keeps" +
    " its text: status '$p970Status', exists error $p970Exists ($p970Kind), text '$p970Text'")
# P9-74 (replacing the P9-72 'Assert ($p970Ok -is [bool] -and $p970Ok)', which only repeated the Assert above): this
# script's own text gates the P9-70 PASS line and its Assert on the same variable, $p970Ok, once each.
$p974Self = [IO.File]::ReadAllLines($PSCommandPath)
$p974Pass = @($p974Self | Where-Object { $_ -clike 'if (*) { Write-Host "PASS P9-70 exists-error probe *' })
$p974Gate = @($p974Self | Where-Object { $_ -clike 'Assert * ("P9-70: opening"*' })
$p974PassVar = if ($p974Pass.Count -eq 1 -and $p974Pass[0] -cmatch '^if \((?<v>\$\w+)\) \{') { $Matches.v } else { '' }
$p974GateVar = if ($p974Gate.Count -eq 1 -and $p974Gate[0] -cmatch '^Assert (?<v>\$\w+) \(') { $Matches.v } else { '' }
Assert ($p974PassVar -ceq '$p970Ok' -and $p974GateVar -ceq '$p970Ok') ("P9-74: the P9-70 PASS line and its Assert" +
    " are each gated once on `$p970Ok: PASS line '$p974PassVar' ($($p974Pass.Count)), Assert '$p974GateVar'" +
    " ($($p974Gate.Count))")
# P9-72 probe: a real move onto a taken path on this runner (core-windows included): File.Move without overwrite
# moves one temp file onto another. Test-TestExistsError must return True on the real exception (Windows:
# ERROR_ALREADY_EXISTS -2147024713 expected; Linux and macOS: EEXIST 17); both files keep their text. The PASS line
# and a ::notice print the HResult seen; one condition, $p972Ok, gates the PASS line and the Assert.
$p972Status = 'not run'
$p972Exists = $false
$p972Kind = 'none'
$p972SourceText = ''
$p972TargetText = ''
$p972Source = [IO.Path]::GetTempFileName()
$p972Target = [IO.Path]::GetTempFileName()
# P9-74: each file's text is one variable, written and compared.
$p972SourceWant = 'p972 source file'
$p972TargetWant = 'p972 existing target'
try {
    [IO.File]::WriteAllText($p972Source, $p972SourceWant)
    [IO.File]::WriteAllText($p972Target, $p972TargetWant)
    try {
        [IO.File]::Move($p972Source, $p972Target)
        $p972Status = 'returned'
    } catch {
        $p972Status = 'threw'
        $p972Exists = Test-TestExistsError $_
        $p972Kind = Get-TestErrorKind $_
    }
    if ([IO.File]::Exists($p972Source)) { $p972SourceText = [IO.File]::ReadAllText($p972Source) }
    $p972TargetText = [IO.File]::ReadAllText($p972Target)
} finally {
    foreach ($p972File in @($p972Source, $p972Target)) { if ([IO.File]::Exists($p972File)) { [IO.File]::Delete($p972File) } }
}
$p972Ok = $p972Status -ceq 'threw' -and $p972Exists -and $p972SourceText -ceq $p972SourceWant -and
    $p972TargetText -ceq $p972TargetWant
if ($p972Ok) { Write-Host "PASS P9-72 move-onto-existing probe on ${p970Os}: Test-TestExistsError True on $p972Kind" }
# The notice is Windows-only: GitHub keeps 10 notices per step, and on core (Linux) the merged bim958s-bim966s notice
# takes its place (P9-76 budget: 2 notices; the P9-38 step-count notice is annotated first either way).
if ($IsWindows) {
    Add-TestNotice "::notice title=P9-72 File.Move exists probe on ${p970Os}::status $p972Status, exists error $p972Exists, $p972Kind"
}
Assert $p972Ok ("P9-72: File.Move onto an existing file throws an error Test-TestExistsError matches, and both" +
    " files keep their text: status '$p972Status', exists error $p972Exists ($p972Kind), source text" +
    " '$p972SourceText', target text '$p972TargetText'")
# P9-50: clears the entry at $Path and never throws; the status names what it found. Nothing there: 'free'. A socket
# no listener accepts on (the connect is refused) or a plain file: removed ('removed a stale socket' or 'removed a stale
# file'). Kept, with a status starting 'kept:', are a socket a listener still accepts on (another process, such as one
# with the same pid in another pid namespace sharing this temp folder, still uses it), a socket that could not be
# probed (a full listen queue answers a non-blocking connect with 'would block'), a directory, and any entry that could
# not be checked or removed. Writing to a socket path fails (ENXIO on Linux), so the check never opens the entry.
function Clear-TestStaleSocket([string]$Path) {
    try {
        if ([IO.Directory]::Exists($Path)) { return "kept: a directory is at $Path" }
        if (![IO.File]::Exists($Path)) { return 'free' }
        $kind = 'file'
        if (Test-TestSocketEntry $Path) {
            $kind = 'socket'
            $probe = [Net.Sockets.Socket]::new([Net.Sockets.AddressFamily]::Unix, [Net.Sockets.SocketType]::Stream, [Net.Sockets.ProtocolType]::Unspecified)
            try {
                $probe.Blocking = $false
                $probe.Connect([Net.Sockets.UnixDomainSocketEndPoint]::new($Path))
                return "kept: a live socket is at $Path (a listener accepted a connection)"
            } catch {
                $refused = $_.Exception
                while ($refused -and $refused -isnot [Net.Sockets.SocketException]) { $refused = $refused.InnerException }
                if (!$refused -or $refused.SocketErrorCode -ne [Net.Sockets.SocketError]::ConnectionRefused) { return "kept: the socket at $Path could not be probed: $($_.Exception.Message)" }
            } finally { $probe.Dispose() }
        }
        [IO.File]::Delete($Path)
        if ([IO.File]::Exists($Path) -or [IO.Directory]::Exists($Path)) { return "kept: the $kind at $Path is still there after removal" }
        return "removed a stale $kind"
    } catch { return "kept: the entry at $Path could not be checked or removed: $($_.Exception.Message)" }
}
if (!$IsWindows) {
    # P9-50 plants: a live socket (a listener still accepts) and a directory at a path are kept with a named status, and
    # a plain stale file is removed (on side paths, so the pipe's own path is not touched by them). P9-50 review: a side
    # path that already holds an entry is left untouched and named (Test-TestSidePathFree), and only what this run
    # created is deleted afterwards.
    $p950Live = [IO.Path]::Combine([IO.Path]::GetTempPath(), 'bim950l' + $p948PidText)
    $p950Dir = [IO.Path]::Combine([IO.Path]::GetTempPath(), 'bim950d' + $p948PidText)
    $p950File = [IO.Path]::Combine([IO.Path]::GetTempPath(), 'bim950f' + $p948PidText)
    $p950LiveMade = $p950DirMade = $p950FileMade = $false
    $p950LiveId = ''
    $p950LiveStatus = $p950DirStatus = $p950FileStatus = 'not planted: the side path was taken'
    $p950LiveKept = $p950DirKept = $p950FileGone = $false
    $p950Listener = [Net.Sockets.Socket]::new([Net.Sockets.AddressFamily]::Unix, [Net.Sockets.SocketType]::Stream, [Net.Sockets.ProtocolType]::Unspecified)
    try {
        if (Test-TestSidePathFree $p950Live) {
            $p950Listener.Bind([Net.Sockets.UnixDomainSocketEndPoint]::new($p950Live))
            $p950LiveMade = $true
            $p950LiveId = Get-TestSocketId $p950Live
            $p950Listener.Listen(4)
            $p950LiveStatus = [string](Clear-TestStaleSocket $p950Live)
            $p950LiveKept = Test-TestSocketEntry $p950Live
        }
        if (Test-TestSidePathFree $p950Dir) {
            $null = [IO.Directory]::CreateDirectory($p950Dir)
            $p950DirMade = $true
            $p950DirStatus = [string](Clear-TestStaleSocket $p950Dir)
            $p950DirKept = [IO.Directory]::Exists($p950Dir)
        }
        if (Test-TestSidePathFree $p950File) {
            [IO.File]::WriteAllText($p950File, 'p950 stale file')
            $p950FileMade = $true
            $p950FileStatus = [string](Clear-TestStaleSocket $p950File)
            $p950FileGone = ![IO.File]::Exists($p950File)
        }
    } catch {
        $p950LiveStatus = $p950DirStatus = $p950FileStatus = "threw: $($_.Exception.Message)"
        $p950LiveKept = $p950DirKept = $p950FileGone = $false
    } finally {
        $p950Listener.Dispose()
        if ($p950LiveMade) { Assert-TestOwnSocketGone $p950Live $p950LiveId }
        if ($p950DirMade -and [IO.Directory]::Exists($p950Dir)) { [IO.Directory]::Delete($p950Dir, $false) }
        if ($p950FileMade -and [IO.File]::Exists($p950File)) { [IO.File]::Delete($p950File) }
    }
    Assert ($p950LiveKept -and $p950LiveStatus -clike 'kept: a live socket is at*') "P9-50: a live socket at the path ($p950Live) is kept with a named status, not removed or thrown on: status '$p950LiveStatus', kept $p950LiveKept"
    Assert ($p950DirKept -and $p950DirStatus -clike 'kept: a directory is at*') "P9-50: a directory at the path ($p950Dir) is kept with a named status, not removed or thrown on: status '$p950DirStatus', kept $p950DirKept"
    Assert ($p950FileGone -and $p950FileStatus -ceq 'removed a stale file') "P9-50: a plain stale file at the path ($p950File) is removed: status '$p950FileStatus', gone $p950FileGone"
    # P9-50 review plant: an entry already at a side path (a file this run makes first, standing in for another
    # process's) is named by one failed assertion (taken back out of $failures once checked) and left untouched.
    $p950Taken = [IO.Path]::Combine([IO.Path]::GetTempPath(), 'bim950x' + $p948PidText)
    if (Test-TestSidePathFree $p950Taken) {
        Use-TestSideFile $p950Taken 'p950 taken side path' {
            $p950TakenMark = $failures.Count
            $p950TakenFree = Test-TestSidePathFree $p950Taken
            $p950TakenAdded = @($failures | Select-Object -Skip $p950TakenMark)
            if ($failures.Count -gt $p950TakenMark) { $failures.RemoveRange($p950TakenMark, $failures.Count - $p950TakenMark) }
            $p950TakenText = if ([IO.File]::Exists($p950Taken)) { [IO.File]::ReadAllText($p950Taken) } else { '' }
            Assert (!$p950TakenFree -and $p950TakenText -ceq 'p950 taken side path' -and $p950TakenAdded.Count -eq 1 -and [string]$p950TakenAdded[0] -clike "*already at the side path*left untouched*") "P9-50 review: an entry already at a side path ($p950Taken) is named by one failed assertion and left untouched: free $p950TakenFree, text '$p950TakenText', recorded $($p950TakenAdded.Count) '$($p950TakenAdded -join ' | ')'"
        }
    }
}
# P9-76: the bim958s-bim966s plants' notices go into one (four of them, with the other notices, filled the step's 10
# on core); each plant adds its part here and the block's end adds the notice.
$p976Plants = [Collections.Generic.List[string]]::new()
if (!$IsWindows) {
    # P9-50 review: a foreign entry already at New-TestStaleSocket's side path (here a file this run makes first, standing
    # in for another process's) is left untouched: the plant throws a named error before binding and deletes nothing.
    # P9-54: the plant is Invoke-TestForeignSidePlant, so a second plant can run it with a foreign target (bim954u).
    # TargetMade is a made flag: set only once New-TestStaleSocket returned (it moved its socket to the target), not
    # read from the target's existence, so a file another process puts at the target is never deleted.
    # P9-56: and the target is deleted through Assert-TestOwnSocketGone with the socket id New-TestStaleSocket read after
    # its bind, so a socket another process put at the target after the made flag was set is kept and named.
    # P9-58: $After is a test hook run once the target is made (TargetMade true), before that delete; bim958u uses it to
    # swap another socket in at the target, which plants the made-target delete keeping it.
    function Invoke-TestForeignSidePlant([string]$Foreign, [string]$Target, [scriptblock]$Before, [scriptblock]$After) {
        $plant = @{ Status = 'not planted: a side path was already taken'; Text = ''; TargetMade = $false; TargetThere = $false; TargetText = ''; SocketId = '' }
        $plant.Free = !([IO.File]::Exists($Foreign) -or [IO.Directory]::Exists($Foreign) -or [IO.File]::Exists($Target) -or [IO.Directory]::Exists($Target))
        if ($plant.Free) {
            try {
                Use-TestSideFile $Foreign 'p950 foreign entry' {
                    if ($Before) { & $Before }
                    try {
                        $planted = New-TestStaleSocket $Target $Foreign $plant
                        $plant.TargetMade = $true
                        $plant.Status = "returned $planted"
                    } catch { $plant.Status = "threw: $($_.Exception.Message)" }
                    $plant.Text = if ([IO.File]::Exists($Foreign)) { [IO.File]::ReadAllText($Foreign) } else { '' }
                    if ($After -and $plant.TargetMade) { & $After }
                }
            } finally { if ($plant.TargetMade) { Assert-TestOwnSocketGone $Target $plant.SocketId } }
            $plant.TargetThere = [IO.File]::Exists($Target) -or [IO.Directory]::Exists($Target)
            $plant.TargetText = if ([IO.File]::Exists($Target) -and !(Test-TestSocketEntry $Target)) { [IO.File]::ReadAllText($Target) } else { '' }
        }
        return $plant
    }
    $p950Foreign = [IO.Path]::Combine([IO.Path]::GetTempPath(), 'bim950t' + $p948PidText)
    $p950Target = [IO.Path]::Combine([IO.Path]::GetTempPath(), 'bim950u' + $p948PidText)
    $p950Plant = Invoke-TestForeignSidePlant $p950Foreign $p950Target $null
    Assert ($p950Plant.Free -and $p950Plant.Text -ceq 'p950 foreign entry' -and !$p950Plant.TargetMade -and !$p950Plant.TargetThere -and $p950Plant.Status -clike 'threw: *an entry is already at*left untouched*') "P9-50: an entry already at New-TestStaleSocket's side path ($p950Foreign) is left untouched and the plant fails with a named error: side paths free $($p950Plant.Free), status '$($p950Plant.Status)', entry text '$($p950Plant.Text)', target made $($p950Plant.TargetMade), target there $($p950Plant.TargetThere)"
    # P9-54 plant: another process's file appears at the target path after it was checked free and before
    # New-TestStaleSocket runs (here this run writes it, in the window, and deletes it afterwards). The plant throws on
    # the side path first, so it made no target: the file there is not deleted and keeps its text.
    $p954Foreign = [IO.Path]::Combine([IO.Path]::GetTempPath(), 'bim954t' + $p948PidText)
    $p954Target = [IO.Path]::Combine([IO.Path]::GetTempPath(), 'bim954u' + $p948PidText)
    $p954TargetWritten = $false
    try {
        $p954Plant = Invoke-TestForeignSidePlant $p954Foreign $p954Target { [IO.File]::WriteAllText($p954Target, 'p954 foreign target'); $script:p954TargetWritten = $true }
    } finally { if ($p954TargetWritten -and [IO.File]::Exists($p954Target) -and !(Test-TestSocketEntry $p954Target)) { [IO.File]::Delete($p954Target) } }
    Assert ($p954Plant.Free -and $p954TargetWritten -and !$p954Plant.TargetMade -and $p954Plant.TargetThere -and $p954Plant.TargetText -ceq 'p954 foreign target' -and $p954Plant.Status -clike 'threw: *an entry is already at*left untouched*') "P9-54: a file that appears at New-TestStaleSocket's target path ($p954Target) while the plant throws on its side path is not deleted (the made flag is set only when the plant returned): side paths free $($p954Plant.Free), written $p954TargetWritten, status '$($p954Plant.Status)', target made $($p954Plant.TargetMade), target there $($p954Plant.TargetThere), target text '$($p954Plant.TargetText)'"
    # P9-54 plant: Remove-TestOwnSocket deletes only the socket this run bound (the same device and inode). A listener's
    # socket file is moved away (its inode stays in use, so it cannot be reused), another socket is bound at the path in
    # its place (standing in for another process's): it is kept. P9-56: both listeners are still open when
    # Remove-TestOwnSocket runs, so this checks the inode logic before Dispose, not the state after a real Dispose (where
    # the runtime may unlink the bound path itself).
    $p954Own = [IO.Path]::Combine([IO.Path]::GetTempPath(), 'bim954i' + $p948PidText)
    $p954Moved = [IO.Path]::Combine([IO.Path]::GetTempPath(), 'bim954j' + $p948PidText)
    $p954OwnStatus = $p954OtherStatus = 'not planted: a side path was taken'
    $p954OtherKept = $p954OtherGone = $false
    $p954OwnId = $p954OtherId = ''
    $p954MovedMade = $p954OtherMade = $false
    $p954First = [Net.Sockets.Socket]::new([Net.Sockets.AddressFamily]::Unix, [Net.Sockets.SocketType]::Stream, [Net.Sockets.ProtocolType]::Unspecified)
    $p954Other = [Net.Sockets.Socket]::new([Net.Sockets.AddressFamily]::Unix, [Net.Sockets.SocketType]::Stream, [Net.Sockets.ProtocolType]::Unspecified)
    try {
        if ((Test-TestSidePathFree $p954Own) -and (Test-TestSidePathFree $p954Moved)) {
            $p954First.Bind([Net.Sockets.UnixDomainSocketEndPoint]::new($p954Own))
            $p954OwnId = Get-TestSocketId $p954Own
            [IO.File]::Move($p954Own, $p954Moved)
            $p954MovedMade = $true
            $p954Other.Bind([Net.Sockets.UnixDomainSocketEndPoint]::new($p954Own))
            $p954OtherMade = $true
            $p954OtherId = Get-TestSocketId $p954Own
            $p954OwnStatus = [string](Remove-TestOwnSocket $p954Own $p954OwnId)
            $p954OtherKept = (Get-TestSocketId $p954Own) -ceq $p954OtherId
            $p954OtherStatus = [string](Remove-TestOwnSocket $p954Own $p954OtherId)
            $p954OtherGone = !(Test-TestSocketEntry $p954Own)
        }
    } catch { $p954OwnStatus = "threw: $($_.Exception.Message)" } finally {
        $p954First.Dispose()
        $p954Other.Dispose()
        if ($p954MovedMade -and $p954OwnId -and (Get-TestSocketId $p954Moved) -ceq $p954OwnId) { [IO.File]::Delete($p954Moved) }
        if ($p954OtherMade -and $p954OtherId -and (Get-TestSocketId $p954Own) -ceq $p954OtherId) { [IO.File]::Delete($p954Own) }
    }
    Assert ($p954OwnId -and $p954OtherId -and $p954OwnId -cne $p954OtherId -and $p954OwnStatus -ceq "kept: the socket at the path is another one ($p954OtherId, not $p954OwnId)" -and $p954OtherKept -and $p954OtherStatus -ceq 'removed' -and $p954OtherGone) "P9-54: Remove-TestOwnSocket keeps a socket at the path that is not the one this run bound (another inode) and removes its own: ids '$p954OwnId' / '$p954OtherId', status for the old id '$p954OwnStatus', other kept $p954OtherKept, status for its id '$p954OtherStatus', gone $p954OtherGone"
    # P9-56 plant: Get-TestSocketId fails right after the bind (stood in for by an empty id while this run's listener
    # still holds its socket). Assert-TestOwnSocketGone must keep the socket and name the kept status by one failed
    # assertion (taken back out of $failures once checked); the socket is then removed by its real id.
    $p956Path = [IO.Path]::Combine([IO.Path]::GetTempPath(), 'bim956k' + $p948PidText)
    $p956Id = ''
    $p956Made = $p956Kept = $false
    $p956Added = @()
    $p956Threw = 'no'
    $p956Socket = [Net.Sockets.Socket]::new([Net.Sockets.AddressFamily]::Unix, [Net.Sockets.SocketType]::Stream, [Net.Sockets.ProtocolType]::Unspecified)
    try {
        if (Test-TestSidePathFree $p956Path) {
            $p956Socket.Bind([Net.Sockets.UnixDomainSocketEndPoint]::new($p956Path))
            $p956Made = $true
            $p956Id = Get-TestSocketId $p956Path
            $p956Mark = $failures.Count
            Assert-TestOwnSocketGone $p956Path ''
            $p956Added = @($failures | Select-Object -Skip $p956Mark)
            if ($failures.Count -gt $p956Mark) { $failures.RemoveRange($p956Mark, $failures.Count - $p956Mark) }
            $p956Kept = $p956Id -and (Get-TestSocketId $p956Path) -ceq $p956Id
        }
    } catch { $p956Threw = $_.Exception.Message } finally {
        $p956Socket.Dispose()
        if ($p956Made) { Assert-TestOwnSocketGone $p956Path $p956Id }
    }
    # P9-58: the recorded failure is matched with a literal, ordinal Contains (a temp path holding '[' or '*' cannot be
    # read as a wildcard), and the plant must not have thrown.
    Assert ($p956Made -and $p956Kept -and $p956Threw -ceq 'no' -and $p956Added.Count -eq 1 -and ([string]$p956Added[0]).Contains("bound at $p956Path was not removed: 'kept: no socket id was read after the bind'")) "P9-56: when no socket id was read after the bind, Assert-TestOwnSocketGone keeps the socket at $p956Path and names the kept status by one failed assertion: planted $p956Made, kept $p956Kept, threw '$p956Threw', recorded $($p956Added.Count) '$($p956Added -join ' | ')'"
    # P9-58 plant: Invoke-TestForeignSidePlant's target delete once the target is made (TargetMade true). $Before takes
    # the foreign side file away, so New-TestStaleSocket returns and moves its socket to the target; the $After test
    # hook then swaps in another socket at the target (the stale one is moved aside, its inode kept in use so it cannot
    # be reused, and a listener of this run, standing in for another process's, binds at the target and stays open
    # through the check). The inode-checked delete must keep that socket and name it by one failed assertion (taken
    # back out of $failures once checked); both sockets are then removed by their own ids.
    $p958Foreign = [IO.Path]::Combine([IO.Path]::GetTempPath(), 'bim958t' + $p948PidText)
    $p958Target = [IO.Path]::Combine([IO.Path]::GetTempPath(), 'bim958u' + $p948PidText)
    $p958Aside = [IO.Path]::Combine([IO.Path]::GetTempPath(), 'bim958v' + $p948PidText)
    $p958Swap = @{ Ran = $false; AsideMade = $false; AsideId = ''; OtherMade = $false; OtherId = '' }
    $p958Plant = @{}
    $p958Added = @()
    $p958OtherKept = $false
    $p958Threw = 'no'
    $p958Other = [Net.Sockets.Socket]::new([Net.Sockets.AddressFamily]::Unix, [Net.Sockets.SocketType]::Stream, [Net.Sockets.ProtocolType]::Unspecified)
    try {
        if (Test-TestSidePathFree $p958Aside) {
            $p958Mark = $failures.Count
            try {
                $p958Plant = Invoke-TestForeignSidePlant $p958Foreign $p958Target { [IO.File]::Delete($p958Foreign) } {
                    [IO.File]::Move($p958Target, $p958Aside)
                    $p958Swap.AsideMade = $true
                    $p958Swap.AsideId = Get-TestSocketId $p958Aside
                    $p958Other.Bind([Net.Sockets.UnixDomainSocketEndPoint]::new($p958Target))
                    $p958Swap.OtherMade = $true
                    $p958Swap.OtherId = Get-TestSocketId $p958Target
                    $p958Swap.Ran = $true
                }
            } finally {
                $p958Added = @($failures | Select-Object -Skip $p958Mark)
                if ($failures.Count -gt $p958Mark) { $failures.RemoveRange($p958Mark, $failures.Count - $p958Mark) }
            }
            $p958OtherKept = $p958Swap.OtherId -and (Get-TestSocketId $p958Target) -ceq $p958Swap.OtherId
        }
    } catch { $p958Threw = $_.Exception.Message } finally {
        $p958Other.Dispose()
        if ($p958Swap.OtherMade -and $p958Swap.OtherId -and (Get-TestSocketId $p958Target) -ceq $p958Swap.OtherId) { [IO.File]::Delete($p958Target) }
        if ($p958Swap.AsideMade -and $p958Swap.AsideId -and (Get-TestSocketId $p958Aside) -ceq $p958Swap.AsideId) { [IO.File]::Delete($p958Aside) }
    }
    $p958KeptText = "bound at $p958Target was not removed: 'kept: the socket at the path is another one ($($p958Swap.OtherId), not $($p958Plant.SocketId))'"
    Assert ($p958Threw -ceq 'no' -and $p958Plant.Free -and $p958Swap.Ran -and $p958Plant.TargetMade -and $p958Plant.Status -ceq 'returned True' -and $p958Plant.SocketId -and $p958Swap.AsideId -ceq $p958Plant.SocketId -and $p958Swap.OtherId -and $p958Swap.OtherId -cne $p958Plant.SocketId -and $p958OtherKept -and $p958Plant.TargetThere -and $p958Added.Count -eq 1 -and ([string]$p958Added[0]).Contains($p958KeptText)) "P9-58: once Invoke-TestForeignSidePlant made its target ($p958Target), a socket swapped in there is kept by the inode-checked delete and named by one failed assertion: threw '$p958Threw', side paths free $($p958Plant.Free), swapped $($p958Swap.Ran), target made $($p958Plant.TargetMade), status '$($p958Plant.Status)', ids '$($p958Plant.SocketId)' / aside '$($p958Swap.AsideId)' / other '$($p958Swap.OtherId)', other kept $p958OtherKept, target there $($p958Plant.TargetThere), recorded $($p958Added.Count) '$($p958Added -join ' | ')'"
    # P9-58 plant: New-TestStaleSocket's delete of $Side after a failed move. Its $BeforeMove test hook (run between the
    # Listen and the move) writes a file at the target path, so the move throws 'already exists'; the finally then
    # deletes $Side through the inode check (this run's own socket: no failure recorded) and the file at the target is
    # not touched. On a runtime that unlinks the bound path at Dispose the check finds no socket there, which passes
    # too; either way nothing is left at $Side. Not planted: a foreign socket swapped in at $Side before the failed move,
    # because such a runtime's by-path unlink at Dispose (before the check) would remove it first (named above).
    $p958Side = [IO.Path]::Combine([IO.Path]::GetTempPath(), 'bim958s' + $p948PidText)
    $p958Path = [IO.Path]::Combine([IO.Path]::GetTempPath(), 'bim958p' + $p948PidText)
    $p958Out = @{ SocketId = ''; SideStatus = 'not planted: the side delete status was not recorded' }
    $p958MoveStatus = 'not planted: a side path was taken'
    $p958HookRan = $p958PathWritten = $false
    $p958SideThere = $true
    $p958PathText = ''
    $p958MoveAdded = @()
    $p958Exists = $false
    try {
        if ((Test-TestSidePathFree $p958Side) -and (Test-TestSidePathFree $p958Path)) {
            $p958MoveMark = $failures.Count
            try {
                $p958MoveReturned = New-TestStaleSocket $p958Path $p958Side $p958Out {
                    $script:p958HookRan = $true
                    Write-TestNewFile $p958Path 'p958 entry at the target'
                    $script:p958PathWritten = $true
                }
                $p958MoveStatus = "returned $p958MoveReturned"
            } catch {
                $p958MoveStatus = "threw: $($_.Exception.Message)"
                $p958Exists = Test-TestExistsError $_
            } finally {
                $p958MoveAdded = @($failures | Select-Object -Skip $p958MoveMark)
                if ($failures.Count -gt $p958MoveMark) { $failures.RemoveRange($p958MoveMark, $failures.Count - $p958MoveMark) }
            }
            $p958SideThere = [IO.File]::Exists($p958Side) -or [IO.Directory]::Exists($p958Side)
            $p958PathText = if ([IO.File]::Exists($p958Path) -and !(Test-TestSocketEntry $p958Path)) { [IO.File]::ReadAllText($p958Path) } else { '' }
        }
    } finally {
        if ($p958PathWritten -and [IO.File]::Exists($p958Path) -and !(Test-TestSocketEntry $p958Path)) { [IO.File]::Delete($p958Path) }
        if ($p958Out.SocketId -and (Get-TestSocketId $p958Path) -ceq $p958Out.SocketId) { [IO.File]::Delete($p958Path) }
        if ($p958Out.SocketId -and (Get-TestSocketId $p958Side) -ceq $p958Out.SocketId) { [IO.File]::Delete($p958Side) }
    }
    # P9-66: the move's 'already exists' error is matched by Test-TestExistsError (type and HResult), not the message.
    $p958Ok = $p958HookRan -and $p958PathWritten -and $p958MoveStatus -clike 'threw: *' -and $p958Exists -and
        $p958MoveStatus -cnotlike '*left untouched*' -and $p958Out.SocketId -and !$p958SideThere -and
        $p958PathText -ceq 'p958 entry at the target' -and $p958MoveAdded.Count -eq 0
    Assert $p958Ok ("P9-58: when New-TestStaleSocket's move fails (an entry appeared at $p958Path), it deletes its" +
        " own socket at $p958Side through the inode check, records no failure and leaves the entry at the target:" +
        " hook ran $p958HookRan, written $p958PathWritten, status '$p958MoveStatus', exists error $p958Exists," +
        " socket id '$($p958Out.SocketId)', side there $p958SideThere, target text '$p958PathText', recorded" +
        " $($p958MoveAdded.Count) '$($p958MoveAdded -join ' | ')'")
    # P9-60: which branch the $Side delete took. 'removed' means the inode-checked delete line ran (this run's own
    # socket was still at $Side); 'kept: no socket is at the path' means the runtime had already unlinked the bound
    # path at Dispose, so the delete line did not run. Either passes; the notice puts the branch in the CI annotations.
    # P9-62: the status is seeded 'not planted: ...', so the notice says 'not planted' when no status was recorded.
    $p958SideStatus = [string]$p958Out.SideStatus
    $p958Notice = "New-TestStaleSocket's side delete after the failed move returned '$p958SideStatus'"
    $p976Plants.Add("bim958s side delete (P9-60): $p958Notice")
    $p958SideOk = $p958SideStatus -ceq 'removed' -or $p958SideStatus -ceq 'kept: no socket is at the path'
    Assert $p958SideOk ("P9-60: New-TestStaleSocket records which status the delete of its own socket at" +
        " $p958Side returned after the failed move ('removed' or 'kept: no socket is at the path'): '$p958SideStatus'")
    # P9-62 plant: the 'removed' branch of New-TestStaleSocket's $Side delete after a failed move (the
    # [IO.File]::Delete line in Remove-TestOwnSocket). Linux core job 160319717812 showed bim958s taking 'kept: no
    # socket is at the path' (.NET 8 unlinks the bound path at Dispose). Here the $BeforeMove hook also hard-links the
    # socket at $Side to a keep path (same device and inode) before it makes the move fail, and the $AfterDispose hook
    # (run after Dispose, before the inode-checked delete) renames the link back to $Side when the runtime unlinked
    # $Side, or deletes the link when the runtime left $Side there. Either way the check finds this run's own socket at
    # $Side and deletes it: status 'removed', nothing left at $Side or the keep path, the entry at the target kept.
    # P9-64: when an entry other than this run's socket is at $Side after Dispose, the hook still deletes its own link
    # but labels it 'link deleted: a foreign entry is at the side path' (the inode-checked delete then keeps that
    # entry and the assertion below fails naming it). The target write is Write-TestNewFile (CreateNew; an entry that
    # appeared there first is planted with bim964s).
    # P9-66: the hook is Move-TestLinkBack; its foreign-entry label is planted with bim966s.
    $p962Side = [IO.Path]::Combine([IO.Path]::GetTempPath(), 'bim962s' + $p948PidText)
    $p962Path = [IO.Path]::Combine([IO.Path]::GetTempPath(), 'bim962p' + $p948PidText)
    $p962Keep = [IO.Path]::Combine([IO.Path]::GetTempPath(), 'bim962k' + $p948PidText)
    $p962Out = @{ SocketId = ''; SideStatus = 'not planted: a side path was taken' }
    $p962MoveStatus = 'not planted: a side path was taken'
    $p962Linked = $p962PathWritten = $false
    $p962Back = 'not run'
    $p962SideThere = $p962KeepThere = $true
    $p962PathText = ''
    $p962MoveAdded = @()
    $p962Exists = $false
    $p962Before = {
        & /bin/sh -c 'ln "$1" "$2"' sh $p962Side $p962Keep
        $script:p962Linked = $LASTEXITCODE -eq 0
        Write-TestNewFile $p962Path 'p962 entry at the target'
        $script:p962PathWritten = $true
    }
    $p962After = { $script:p962Back = Move-TestLinkBack $p962Keep $p962Side $p962Out.SocketId $script:p962Linked }
    try {
        $p962Free = (Test-TestSidePathFree $p962Side) -and (Test-TestSidePathFree $p962Path)
        if ($p962Free -and (Test-TestSidePathFree $p962Keep)) {
            $p962MoveMark = $failures.Count
            try {
                $p962Returned = New-TestStaleSocket $p962Path $p962Side $p962Out $p962Before -AfterDispose $p962After
                $p962MoveStatus = "returned $p962Returned"
            } catch {
                $p962MoveStatus = "threw: $($_.Exception.Message)"
                $p962Exists = Test-TestExistsError $_
            } finally {
                $p962MoveAdded = @($failures | Select-Object -Skip $p962MoveMark)
                if ($failures.Count -gt $p962MoveMark) {
                    $failures.RemoveRange($p962MoveMark, $failures.Count - $p962MoveMark)
                }
            }
            $p962SideThere = [IO.File]::Exists($p962Side) -or [IO.Directory]::Exists($p962Side)
            $p962KeepThere = [IO.File]::Exists($p962Keep) -or [IO.Directory]::Exists($p962Keep)
            if ([IO.File]::Exists($p962Path) -and !(Test-TestSocketEntry $p962Path)) {
                $p962PathText = [IO.File]::ReadAllText($p962Path)
            }
        }
    } finally {
        if ($p962PathWritten -and [IO.File]::Exists($p962Path) -and !(Test-TestSocketEntry $p962Path)) {
            [IO.File]::Delete($p962Path)
        }
        foreach ($p962Left in $p962Path, $p962Side, $p962Keep) {
            if ($p962Out.SocketId -and (Get-TestSocketId $p962Left) -ceq $p962Out.SocketId) {
                [IO.File]::Delete($p962Left)
            }
        }
    }
    $p962Notice = "New-TestStaleSocket's side delete after the failed move returned '$($p962Out.SideStatus)'" +
        " (hard link: $p962Linked, after Dispose: $p962Back)"
    $p976Plants.Add("bim962s side delete (P9-62): $p962Notice")
    $p962Ok = $p962Linked -and $p962PathWritten -and $p962MoveStatus -clike 'threw: *' -and $p962Exists -and
        $p962Out.SocketId -and $p962Out.SideStatus -ceq 'removed' -and !$p962SideThere -and !$p962KeepThere -and
        $p962PathText -ceq 'p962 entry at the target' -and $p962MoveAdded.Count -eq 0
    Assert $p962Ok ("P9-62: New-TestStaleSocket's inode-checked delete of its own socket at $p962Side after a failed" +
        " move takes the 'removed' branch when this run's socket is still there: linked $p962Linked, written" +
        " $p962PathWritten, status '$p962MoveStatus', exists error $p962Exists, socket id '$($p962Out.SocketId)'," +
        " side status '$($p962Out.SideStatus)', after Dispose '$p962Back', side there $p962SideThere, keep there" +
        " $p962KeepThere, target text '$p962PathText', recorded $($p962MoveAdded.Count)" +
        " '$($p962MoveAdded -join ' | ')'")
    # P9-64 plant: an entry appears at the target after the free check and before the bim958s/bim962s target write.
    # The $BeforeMove hook here writes another process's file at the target first, then runs the same write
    # (Write-TestNewFile) and written-flag line those hooks run. The write must throw 'already exists' without touching
    # that file, the flag stays false, so the finally (the same flag check) leaves it, and the socket at $Side is still
    # deleted through the inode check. The foreign file is this plant's own and is deleted once checked.
    # P9-66: the foreign write is Write-TestNewFile too, its flag set only after it returns (bim964s race below).
    # The plant's own cleanup is $p964Clean (its foreign file only when $p964Foreign is set, then any path
    # still holding this run's socket id); the bim964s race plant below runs the same hook and cleanup.
    $p964Side = [IO.Path]::Combine([IO.Path]::GetTempPath(), 'bim964s' + $p948PidText)
    $p964Path = [IO.Path]::Combine([IO.Path]::GetTempPath(), 'bim964p' + $p948PidText)
    $p964Out = @{ SocketId = ''; SideStatus = 'not planted: a side path was taken' }
    $p964MoveStatus = 'not planted: a side path was taken'
    $p964Foreign = $p964PathWritten = $p964Exists = $false
    $p964Kind = 'none'
    $p964SideThere = $true
    $p964PathText = ''
    $p964MoveAdded = @()
    $p964Before = {
        Write-TestNewFile $p964Path 'p964 foreign entry'
        $script:p964Foreign = $true
        Write-TestNewFile $p964Path 'p964 entry at the target'
        $script:p964PathWritten = $true
    }
    $p964Clean = {
        if ($p964Foreign -and [IO.File]::Exists($p964Path) -and !(Test-TestSocketEntry $p964Path)) {
            [IO.File]::Delete($p964Path)
        }
        foreach ($p964Left in $p964Path, $p964Side) {
            if ($p964Out.SocketId -and (Get-TestSocketId $p964Left) -ceq $p964Out.SocketId) {
                [IO.File]::Delete($p964Left)
            }
        }
    }
    try {
        if ((Test-TestSidePathFree $p964Side) -and (Test-TestSidePathFree $p964Path)) {
            $p964MoveMark = $failures.Count
            try {
                $p964Returned = New-TestStaleSocket $p964Path $p964Side $p964Out $p964Before
                $p964MoveStatus = "returned $p964Returned"
            } catch {
                $p964MoveStatus = "threw: $($_.Exception.Message)"
                $p964Exists = Test-TestExistsError $_
                $p964Kind = Get-TestErrorKind $_
            } finally {
                $p964MoveAdded = @($failures | Select-Object -Skip $p964MoveMark)
                if ($failures.Count -gt $p964MoveMark) {
                    $failures.RemoveRange($p964MoveMark, $failures.Count - $p964MoveMark)
                }
                if ($p964PathWritten -and [IO.File]::Exists($p964Path) -and !(Test-TestSocketEntry $p964Path)) {
                    [IO.File]::Delete($p964Path)
                }
            }
            $p964SideThere = [IO.File]::Exists($p964Side) -or [IO.Directory]::Exists($p964Side)
            if ([IO.File]::Exists($p964Path) -and !(Test-TestSocketEntry $p964Path)) {
                $p964PathText = [IO.File]::ReadAllText($p964Path)
            }
        }
    } finally { & $p964Clean }
    $p964Ok = $p964Foreign -and !$p964PathWritten -and $p964MoveStatus -clike 'threw: *' -and $p964Exists -and
        $p964Out.SocketId -and !$p964SideThere -and $p964PathText -ceq 'p964 foreign entry' -and
        $p964MoveAdded.Count -eq 0
    Assert $p964Ok ("P9-64: a target write that finds an entry already at $p964Path throws without overwriting it," +
        " and the written-flag finally leaves it: foreign $p964Foreign, written $p964PathWritten, status" +
        " '$p964MoveStatus', exists error $p964Exists ($p964Kind), socket id '$($p964Out.SocketId)', side there" +
        " $p964SideThere, target text '$p964PathText', recorded $($p964MoveAdded.Count)" +
        " '$($p964MoveAdded -join ' | ')'")
    # P9-66 plant (bim964s race): an entry appears at the target after the free check and before bim964s's own
    # foreign write. That write is Write-TestNewFile (CreateNew) too, so the hook throws before writing anything,
    # $p964Foreign stays false and $p964Clean leaves the entry. The entry is this plant's own, deleted once checked.
    $p964RaceStatus = 'not planted: the target path was taken'
    $p964RaceMade = $p964RaceExists = $false
    $p964RaceText = ''
    $p964RaceKind = 'none'
    if (Test-TestSidePathFree $p964Path) {
        $p964Foreign = $p964PathWritten = $false
        try {
            Write-TestNewFile $p964Path 'p964 entry already at the target'
            $p964RaceMade = $true
            try {
                & $p964Before
                $p964RaceStatus = 'returned'
            } catch {
                $p964RaceStatus = "threw: $($_.Exception.Message)"
                $p964RaceExists = Test-TestExistsError $_
                $p964RaceKind = Get-TestErrorKind $_
            } finally { & $p964Clean }
            if ([IO.File]::Exists($p964Path) -and !(Test-TestSocketEntry $p964Path)) {
                $p964RaceText = [IO.File]::ReadAllText($p964Path)
            }
        } finally {
            if ($p964RaceMade -and [IO.File]::Exists($p964Path) -and !(Test-TestSocketEntry $p964Path)) {
                [IO.File]::Delete($p964Path)
            }
        }
    }
    $p964RaceOk = $p964RaceMade -and $p964RaceStatus -clike 'threw: *' -and $p964RaceExists -and !$p964Foreign -and
        !$p964PathWritten -and $p964RaceText -ceq 'p964 entry already at the target'
    Assert $p964RaceOk ("P9-66: bim964s's foreign write finds an entry already at $p964Path and throws without" +
        " overwriting it, and the plant's cleanup leaves it: planted $p964RaceMade, status '$p964RaceStatus', exists" +
        " error $p964RaceExists, foreign $p964Foreign, written $p964PathWritten, entry text '$p964RaceText'")
    # P9-66: puts in the CI annotations that bim964s ran on this runner and how the 'exists' error was matched.
    # P9-68: a throw is shown by type and HResult only; the full messages stay in the assert texts.
    $p964MoveShown = if ($p964MoveStatus -clike 'threw: *') { 'threw' } else { $p964MoveStatus }
    $p964RaceShown = if ($p964RaceStatus -clike 'threw: *') { 'threw' } else { $p964RaceStatus }
    $p964Notice = "the target write $p964MoveShown (exists error: $p964Exists, $p964Kind); target text" +
        " '$p964PathText'; race: $p964RaceShown (exists error: $p964RaceExists, $p964RaceKind), entry text" +
        " '$p964RaceText'"
    $p964Title = 'P9-76 side plants bim958s-bim966s (bim964s target write in the P9-68 format by type and HResult)'
    $p976Plants.Add("bim964s target write (P9-66): $p964Notice")
    # P9-68: the notice names the error by type and HResult, not by its message (which carries the temp path).
    # P9-70: nor the temp directory or the side path's name; the title names the P9-68 format.
    $p964Temp = [IO.Path]::GetTempPath()
    $p964NoPath = !$p964Notice.Contains('bim964p') -and !$p964Notice.Contains('bim964s') -and
        !$p964Notice.Contains($p964Temp)
    Assert $p964NoPath "P9-68: the bim964s notice names no temp path ('$p964Temp', bim964p, bim964s): '$p964Notice'"
    Assert ($p964Title -clike '*P9-68*type and HResult*') "P9-70: the bim964s notice title names the P9-68 format: '$p964Title'"
    # P9-66 plant (bim966s): the foreign-entry label of Move-TestLinkBack, the bim962s $AfterDispose step. Same
    # hard link and failed move as bim962s, but the $AfterDispose hook first writes a foreign file at $Side (only when
    # the runtime unlinked $Side at Dispose, as Linux core does; elsewhere it stays named 'not planted'). The link
    # back must label it 'link deleted: a foreign entry is at the side path' and delete only its own link; the
    # inode-checked delete then finds no socket at $Side ('kept: no socket is at the path') and keeps the file.
    $p966Side = [IO.Path]::Combine([IO.Path]::GetTempPath(), 'bim966s' + $p948PidText)
    $p966Path = [IO.Path]::Combine([IO.Path]::GetTempPath(), 'bim966p' + $p948PidText)
    $p966Keep = [IO.Path]::Combine([IO.Path]::GetTempPath(), 'bim966k' + $p948PidText)
    $p966Out = @{ SocketId = ''; SideStatus = 'not planted: a side path was taken' }
    $p966MoveStatus = 'not planted: a side path was taken'
    $p966Linked = $p966PathWritten = $p966SideMade = $p966Exists = $false
    $p966Back = $p966Planted = 'not run'
    $p966KeepThere = $true
    $p966SideText = $p966PathText = ''
    $p966MoveAdded = @()
    $p966Before = {
        & /bin/sh -c 'ln "$1" "$2"' sh $p966Side $p966Keep
        $script:p966Linked = $LASTEXITCODE -eq 0
        Write-TestNewFile $p966Path 'p966 entry at the target'
        $script:p966PathWritten = $true
    }
    $p966After = {
        if ([IO.File]::Exists($p966Side) -or [IO.Directory]::Exists($p966Side) -or (Test-TestSocketEntry $p966Side)) {
            $script:p966Planted = 'not planted: the runtime left the side path at Dispose'
        } else {
            Write-TestNewFile $p966Side 'p966 foreign entry at the side path'
            $script:p966SideMade = $true
            $script:p966Planted = 'planted'
        }
        $script:p966Back = Move-TestLinkBack $p966Keep $p966Side $p966Out.SocketId $script:p966Linked
    }
    # P9-68: the plant's own cleanup, also run by the bim968s plant below.
    $p966Clean = {
        if ($p966PathWritten -and [IO.File]::Exists($p966Path) -and !(Test-TestSocketEntry $p966Path)) {
            [IO.File]::Delete($p966Path)
        }
        # P9-68: the side file goes only while its text is still the plant's own (another file put there is kept).
        # P9-70: the own-text check reads the file, then deletes it in a second step: a file another process puts
        # at $p966Side between that read and the Delete is deleted (no atomic compare-and-delete exists here). The
        # bim968s own-text check below has the same window.
        $p966SideOwn = $p966SideMade -and [IO.File]::Exists($p966Side) -and !(Test-TestSocketEntry $p966Side) -and
            [IO.File]::ReadAllText($p966Side) -ceq 'p966 foreign entry at the side path'
        if ($p966SideOwn) { [IO.File]::Delete($p966Side) }
        foreach ($p966Left in $p966Path, $p966Side, $p966Keep) {
            if ($p966Out.SocketId -and (Get-TestSocketId $p966Left) -ceq $p966Out.SocketId) {
                [IO.File]::Delete($p966Left)
            }
        }
    }
    try {
        $p966Free = (Test-TestSidePathFree $p966Side) -and (Test-TestSidePathFree $p966Path)
        if ($p966Free -and (Test-TestSidePathFree $p966Keep)) {
            $p966MoveMark = $failures.Count
            try {
                $p966Returned = New-TestStaleSocket $p966Path $p966Side $p966Out $p966Before -AfterDispose $p966After
                $p966MoveStatus = "returned $p966Returned"
            } catch {
                $p966MoveStatus = "threw: $($_.Exception.Message)"
                $p966Exists = Test-TestExistsError $_
            } finally {
                $p966MoveAdded = @($failures | Select-Object -Skip $p966MoveMark)
                if ($failures.Count -gt $p966MoveMark) {
                    $failures.RemoveRange($p966MoveMark, $failures.Count - $p966MoveMark)
                }
            }
            $p966KeepThere = [IO.File]::Exists($p966Keep) -or [IO.Directory]::Exists($p966Keep)
            if ([IO.File]::Exists($p966Side) -and !(Test-TestSocketEntry $p966Side)) {
                $p966SideText = [IO.File]::ReadAllText($p966Side)
            }
            if ([IO.File]::Exists($p966Path) -and !(Test-TestSocketEntry $p966Path)) {
                $p966PathText = [IO.File]::ReadAllText($p966Path)
            }
        }
    } finally { & $p966Clean }
    $p966Notice = "side path after Dispose: $p966Planted; link back: $p966Back; side delete returned" +
        " '$($p966Out.SideStatus)'"
    $p976Plants.Add("bim966s foreign label (P9-66): $p966Notice")
    $p966Common = $p966Linked -and $p966PathWritten -and $p966MoveStatus -clike 'threw: *' -and $p966Exists -and
        $p966Out.SocketId -and !$p966KeepThere -and $p966PathText -ceq 'p966 entry at the target' -and
        $p966MoveAdded.Count -eq 0
    $p966Labelled = $p966Planted -ceq 'planted' -and
        $p966Back -ceq 'link deleted: a foreign entry is at the side path' -and
        $p966Out.SideStatus -ceq 'kept: no socket is at the path' -and
        $p966SideText -ceq 'p966 foreign entry at the side path'
    $p966Unplanted = !$IsLinux -and $p966Planted -clike 'not planted: *'
    Assert ($p966Common -and ($p966Labelled -or $p966Unplanted)) ("P9-66: with a foreign file at $p966Side after" +
        " Dispose, Move-TestLinkBack labels it 'link deleted: a foreign entry is at the side path', deletes only its" +
        " own link and the file is kept: linked $p966Linked, written $p966PathWritten, status '$p966MoveStatus'," +
        " exists error $p966Exists, socket id '$($p966Out.SocketId)', side path $p966Planted, after Dispose" +
        " '$p966Back', side status '$($p966Out.SideStatus)', side text '$p966SideText', keep there $p966KeepThere," +
        " target text '$p966PathText', recorded $($p966MoveAdded.Count) '$($p966MoveAdded -join ' | ')'")
    # P9-70: bim968s must stay after bim966s inside this same non-Windows block: it runs $p966Clean with the
    # bim966s variables ($p966Side, $p966Out) still set, and the same block skip keeps both off Windows together.
    # P9-68 plant (bim968s): after bim966s wrote its foreign file at $p966Side, another process replaces it with its
    # own file before the finally. $p966Clean must keep that file (its text is not the plant's own) and its text.
    # The replacement is this plant's own, deleted once checked.
    $p968Status = 'not planted: the side path was taken'
    $p968Made = $false
    $p968Text = ''
    if (Test-TestSidePathFree $p966Side) {
        $p968Saved = $p966SideMade, $p966PathWritten
        try {
            Write-TestNewFile $p966Side 'p968 replacement at the side path'
            $p968Made = $true
            $p966SideMade = $true
            $p966PathWritten = $false
            & $p966Clean
            $p968Status = 'cleaned'
            if ([IO.File]::Exists($p966Side) -and !(Test-TestSocketEntry $p966Side)) {
                $p968Text = [IO.File]::ReadAllText($p966Side)
            }
        } finally {
            $p966SideMade, $p966PathWritten = $p968Saved
            # P9-70: read then delete, the same two-step window as $p966Clean's own-text check.
            $p968Own = $p968Made -and [IO.File]::Exists($p966Side) -and !(Test-TestSocketEntry $p966Side) -and
                [IO.File]::ReadAllText($p966Side) -ceq 'p968 replacement at the side path'
            if ($p968Own) { [IO.File]::Delete($p966Side) }
        }
    }
    Assert ($p968Made -and $p968Text -ceq 'p968 replacement at the side path') ("P9-68: the bim966s cleanup keeps" +
        " a file another process put at $p966Side in place of the plant's own: made $p968Made, status" +
        " '$p968Status', side text '$p968Text'")
    # P9-76: the merged notice of the four plants, in their order, named by the bim964s P9-68 title.
    $p964NoticeLine = "::notice title=$p964Title::$($p976Plants -join ' | ')"
    Add-TestNotice $p964NoticeLine
    # P9-72: the title is read back from the ::notice line actually written, not from the literal.
    $p964ShownTitle = if ("$p964NoticeLine" -cmatch '^::notice title=(?<t>[^:]*)::') { $Matches.t } else { '' }
    Assert ($p964ShownTitle -clike '*P9-68*type and HResult*') ("P9-72: the emitted bim964s ::notice line's" +
        " title names the P9-68 format: '$p964ShownTitle' from '$p964NoticeLine'")
    $p976Order = @($p976Plants | ForEach-Object { ($_ -split ' ')[0] }) -join ','
    Assert ($p976Order -ceq 'bim958s,bim962s,bim964s,bim966s' -and @($testNotices | Where-Object { $_ -clike '::notice title=P9-6*' }).Count -eq 0) ("P9-76: the" +
        " bim958s-bim966s notices are one, in plant order: '$p976Order'; $($testNotices -join ' | ')")
}
if (!$IsWindows) {
    # P9-52 plant: another process's file appears at a side path after it was checked free and before Use-TestSideFile
    # writes there (here this run writes it first, so it is this run's to delete afterwards). Use-TestSideFile must not
    # overwrite or delete it: it fails with a named error and leaves the file and its text as they were.
    $p952Race = [IO.Path]::Combine([IO.Path]::GetTempPath(), 'bim952r' + $p948PidText)
    $p952RaceMade = $false
    $p952RaceStatus = 'not planted: the side path was taken'
    $p952RaceRan = $false
    $p952RaceText = ''
    $p952RaceExists = $false
    if (Test-TestSidePathFree $p952Race) {
        try {
            [IO.File]::WriteAllText($p952Race, 'p952 foreign entry')
            $p952RaceMade = $true
            try {
                Use-TestSideFile $p952Race 'p952 this run' { $script:p952RaceRan = $true }
                $p952RaceStatus = 'returned'
            } catch {
                $p952RaceStatus = "threw: $($_.Exception.Message)"
                $p952RaceExists = Test-TestExistsError $_
            }
            $p952RaceText = if ([IO.File]::Exists($p952Race)) { [IO.File]::ReadAllText($p952Race) } else { '' }
        } finally { if ($p952RaceMade -and [IO.File]::Exists($p952Race)) { [IO.File]::Delete($p952Race) } }
    }
    # P9-66: the 'already exists' error is matched by Test-TestExistsError (type and HResult), not the message.
    $p952RaceOk = $p952RaceMade -and $p952RaceText -ceq 'p952 foreign entry' -and !$p952RaceRan -and
        $p952RaceStatus -clike 'threw: *' -and $p952RaceExists
    Assert $p952RaceOk ("P9-52: a file that appears at a side path before Use-TestSideFile writes there is neither" +
        " overwritten nor deleted, and the plant fails with a named error: planted $p952RaceMade, status" +
        " '$p952RaceStatus', exists error $p952RaceExists, body ran $p952RaceRan, entry text '$p952RaceText'")
}
if ($IsLinux) {
    # P9-52 plant: a socket whose listen queue is full answers Clear-TestStaleSocket's non-blocking connect with 'would
    # block' (Linux: a Unix stream socket accepts at most its backlog plus one pending connection), so it is kept as a
    # socket that could not be probed, not removed. The queue is filled by non-blocking clients until one would block.
    # P9-54: Linux only. macOS answers a connect to a full queue with ECONNREFUSED, so there the plant would never see
    # 'would block' and Clear-TestStaleSocket would take a live but busy socket for a stale one and remove it; that
    # macOS gap is named, untested (no CI job runs this file on macOS).
    $p952Busy = [IO.Path]::Combine([IO.Path]::GetTempPath(), 'bim952w' + $p948PidText)
    $p952BusyMade = $false
    $p952BusyId = ''
    $p952BusyStatus = 'not planted: the side path was taken'
    $p952BusyFull = $false
    $p952BusyKept = $false
    $p952Clients = [Collections.Generic.List[Net.Sockets.Socket]]::new()
    $p952Listener = [Net.Sockets.Socket]::new([Net.Sockets.AddressFamily]::Unix, [Net.Sockets.SocketType]::Stream, [Net.Sockets.ProtocolType]::Unspecified)
    try {
        if (Test-TestSidePathFree $p952Busy) {
            $p952Listener.Bind([Net.Sockets.UnixDomainSocketEndPoint]::new($p952Busy))
            $p952BusyMade = $true
            $p952BusyId = Get-TestSocketId $p952Busy
            $p952Listener.Listen(1)
            for ($p952Try = 0; $p952Try -lt 16 -and !$p952BusyFull; $p952Try++) {
                $p952Client = [Net.Sockets.Socket]::new([Net.Sockets.AddressFamily]::Unix, [Net.Sockets.SocketType]::Stream, [Net.Sockets.ProtocolType]::Unspecified)
                $p952Clients.Add($p952Client)
                $p952Client.Blocking = $false
                try { $p952Client.Connect([Net.Sockets.UnixDomainSocketEndPoint]::new($p952Busy)) } catch {
                    $p952Error = $_.Exception
                    while ($p952Error -and $p952Error -isnot [Net.Sockets.SocketException]) { $p952Error = $p952Error.InnerException }
                    $p952BusyFull = $p952Error -and $p952Error.SocketErrorCode -eq [Net.Sockets.SocketError]::WouldBlock
                    if (!$p952BusyFull) { throw }
                }
            }
            if ($p952BusyFull) {
                $p952BusyStatus = [string](Clear-TestStaleSocket $p952Busy)
                $p952BusyKept = Test-TestSocketEntry $p952Busy
            } else { $p952BusyStatus = 'not planted: 16 clients connected without filling the queue' }
        }
    } catch { $p952BusyStatus = "threw: $($_.Exception.Message)" } finally {
        foreach ($p952Client in $p952Clients) { $p952Client.Dispose() }
        $p952Listener.Dispose()
        if ($p952BusyMade) { Assert-TestOwnSocketGone $p952Busy $p952BusyId }
    }
    Assert ($p952BusyFull -and $p952BusyKept -and $p952BusyStatus -clike "kept: the socket at $p952Busy could not be probed: *") "P9-52: a socket whose listen queue is full (the probe would block) is kept with the 'could not be probed' status, not removed: queue full $p952BusyFull, status '$p952BusyStatus', kept $p952BusyKept"
}
$p944Anchor = 'if ($knownRailingFaults.Count -eq 0) { throw ''-RailingFaults: no railing fault found in fake-revit-command-executor.ps1'' }'
# P9-50 review: a third case (Unix) plants a live listener at the pipe's own socket path (this process id's path): the
# path is kept and named by a failed assertion (taken back out of $failures once checked) and the pipe is not started.
$p950Cases = @(@{ Name = 'P9-42'; Extra = $false; Live = $false }, @{ Name = 'P9-44'; Extra = $true; Live = $false })
if (!$IsWindows) { $p950Cases += @{ Name = 'P9-50 live'; Extra = $false; Live = $true } }
$p950LiveStarted = $null
$p950LiveStill = $false
$p950LiveMark = -1
# P9-74: the set-scrape socket paths of all cases go into one list (P9-76 review: carried by the P9-38 notice).
$p950Lengths = [Collections.Generic.List[string]]::new()
foreach ($p942Case in $p950Cases) {
    $p950Holder = $null
    $p942Dir = [IO.Path]::Combine([IO.Path]::GetTempPath(), 'bim-p942-pipe-' + [guid]::NewGuid())
    $p942Ready = [IO.Path]::Combine($p942Dir, 'ready.txt')
    $p942Server = $null
    try {
        $null = New-Item -ItemType Directory -Force -Path $p942Dir
        $p942Executor = [IO.File]::ReadAllText("$PSScriptRoot/fake-revit-command-executor.ps1")
        $p942Planted = $p942Executor.Replace("Faults.ContainsKey('RailingPathOff')", 'Faults.ContainsKey("RailingPathOff")')
        [IO.File]::WriteAllText([IO.Path]::Combine($p942Dir, 'fake-revit-command-executor.ps1'), $p942Planted)
        $p942Pipe = [IO.File]::ReadAllText("$PSScriptRoot/fake-revit-command-pipe.ps1")
        $p942PipePlanted = if ($p942Case.Extra) { $p942Pipe.Replace($p944Anchor, $p944Anchor + '; $null = $knownRailingFaults.Add(''RailingPlantedExtra'')') } else { $p942Pipe }
        [IO.File]::WriteAllText([IO.Path]::Combine($p942Dir, 'fake-revit-command-pipe.ps1'), $p942PipePlanted)
        $p942PipeName = 'p' + $p948PidText
        $p942SocketMax = if ($IsMacOS) { 103 } else { 107 }
        $p942Socket = if ($IsWindows) { '' } else { [IO.Path]::Combine([IO.Path]::GetTempPath(), 'CoreFxPipe_' + $p942PipeName) }
        $p948Planted = $true
        $p950Clear = $p950Plant = 'Windows: pipes are not files'
        $p950Real = $true
        if (!$IsWindows) {
            # P9-50: whatever is at the path first (from an earlier run) is cleared or named; then the plant leaves a real
            # stale socket there (P9-48 wrote a plain file, which a socket left at the path would have made throw
            # ENXIO), and it must be removed before the pipe starts.
            $p950Clear = [string](Clear-TestStaleSocket $p942Socket)
            $p950Real = $false
            if ($p950Clear -cnotlike 'kept:*' -and $p942Case.Live) {
                $p950LiveMark = $failures.Count
                try {
                    $p950Holder = [Net.Sockets.Socket]::new([Net.Sockets.AddressFamily]::Unix, [Net.Sockets.SocketType]::Stream, [Net.Sockets.ProtocolType]::Unspecified)
                    $p950Holder.Bind([Net.Sockets.UnixDomainSocketEndPoint]::new($p942Socket))
                    $p950Holder.Listen(4)
                    $p950Real = Test-TestSocketEntry $p942Socket
                    $p950Plant = [string](Clear-TestStaleSocket $p942Socket)
                    $p950LiveStill = Test-TestSocketEntry $p942Socket
                } catch { $p950Plant = "live plant threw: $($_.Exception.Message)" }
            } elseif ($p950Clear -cnotlike 'kept:*') {
                try { $p950Real = New-TestStaleSocket $p942Socket ([IO.Path]::Combine([IO.Path]::GetTempPath(), 'bim950s' + $p948PidText)) } catch { $p950Real = $false; $p950Plant = "plant threw: $($_.Exception.Message)" }
                $p948Planted = $p950Real
                if ($p950Real) { $p950Plant = [string](Clear-TestStaleSocket $p942Socket) }
            } else { $p950Plant = 'not planted: the path was kept' }
        }
        $p948Free = $IsWindows -or !([IO.File]::Exists($p942Socket) -or [IO.Directory]::Exists($p942Socket))
        $p950Removed = $IsWindows -or ($p950Clear -cnotlike 'kept:*' -and $p950Plant -ceq 'removed a stale socket')
        Assert ($p942PipeName -ceq ('p' + $p948PidText) -and $p948Planted -and $p950Real -and $p950Removed -and $p948Free) "$($p942Case.Name): P9-48/P9-50: the set-scrape plant's pipe name '$p942PipeName' carries this process id ($PID, base 36 '$p948PidText') and a stale entry planted at its socket path ($p942Socket) is removed before the pipe starts (P9-50: a real stale Unix socket, and an entry there first is cleared or named): planted $p948Planted, real socket $p950Real, first '$p950Clear', plant '$p950Plant', free $p948Free"
        # P9-50: the socket path's length in this run (CI's temp folder sets it), printed as well as checked below.
        $p950Length = "P9-50: $($p942Case.Name) set-scrape socket path $($p942Socket.Length) of at most $p942SocketMax characters ($p942Socket)"
        if ($IsWindows) { $p950Length = "P9-50: $($p942Case.Name) set-scrape pipe '$p942PipeName' (Windows: no socket path)" }
        $p950Lengths.Add($p950Length)
        # P9-50 review: when the path is not free the pipe is not started (the assertion above names why).
        if (!$p948Free) { continue }
        $p942Start = [Diagnostics.ProcessStartInfo]::new($p940Pwsh)
        foreach ($argument in @('-NoProfile', '-File', [IO.Path]::Combine($p942Dir, 'fake-revit-command-pipe.ps1'), '-PipeName', $p942PipeName, '-DocumentUid', $documentUid, '-ReadyFile', $p942Ready, '-LogFile', [IO.Path]::Combine($p942Dir, 'log.txt'), '-MaxRequests', '1', '-TimeoutSeconds', '5', '-RailingFaults', 'RailingPositionUnread')) { $p942Start.ArgumentList.Add($argument) }
        $p942Start.UseShellExecute = $false
        $p942Start.RedirectStandardOutput = $true
        $p942Start.RedirectStandardError = $true
        $p942Server = [Diagnostics.Process]::Start($p942Start)
        $null = $p942Server.StandardOutput.ReadToEndAsync()
        $p942Err = $p942Server.StandardError.ReadToEndAsync()
        $p942Exited = $p942Server.WaitForExit(60000)
        $p942Text = if ($p942Exited) { $p942Err.GetAwaiter().GetResult() -replace '[\r\n]+', ' ' } else { 'still running after 60 s' }
        $p942Squashed = $p942Text -replace '\x1b\[[0-9;]*m', '' -replace '[\s|]', ''
        $p942PipeOk = if ($p942Case.Extra) { $p942PipePlanted -cne $p942Pipe } else { $true }
        Assert ($p942Socket.Length -le $p942SocketMax -and $p942Planted -cne $p942Executor -and $p942PipeOk -and $p942Exited -and $p942Server.ExitCode -ne 0 -and !(Test-Path -LiteralPath $p942Ready) -and $p942Squashed.Contains('railingfaultscrapeincomplete') -and $p942Squashed.Contains('missed:RailingPathOff')) "$($p942Case.Name): a railing fault check the scrape misses (Faults.ContainsKey(`"RailingPathOff`"))$(if ($p942Case.Extra) { ' with an extra scraped key RailingPlantedExtra (same counts)' }) stops the fake pipe before it is ready with a named error (pipe planted $p942PipeOk, ready $(Test-Path -LiteralPath $p942Ready), P9-46: socket path $($p942Socket.Length) of at most $p942SocketMax characters): $p942Text"
    } finally {
        if ($p942Case.Live) { $p950LiveStarted = $null -ne $p942Server }
        if ($p950Holder) { $p950Holder.Dispose() }
        if ($p942Server) { if (!$p942Server.HasExited) { $p942Server.Kill() }; $p942Server.Dispose() }
        if (Test-Path -LiteralPath $p942Dir) { Remove-Item -LiteralPath $p942Dir -Recurse -Force }
        # P9-50: only a stale socket or file is removed here too; a live socket or a directory is kept.
        if ($p942Socket) { $null = Clear-TestStaleSocket $p942Socket }
    }
}
# P9-76 review: no notice of its own; the real-CLI run's P9-38 notice carries these socket-path facts.
if (!$IsWindows) {
    $p950LiveAdded = @(if ($p950LiveMark -ge 0) { $failures | Select-Object -Skip $p950LiveMark })
    if ($p950LiveMark -ge 0 -and $failures.Count -gt $p950LiveMark) { $failures.RemoveRange($p950LiveMark, $failures.Count - $p950LiveMark) }
    Assert ($p950LiveStarted -eq $false -and $p950LiveStill -and $p950LiveAdded.Count -eq 1 -and [string]$p950LiveAdded[0] -clike "*P9-50 live*kept: a live socket is at*") "P9-50 review: a live socket at the pipe's own path is kept, named by one failed assertion, and the pipe is not started: started $p950LiveStarted, socket still there $p950LiveStill, recorded $($p950LiveAdded.Count) '$($p950LiveAdded -join ' | ')'"
}
# P9-40: the faulted real-CLI run removes the export folders (<exports>/<utc stamp>) that appeared while it ran in a
# finally, so a throw anywhere in it (the sequence, the console helpers, an assertion) leaks no .bim/exports folder;
# folders there before it are kept. Used by the P9-38 run below; planted here on a temporary exports folder. P9-42: that
# new-folder difference is used only on a throw; a run that returns removes only the folders its replies name.
function Get-TestExportFolders([string]$Exports) {
    if (!(Test-Path -LiteralPath $Exports -PathType Container)) { return @() }
    return @(Get-ChildItem -LiteralPath $Exports -Directory | Where-Object { $_.Name -cmatch '\A[0-9]{8}T[0-9]{9}Z(-[0-9]+)?\z' } | ForEach-Object { $_.FullName })
}
# P9-42: when the body returns, $Named (run after it) gives the export folders the run's replies name, and only those
# that are timestamped folders directly in $Exports are removed: a folder another writer makes there meanwhile is kept.
# The new-folder difference (folders there now and not before) is used only when the body throws, or when $Named
# itself throws, since then there are no replies to read.
# P9-44: a returning run removes only folders both named by the replies and new since it started (a named folder that
# was there before is kept); new folders none of which is named, and a $Named that throws, are failed assertions.
# P9-46: new folders the replies do not name are a failed assertion even when others are named (a partly named run).
# The fallback (the body or $Named throws) removes only new folders whose stamp (<yyyyMMddTHHmmssfffZ>, any -N suffix
# dropped) lies within this run's own window, from the start of the body (to the millisecond) to the finally; a new
# folder stamped outside it is kept. Risk left: a concurrent writer that stamps a folder inside the window (another run
# exporting at the same time) is still removed by the fallback. Named and new paths compare case-exact on Linux, where
# paths differing only in case are different folders; Windows and the default macOS file system ignore case.
# P9-48: a second risk left: the window reads the wall clock, so a backwards clock step during the run (an NTP or manual
# correction) stamps the run's own folder before the window's start (or puts the end before the start), and the
# fallback then keeps that folder instead of removing it. The -cnotcontains against $cleanedBefore cannot differ from
# -notcontains: both lists come from Get-TestExportFolders on the same $Exports string, so the folder part is the same
# text, and its -cmatch admits only names of digits, an upper-case T and Z and an optional -N (planted below: a name
# with a lower-case t and z is not listed), so two listed paths differing only in case cannot occur.
# The body is dot-sourced here, so this function's own variables are prefixed 'cleaned' to stay out of its way.
function Test-TestExportStampInWindow([string]$Folder, [DateTime]$From, [DateTime]$To) {
    $stampText = [IO.Path]::GetFileName($Folder) -replace '-[0-9]+\z', ''
    $stampAt = [DateTime]::MinValue
    $stampStyles = [Globalization.DateTimeStyles]::AssumeUniversal -bor [Globalization.DateTimeStyles]::AdjustToUniversal
    if (![DateTime]::TryParseExact($stampText, "yyyyMMdd'T'HHmmssfff'Z'", [Globalization.CultureInfo]::InvariantCulture, $stampStyles, [ref]$stampAt)) { return $false }
    return $stampAt -ge $From -and $stampAt -le $To
}
function Invoke-TestExportsCleaned([string]$Exports, [scriptblock]$Body, [scriptblock]$Named) {
    $cleanedBefore = @(Get-TestExportFolders $Exports)
    $cleanedStart = [DateTime]::UtcNow
    $cleanedStart = $cleanedStart.AddTicks(-($cleanedStart.Ticks % [TimeSpan]::TicksPerMillisecond))
    $cleanedReturned = $false
    $cleanedUnread = $null
    try {
        . $Body
        $cleanedReturned = $true
    } finally {
        $cleanedEnd = [DateTime]::UtcNow
        $cleanedNew = @(Get-TestExportFolders $Exports | Where-Object { if ($IsLinux) { $cleanedBefore -cnotcontains $_ } else { $cleanedBefore -notcontains $_ } })
        $cleanedRemove = @($cleanedNew | Where-Object { Test-TestExportStampInWindow $_ $cleanedStart $cleanedEnd })
        $cleanedOutside = @($cleanedNew | Where-Object { $cleanedRemove -notcontains $_ })
        if ($cleanedReturned) {
            try {
                # Not $named: PowerShell variable names ignore case, so that would be the [scriptblock] parameter $Named.
                $cleanedNamed = @(& $Named | Where-Object { $_ } | ForEach-Object { [IO.Path]::GetFullPath([string]$_).TrimEnd([IO.Path]::DirectorySeparatorChar, [IO.Path]::AltDirectorySeparatorChar) })
                $cleanedHits = @()
                $cleanedUnnamed = @()
                foreach ($cleanedFolder in $cleanedNew) {
                    $cleanedHit = if ($IsLinux) { $cleanedNamed -ccontains $cleanedFolder } else { $cleanedNamed -contains $cleanedFolder }
                    if ($cleanedHit) { $cleanedHits += $cleanedFolder } else { $cleanedUnnamed += $cleanedFolder }
                }
                $cleanedRemove = $cleanedHits
                Assert ($cleanedUnnamed.Count -eq 0) "Invoke-TestExportsCleaned: $($cleanedUnnamed.Count) of $($cleanedNew.Count) new export folder(s) in $Exports are not named by the replies and were kept: $($cleanedUnnamed -join ' | ') (named: $($cleanedNamed -join ' | '))"
            } catch { $cleanedUnread = $_.Exception.Message }
        }
        # P9-50: a folder counts as removed only when it was there before Remove-Item and is gone after it.
        $cleanedGone = 0
        foreach ($cleanedFolder in $cleanedRemove) {
            $cleanedThere = Test-Path -LiteralPath $cleanedFolder
            Remove-Item -LiteralPath $cleanedFolder -Recurse -Force -ErrorAction SilentlyContinue
            if ($cleanedThere -and !(Test-Path -LiteralPath $cleanedFolder)) { $cleanedGone++ }
        }
        if ($null -ne $cleanedUnread) { Assert $false "Invoke-TestExportsCleaned: the replies could not be read; removed $cleanedGone of $($cleanedRemove.Count) new folder(s) stamped within the run's window instead (keeping $($cleanedOutside.Count) outside it: $($cleanedOutside -join ' | ')): $cleanedUnread" }
    }
}
$p940Exports = [IO.Path]::Combine([IO.Path]::GetTempPath(), 'bim-p940-exports-' + [guid]::NewGuid())
try {
    $p940Kept = [IO.Path]::Combine($p940Exports, '20261222T000000000Z')
    $null = New-Item -ItemType Directory -Force -Path $p940Kept
    # P9-46: the run's own folder is stamped now (as the exporter does); a folder another writer makes meanwhile with a
    # stamp outside the run's window ($p940Concurrent) is kept by the fallback.
    $p940Concurrent = [IO.Path]::Combine($p940Exports, '20000101T000000000Z-3')
    $p940State = @{ Made = $null; Thrown = $null; Named = 0 }
    try {
        Invoke-TestExportsCleaned $p940Exports {
            $p940State.Made = [IO.Path]::Combine($p940Exports, [DateTime]::UtcNow.ToString("yyyyMMdd'T'HHmmssfff'Z'", [Globalization.CultureInfo]::InvariantCulture) + '-2')
            foreach ($p940Folder in $p940State.Made, $p940Concurrent) {
                $null = New-Item -ItemType Directory -Force -Path $p940Folder
                [IO.File]::WriteAllText([IO.Path]::Combine($p940Folder, 'export.pdf'), 'p940')
            }
            throw 'P9-40 planted throw'
        } { $p940State.Named++ }
    } catch { $p940State.Thrown = $_.Exception.Message }
    Assert ($p940State.Thrown -eq 'P9-40 planted throw' -and $p940State.Named -eq 0 -and $p940State.Made -and !(Test-Path -LiteralPath $p940State.Made) -and (Test-Path -LiteralPath $p940Kept -PathType Container) -and (Test-Path -LiteralPath $p940Concurrent -PathType Container)) "P9-40: a throw inside the faulted run still removes the export folder it made (and keeps the one there before; P9-42: without asking the replies; P9-46: and keeps a concurrent new folder stamped outside the run's window): thrown '$($p940State.Thrown)', replies asked $($p940State.Named), made $($p940State.Made) exists $(if ($p940State.Made) { Test-Path -LiteralPath $p940State.Made }), concurrent exists $(Test-Path -LiteralPath $p940Concurrent)"
} finally { if (Test-Path -LiteralPath $p940Exports) { Remove-Item -LiteralPath $p940Exports -Recurse -Force } }
# P9-48: Get-TestExportFolders lists only names with an upper-case T and Z, so the case-exact and case-ignoring checks
# against $cleanedBefore in Invoke-TestExportsCleaned agree. Planted: a lower-case t/z name is not listed.
$p948Exports = [IO.Path]::Combine([IO.Path]::GetTempPath(), 'bim-p948-exports-' + [guid]::NewGuid())
try {
    $p948Exact = [IO.Path]::Combine($p948Exports, '20000101T000000000Z-1')
    $p948Lower = [IO.Path]::Combine($p948Exports, '20000101t000000000z')
    foreach ($p948Folder in $p948Exact, $p948Lower) { $null = New-Item -ItemType Directory -Force -Path $p948Folder }
    $p948Listed = @(Get-TestExportFolders $p948Exports)
    Assert ($p948Listed.Count -eq 1 -and $p948Listed[0] -ceq (Get-Item -LiteralPath $p948Exact).FullName) "P9-48: Get-TestExportFolders lists only the upper-case T/Z stamp, not a lower-case t/z name: $($p948Listed -join ' | ')"
} finally { if (Test-Path -LiteralPath $p948Exports) { Remove-Item -LiteralPath $p948Exports -Recurse -Force } }
# P9-42: when the faulted run returns, only the export folders its replies name are removed (and of those only the
# timestamped folders directly in the exports folder); the new-folder difference is used only when the body throws.
# Planted: a folder another writer makes in the exports folder while a returning run runs is kept, and so is a named
# folder outside the exports folder; the folder the run made and named is removed. P9-44: a named folder that was there
# before the run started (the replies name $p942Kept too) is kept: only folders both named and new are removed.
function Get-TestReplyExportFolders($Result) {
    return @(Get-CatalogueMember $Result 'steps' | ForEach-Object { $_ } | ForEach-Object { [string](Get-CataloguePath (Get-CatalogueMember $_ 'response') 'readback.export.directory') } | Where-Object { $_ })
}
$p942Exports = [IO.Path]::Combine([IO.Path]::GetTempPath(), 'bim-p942-exports-' + [guid]::NewGuid())
$p942OutsideParent = [IO.Path]::Combine([IO.Path]::GetTempPath(), 'bim-p942-outside-' + [guid]::NewGuid())
try {
    $p942Kept = [IO.Path]::Combine($p942Exports, '20261222T000000000Z')
    $p942Own = [IO.Path]::Combine($p942Exports, '20261222T120000000Z')
    $p942Other = [IO.Path]::Combine($p942Exports, '20000101T000000000Z-3')
    $p942Outside = [IO.Path]::Combine($p942OutsideParent, '20261222T130000000Z')
    foreach ($p942Folder in $p942Kept, $p942Outside) { $null = New-Item -ItemType Directory -Force -Path $p942Folder }
    $p942State = @{ Thrown = $null; Named = 0 }
    $p942Mark = $failures.Count
    try {
        Invoke-TestExportsCleaned $p942Exports {
            foreach ($p942Folder in $p942Own, $p942Other) {
                $null = New-Item -ItemType Directory -Force -Path $p942Folder
                [IO.File]::WriteAllText([IO.Path]::Combine($p942Folder, 'export.pdf'), 'p942')
            }
        } { $p942State.Named++; $p942Own; $p942Kept; $p942Outside; ''; $null }
    } catch { $p942State.Thrown = $_.Exception.Message }
    # P9-46: another writer's new folder is new but not named, so this partly named run records it as one failed
    # assertion (taken back out of $failures once checked).
    $p942Added = @($failures | Select-Object -Skip $p942Mark)
    if ($failures.Count -gt $p942Mark) { $failures.RemoveRange($p942Mark, $failures.Count - $p942Mark) }
    Assert ($p942Added.Count -eq 1 -and [string]$p942Added[0] -like "*1 of 2 new export folder*not named*$([IO.Path]::GetFileName($p942Other))*") "P9-46: a partly named run records its one unnamed new folder ($p942Other) as one failed assertion: recorded $($p942Added.Count) '$($p942Added -join ' | ')'"
    $p942Exists = @(foreach ($p942Folder in $p942Own, $p942Other, $p942Kept, $p942Outside) { [IO.Path]::GetFileName($p942Folder) + '=' + (Test-Path -LiteralPath $p942Folder -PathType Container) }) -join ', '
    $p948Since = [DateTime]::new(2001, 1, 1, 0, 0, 0, [DateTimeKind]::Utc)
    Assert (!(Test-TestExportStampInWindow $p942Other $p948Since ([DateTime]::MaxValue))) "P9-48: another writer's folder ($p942Other) is stamped far in the past (before 2001), outside any run's window"
    Assert ($null -eq $p942State.Thrown -and $p942State.Named -eq 1 -and !(Test-Path -LiteralPath $p942Own) -and (Test-Path -LiteralPath $p942Other -PathType Container) -and (Test-Path -LiteralPath $p942Kept -PathType Container) -and (Test-Path -LiteralPath $p942Outside -PathType Container)) "P9-42: a returning run removes only the export folder its replies name in the exports folder (another writer's new folder, a named folder outside and, P9-44, a named folder there before the run are kept): thrown '$($p942State.Thrown)', replies asked $($p942State.Named), $p942Exists"
} finally { foreach ($p942Folder in $p942Exports, $p942OutsideParent) { if (Test-Path -LiteralPath $p942Folder) { Remove-Item -LiteralPath $p942Folder -Recurse -Force } } }
# P9-44: a returning run records a failed assertion (not only a warning) when $Named throws, and still removes the new
# folders then; and when new folders appeared but the replies name none of them. Planted on temporary exports folders;
# the failures these plants expect are taken back out of $failures once checked.
# P9-46: the run's own folder is stamped now, and a concurrent folder stamped outside the run's window
# (20000101T000000000Z-7) appears too and is never named: the fallback for unreadable replies keeps it; a partly named
# run records the unnamed folders as one failed assertion; and the named/new comparison is case-exact on Linux (a reply
# naming the exports folder in upper case names another folder there; Windows and the default macOS file system ignore
# case, so there it names the run's own folder).
# P9-50: the unreadable-replies message counts the folders actually removed (there before Remove-Item and gone after),
# not those attempted: planted, a $Named that removes the run's folder itself and then throws gives 'removed 0 of 1'.
$p946CaseExact = [bool]$IsLinux
foreach ($p944Case in @(
        @{ What = 'the replies cannot be read'; Named = { throw 'P9-44 planted replies' }; Removed = $true; Failure = '*replies could not be read*removed 1 of 1 new folder*P9-44 planted replies*' },
        @{ What = 'P9-50: the replies cannot be read and the folder is already gone'; Named = { Remove-Item -LiteralPath $p944State.Made -Recurse -Force; throw 'P9-50 planted replies' }; Removed = $true; Failure = '*replies could not be read*removed 0 of 1 new folder*P9-50 planted replies*' },
        @{ What = 'new folders but none named'; Named = { [IO.Path]::Combine([IO.Path]::GetTempPath(), 'bim-p944-elsewhere', '20261223T000000000Z') }; Removed = $false; Failure = '*2 of 2 new export folder*not named*' },
        @{ What = 'P9-46: some new folders named and others not'; Named = { $p944State.Made }; Removed = $true; Failure = '*1 of 2 new export folder*not named*20000101T000000000Z-7*' },
        @{ What = "P9-46: the replies name the run's folder with the exports folder in upper case ($(if ($p946CaseExact) { 'Linux: another folder' } else { 'not Linux: the same folder' }))"; Named = { [IO.Path]::Combine($p944Exports.ToUpperInvariant(), [IO.Path]::GetFileName($p944State.Made)) }; Removed = !$p946CaseExact; Failure = $(if ($p946CaseExact) { '*2 of 2 new export folder*not named*' } else { '*1 of 2 new export folder*not named*20000101T000000000Z-7*' }) })) {
    $p944Exports = [IO.Path]::Combine([IO.Path]::GetTempPath(), 'bim-p944-exports-' + [guid]::NewGuid())
    $p944Mark = $failures.Count
    $p944Thrown = $null
    $p944State = @{ Made = $null }
    $p944Concurrent = [IO.Path]::Combine($p944Exports, '20000101T000000000Z-7')
    try {
        try {
            Invoke-TestExportsCleaned $p944Exports {
                $p944State.Made = [IO.Path]::Combine($p944Exports, [DateTime]::UtcNow.ToString("yyyyMMdd'T'HHmmssfff'Z'", [Globalization.CultureInfo]::InvariantCulture))
                foreach ($p944Folder in $p944State.Made, $p944Concurrent) {
                    $null = New-Item -ItemType Directory -Force -Path $p944Folder
                    [IO.File]::WriteAllText([IO.Path]::Combine($p944Folder, 'export.pdf'), 'p944')
                }
            } $p944Case.Named
        } catch { $p944Thrown = $_.Exception.Message }
        $p944Added = @($failures | Select-Object -Skip $p944Mark)
        if ($failures.Count -gt $p944Mark) { $failures.RemoveRange($p944Mark, $failures.Count - $p944Mark) }
        $p944Gone = [bool]$p944State.Made -and !(Test-Path -LiteralPath $p944State.Made)
        $p944Kept = Test-Path -LiteralPath $p944Concurrent -PathType Container
        Assert ($null -eq $p944Thrown -and $p944Added.Count -eq 1 -and [string]$p944Added[0] -like $p944Case.Failure -and $p944Gone -eq $p944Case.Removed -and $p944Kept) "P9-44: when $($p944Case.What), a returning run records one failed assertion like '$($p944Case.Failure)' and $(if ($p944Case.Removed) { 'removes' } else { 'keeps' }) the new folder (P9-46: and keeps the concurrent one): thrown '$p944Thrown', recorded $($p944Added.Count) '$($p944Added -join ' | ')', removed $p944Gone ($($p944State.Made)), concurrent kept $p944Kept"
    } finally { if (Test-Path -LiteralPath $p944Exports) { Remove-Item -LiteralPath $p944Exports -Recurse -Force } }
}
# A hosted railing whose base offset Revit keeps read-only: the hosted step sends none, so nothing has to be written.
$p920ReadOnly = (Invoke-FakeSequence @{ RailingOffsetReadOnly = $true } -All).Result
Assert ($p920ReadOnly.all_passed -and $p920ReadOnly.overall.failed -eq 0 -and $null -eq (Get-RequestValue $full 'h-hosted' 'args.base_offset_mm')) "P9-20: a read-only base offset on a hosted railing fails nothing: $(Get-FailedSteps $p920ReadOnly)"
# P9-24 review: Revit giving every path back reversed (and reporting path_reversed false): the side is worked out from the
# curve ends read back, so a railing Revit flipped to keep the side passes.
$p924Reversed = (Invoke-FakeSequence @{ RailingPathReversed = $true } -All).Result
Assert ($p924Reversed.all_passed -and $p924Reversed.overall.failed -eq 0) "P9-24: a path given back reversed with the side kept fails nothing: $(Get-FailedSteps $p924Reversed)"
# No railing type in the template: the steps that need one are blocked, not failed; the floor type refusal still runs.
$p920None = (Invoke-FakeSequence @{ NoRailingTypes = $true } -All).Result
Assert ($p920None.overall.failed -eq 0 -and (@($p920None.steps | Where-Object { $_.blocked } | ForEach-Object { $_.key }) -join ',') -eq 'h-types,h-open,h-open-retry,h-hosted,h-flipped,h-host-wall,h-host-level,h-on-floor,m-on-stair,m-on-stair-again,m-placed-railings-dry,m-placed-railings-delete,m-on-stair-stringer') "P9-20: a template without a railing type blocks thirteen steps (P9-30: the stringer steps too): $(Get-FailedSteps $p920None)"

# --- P9-80: rectangular wall openings (aberturas, after barandas) in a wall of their own ---
$p980Outcomes = [ordered]@{ 'o-wall' = 'ok'; 'o-opening' = 'ok'; 'o-opening-retry' = 'ok'; 'o-second' = 'ok'; 'o-curved' = 'host_wall_curved'; 'o-not-wall' = 'host_not_wall'; 'o-past-end' = 'opening_outside_wall'; 'o-too-tall' = 'opening_outside_wall'; 'o-narrow' = 'length_invalid'; 'o-flat' = 'length_invalid' }
$p980Order = (@($full.steps | Where-Object { $_.group -eq 'aberturas' } | ForEach-Object { $_.key }) -join ',')
Assert ($p980Order -eq (@($p980Outcomes.Keys) -join ',')) "P9-80: group aberturas steps in order: got '$p980Order'"
foreach ($entry in $p980Outcomes.GetEnumerator()) { Assert ((Get-StepField $full $entry.Key 'passed') -eq $true -and [string](Get-CataloguePath (Get-StepField $full $entry.Key 'response') 'code') -eq $entry.Value) "P9-80 step $($entry.Key) must end $($entry.Value): $(Get-StepField $full $entry.Key 'reason')" }
# Two openings of different boxes in the same wall, a curved wall (wall-arc of v1) and a floor (floor of v1) as hosts, a box
# past the wall's end and one above its top: a readback that repeats the request or a fixed box cannot pass both openings.
$p980Wall = [string](Get-CatalogueFirstCreated (Get-StepField $full 'o-wall' 'response'))
Assert ([string](Get-RequestValue $full 'o-opening' 'args.wall_uid') -eq $p980Wall -and [double](Get-RequestValue $full 'o-opening' 'args.offset_mm') -eq 1000 -and [double](Get-RequestValue $full 'o-second' 'args.offset_mm') -eq 2500 -and [double](Get-RequestValue $full 'o-second' 'args.bottom_mm') -eq 1500) 'P9-80: two openings of different boxes in the wall of the group'
Assert ([string](Get-RequestValue $full 'o-curved' 'args.wall_uid') -eq [string](Get-CatalogueFirstCreated (Get-StepField $full 'wall-arc' 'response')) -and [string](Get-RequestValue $full 'o-not-wall' 'args.wall_uid') -eq [string](Get-CatalogueFirstCreated (Get-StepField $full 'floor' 'response'))) 'P9-80: the curved wall and the floor of v1 are the refused hosts'
# One wrong effect per check.
foreach ($case in @(
        @{ Fault = 'WallOpeningShifted'; Steps = 'o-opening,o-opening-retry,o-second'; First = 'o-opening'; Reason = '*desde el inicio del muro (mm): se pidió 1000.0, se observó 1005*' },
        @{ Fault = 'WallOpeningTopIgnored'; Steps = 'o-opening,o-opening-retry,o-second'; First = 'o-second'; Reason = '*cabeza del hueco sobre la base del muro (mm): se pidió 2400.0, se observó 3000*' },
        @{ Fault = 'WallOpeningHostOff'; Steps = 'o-opening,o-opening-retry,o-second'; First = 'o-opening'; Reason = '*muro anfitrión*' },
        @{ Fault = 'WallOpeningUnchecked'; Steps = 'o-curved,o-not-wall,o-past-end,o-too-tall'; First = 'o-not-wall'; Reason = '*succeeded*' })) {
    $p980Off = (Invoke-FakeSequence @{ ($case.Fault) = $true } -All).Result
    $p980Failed = (@($p980Off.steps | Where-Object { !$_.passed } | ForEach-Object { $_.key }) -join ',')
    Assert ($p980Failed -eq $case.Steps -and [string](Get-StepField $p980Off $case.First 'reason') -like $case.Reason) "P9-80 $($case.Fault) fails exactly $($case.Steps) naming what was read: $(Get-FailedSteps $p980Off)"
}

# --- P9-81: Attach Top/Base (enlazar, after aberturas) of a wall of its own to a slab and a floor of its own ---
$p981Outcomes = [ordered]@{ 'at-wall' = 'ok'; 'at-floor' = 'ok'; 'at-slab' = 'ok'; 'at-top' = 'ok'; 'at-top-retry' = 'ok'; 'at-base' = 'ok'; 'at-not-wall' = 'attach_not_wall'; 'at-target-wall' = 'target_not_roof_or_floor'; 'at-self' = 'args_invalid'; 'at-middle' = 'args_invalid' }
$p981Order = (@($full.steps | Where-Object { $_.group -eq 'enlazar' } | ForEach-Object { $_.key }) -join ',')
Assert ($p981Order -eq (@($p981Outcomes.Keys) -join ',')) "P9-81: group enlazar steps in order: got '$p981Order'"
foreach ($entry in $p981Outcomes.GetEnumerator()) { Assert ((Get-StepField $full $entry.Key 'passed') -eq $true -and [string](Get-CataloguePath (Get-StepField $full $entry.Key 'response') 'code') -eq $entry.Value) "P9-81 step $($entry.Key) must end $($entry.Value): $(Get-StepField $full $entry.Key 'reason')" }
# The top to the group's slab and the base to the group's floor: two targets and two ends, so a readback that repeats the request
# at a fixed end or lists a fixed target cannot pass both.
$p981Wall = [string](Get-CatalogueFirstCreated (Get-StepField $full 'at-wall' 'response'))
Assert ([string](Get-RequestValue $full 'at-top' 'args.wall_uid') -eq $p981Wall -and [string](Get-RequestValue $full 'at-top' 'args.target_uid') -eq [string](Get-CatalogueFirstCreated (Get-StepField $full 'at-slab' 'response')) -and [string](Get-RequestValue $full 'at-top' 'args.location') -eq 'top' -and
    [string](Get-RequestValue $full 'at-base' 'args.target_uid') -eq [string](Get-CatalogueFirstCreated (Get-StepField $full 'at-floor' 'response')) -and [string](Get-RequestValue $full 'at-base' 'args.location') -eq 'base') 'P9-81: the top goes to the slab and the base to the floor of the group'
# One wrong effect per check.
foreach ($case in @(
        @{ Fault = 'WallAttachTargetOff'; Steps = 'at-top,at-top-retry,at-base'; First = 'at-top'; Reason = '*enlaces del muro incluyen el destino*' },
        @{ Fault = 'WallAttachWrongEnd'; Steps = 'at-top,at-top-retry,at-base'; First = 'at-base'; Reason = '*extremo enlazado*' },
        @{ Fault = 'WallAttachApiMissing'; Steps = 'at-top,at-top-retry,at-base'; First = 'at-top'; Reason = '*attach_api_unavailable*' },
        @{ Fault = 'WallAttachUnchecked'; Steps = 'at-not-wall,at-target-wall'; First = 'at-target-wall'; Reason = '*succeeded*' })) {
    $p981Off = (Invoke-FakeSequence @{ ($case.Fault) = $true } -All).Result
    $p981Failed = (@($p981Off.steps | Where-Object { !$_.passed } | ForEach-Object { $_.key }) -join ',')
    Assert ($p981Failed -eq $case.Steps -and [string](Get-StepField $p981Off $case.First 'reason') -like $case.Reason) "P9-81 $($case.Fault) fails exactly $($case.Steps) naming what was read: $(Get-FailedSteps $p981Off)"
}

# --- P9-82: structural foundation slabs (platea, after enlazar) of the first foundation slab type and of the type it read back ---
$p982Outcomes = [ordered]@{ 'pl-slab' = 'ok'; 'pl-slab-retry' = 'ok'; 'pl-slab-lowered' = 'ok'; 'pl-floor-type' = 'type_not_foundation_slab'; 'pl-bowtie' = 'boundary_self_intersecting'; 'pl-two-points' = 'args_invalid' }
$p982Order = (@($full.steps | Where-Object { $_.group -eq 'platea' } | ForEach-Object { $_.key }) -join ',')
Assert ($p982Order -eq (@($p982Outcomes.Keys) -join ',')) "P9-82: group platea steps in order: got '$p982Order'"
foreach ($entry in $p982Outcomes.GetEnumerator()) { Assert ((Get-StepField $full $entry.Key 'passed') -eq $true -and [string](Get-CataloguePath (Get-StepField $full $entry.Key 'response') 'code') -eq $entry.Value) "P9-82 step $($entry.Key) must end $($entry.Value): $(Get-StepField $full $entry.Key 'reason')" }
# The first slab asks no type and the second asks the type the first read back, 500 mm below the level: two outlines, one
# offset, so a readback that repeats the request or reads a fixed offset cannot pass both.
$p982Type = [string](Get-CataloguePath (Get-StepField $full 'pl-slab' 'response') 'readback.foundation_slab.type_unique_id')
Assert ($null -eq (Get-RequestValue $full 'pl-slab' 'args.type') -and $p982Type.Length -eq 45 -and [string](Get-RequestValue $full 'pl-slab-lowered' 'args.type') -eq $p982Type -and [double](Get-RequestValue $full 'pl-slab-lowered' 'args.height_offset_mm') -eq -500) 'P9-82: the first slab asks no type, the second the type the first read back, 500 mm below the level'
# One wrong effect per check.
foreach ($case in @(
        @{ Fault = 'FoundationSlabNotFoundation'; Steps = 'pl-slab,pl-slab-retry,pl-slab-lowered'; First = 'pl-slab'; Reason = '*tipo de platea de fundación*' },
        @{ Fault = 'FoundationSlabOffsetIgnored'; Steps = 'pl-slab-lowered'; First = 'pl-slab-lowered'; Reason = '*desfase de la platea*' },
        @{ Fault = 'NoFoundationSlabTypes'; Steps = 'pl-slab,pl-slab-retry,pl-slab-lowered'; First = 'pl-slab'; Reason = '*foundation_slab_type_missing*' },
        @{ Fault = 'FoundationSlabUnchecked'; Steps = 'pl-floor-type'; First = 'pl-floor-type'; Reason = '*succeeded*' })) {
    $p982Off = (Invoke-FakeSequence @{ ($case.Fault) = $true } -All).Result
    $p982Failed = (@($p982Off.steps | Where-Object { !$_.passed } | ForEach-Object { $_.key }) -join ',')
    Assert ($p982Failed -eq $case.Steps -and [string](Get-StepField $p982Off $case.First 'reason') -like $case.Reason) "P9-82 $($case.Fault) fails exactly $($case.Steps) naming what was read: $(Get-FailedSteps $p982Off)"
}

# --- P4-14: the documentation update through doc-update --execute (end of documentacion) ---
# Its own wall and door, the default documentation of the BIM-IR fixture realized by a doc-update dry run then
# --execute of that plan's sha256, the wall moved (0, 1000, 0), the door tag regenerated the same way; the stale tag
# reads back reference_not_found and the new one exists.
$docTail = @(@($full.steps | Where-Object { $_.group -eq 'documentacion' } | ForEach-Object { $_.key }) | Select-Object -Last $docUpExpected.Count)
Assert (($docTail -join ',') -eq ($docUpExpected -join ',')) "P4-14: the documentation group must end with the doc-update steps in order; got $($docTail -join ',')"
foreach ($key in $docUpExpected) {
    $step = Get-Step $full $key
    $response = Get-CatalogueMember $step 'response'
    $want = if ($key -eq 'doc-up-stale-gone') { 'reference_not_found' } elseif ($key -in $docUpCalls -or $key -eq 'doc-up-elements') { 'succeeded' } else { 'ok' }
    $got = if ($key -in $docUpCalls -or $key -eq 'doc-up-elements') { [string](Get-CatalogueMember $response 'status') } else { [string](Get-CatalogueMember $response 'code') }
    Assert ($null -ne $step -and $step.passed -and $got -eq $want) "P4-14 step $key must pass answering ${want}: $(if ($step) { "$got / $($step.reason)" } else { 'missing' })"
}
Assert (($fullRun.DocUpdate.Calls -join ',') -eq ($docUpCalls -join ',')) "P4-14: exactly four doc-update calls, in order: $($fullRun.DocUpdate.Calls -join ',')"
foreach ($key in $docUpCalls) { Assert ($null -eq (Get-StepField $full $key 'operation_id') -and (Get-StepField $full $key 'command') -eq 'doc-update') "P4-14 $key is a doc-update call (the CLI makes the operation ids)" }
$upWall = Get-CatalogueFirstCreated (Get-StepField $full 'doc-up-wall' 'response')
$upDoor = Get-CatalogueFirstCreated (Get-StepField $full 'doc-up-door' 'response')
Assert ($upWall -and $upDoor -and (Get-RequestValue $full 'doc-up-door' 'args.host_wall_uid') -eq $upWall -and [double](Get-RequestValue $full 'doc-up-door' 'args.position_along_mm') -eq 1450 -and (Get-RequestValue $full 'doc-up-door' 'args.symbol') -eq $full.picked['door']) 'P4-14: the update makes its own wall and a door on it, centre 1450 mm along it'
$elementsText = Get-CatalogueMapText ([ordered]@{ ('element:' + $script:CatalogueDocUpdateWallId) = $upWall; ('element:' + $script:CatalogueDocUpdateDoorId) = $upDoor })
function Get-WallY($Result, [string]$Key, [string]$State) { [double]@(Get-CatalogueMember (@(Get-CatalogueList (Get-RequestValue $Result $Key $State) 'Elements' | ForEach-Object { $_ } | Where-Object { $_.Kind -eq 'wall' })[0]) 'GeometryMetres')[1] }
foreach ($key in $docUpCalls) {
    $request = Get-StepField $full $key 'request'
    $levels = Get-CataloguePath $request 'bindings.levels'
    Assert ((Get-CataloguePath $request 'bindings.document.path') -eq $documentPath -and (Get-CataloguePath $request 'bindings.document.unique_id') -eq $documentUid -and (Get-CatalogueMember $levels $script:CatalogueDocUpdateLevelId) -eq $full.picked['level'] -and @($levels.PSObject.Properties).Count -eq 1 -and (Get-CatalogueList $request 'accept').Count -eq 0) "P4-14 $key names the test document, binds the fixture level to the picked level and accepts nothing"
}
# Each --execute names the sha256 its own dry run printed, with byte-for-byte the same inputs.
foreach ($pair in @(@('doc-up-realize-plan', 'doc-up-realize'), @('doc-up-update-plan', 'doc-up-update'))) {
    $dry = Get-StepField $full $pair[0] 'request'
    $run = Get-StepField $full $pair[1] 'request'
    $printed = [string](Get-CataloguePath (Get-StepField $full $pair[0] 'response') 'sha256')
    $same = @('before', 'after', 'realized', 'realized_file', 'realized_sha256', 'bindings', 'accept' | Where-Object { (ConvertTo-Json -InputObject (Get-CatalogueMember $dry $_) -Depth 20 -Compress) -cne (ConvertTo-Json -InputObject (Get-CatalogueMember $run $_) -Depth 20 -Compress) }).Count -eq 0
    Assert ($null -eq (Get-CatalogueMember $dry 'expected_document') -and $printed -match '\A[0-9A-F]{64}\z' -and (Get-CatalogueMember $run 'expected_document') -ceq $printed -and $same) "P4-14 $($pair[1]) runs --execute --expected-document <sha256 of $($pair[0])> on the same inputs"
}
# P4-16: doc-up-elements runs doc-realized on the run's own record (every step before it, as the owner session writes
# the run record: schema_version 1, document_unique_id, steps), the fixture of the first plan, the assignments
# element:<wall> -> doc-up-wall and element:<door> -> doc-up-door, and the test document's UniqueId. Its step keeps a
# stub of that request (record_steps, record_document_unique_id, fixture, assignments, document, record_file): the
# record itself is the file the invoker kept, never embedded in the run record. Both first doc-update calls name only
# its output file (realized_file + realized_sha256, no realized member: one source of truth).
$elementsStep = Get-Step $full 'doc-up-elements'
$elementsRequest = Get-CatalogueMember $elementsStep 'request'
$elementsRecordFile = [string](Get-CatalogueMember $elementsRequest 'record_file')
$elementsRecord = if ($elementsRecordFile -and (Test-Path -LiteralPath $elementsRecordFile -PathType Leaf)) { [IO.File]::ReadAllText($elementsRecordFile) | ConvertFrom-Json } else { $null }
# Get-CatalogueList writes its list as one object: enumerate it from a variable.
$recordSteps = Get-CatalogueList $elementsRecord 'steps'
$recordKeys = @($recordSteps | ForEach-Object { [string](Get-CatalogueMember $_ 'key') })
$priorKeys = @($full.steps | Where-Object { $_.index -lt [int](Get-CatalogueMember $elementsStep 'index') } | ForEach-Object { $_.key })
$recordIndexes = @($recordSteps | ForEach-Object { [int](Get-CatalogueMember $_ 'index') })
$stubMembers = if ($null -ne $elementsRequest) { (@($elementsRequest.PSObject.Properties | ForEach-Object { $_.Name }) -join ',') } else { '' }
Assert ($null -ne $elementsStep -and (Get-CatalogueMember $elementsStep 'command') -eq 'doc-realized' -and $null -eq (Get-CatalogueMember $elementsStep 'operation_id') -and (($fullRun.DocUpdate.Realized) -join ',') -eq 'doc-up-elements') "P4-16: doc-up-elements is the one doc-realized call: $(($fullRun.DocUpdate.Realized) -join ',')"
Assert ($stubMembers -eq 'record_steps,record_document_unique_id,fixture,assignments,document,record_file' -and [int](Get-CatalogueMember $elementsRequest 'record_steps') -eq $priorKeys.Count -and (Get-CatalogueMember $elementsRequest 'record_document_unique_id') -eq $documentUid) "P4-16: the doc-up-elements step records a stub of its request, not the run record: $stubMembers"
Assert ([int](Get-CatalogueMember $elementsRecord 'schema_version') -eq 1 -and (Get-CatalogueMember $elementsRecord 'document_unique_id') -eq $documentUid -and (Get-CatalogueMember $elementsRequest 'document') -eq $documentUid -and $recordKeys.Count -gt 17 -and ($recordKeys -join ',') -eq ($priorKeys -join ',') -and ($recordIndexes -join ',') -eq ((1..$recordKeys.Count) -join ',')) "P4-16: doc-realized reads the run's own record (every earlier step, in order) for the test document: $($recordKeys.Count) steps ($elementsRecordFile)"
Assert ((Get-CatalogueMapText (Get-CatalogueMember $elementsRequest 'assignments')) -eq (Get-CatalogueMapText ([ordered]@{ ('element:' + $script:CatalogueDocUpdateWallId) = 'doc-up-wall'; ('element:' + $script:CatalogueDocUpdateDoorId) = 'doc-up-door' })) -and (ConvertTo-Json -InputObject (Get-CatalogueMember $elementsRequest 'fixture') -Depth 20 -Compress) -ceq (ConvertTo-Json -InputObject (Get-RequestValue $full 'doc-up-realize-plan' 'before') -Depth 20 -Compress)) 'P4-16: doc-realized assigns the wall and door sources to their own steps on the fixture of the first plan'
$elementsFile = [string](Get-CataloguePath (Get-CatalogueMember $elementsStep 'response') 'output')
$elementsSha = [string](Get-CataloguePath (Get-CatalogueMember $elementsStep 'response') 'sha256')
$elementsBytes = if ($elementsFile -and (Test-Path -LiteralPath $elementsFile -PathType Leaf)) { [IO.File]::ReadAllBytes($elementsFile) } else { [byte[]]@() }
$elementsFileText = if ($elementsBytes.Length) { Get-CatalogueMapText ([Text.UTF8Encoding]::new($false).GetString($elementsBytes) | ConvertFrom-Json) } else { '' }
Assert ($elementsBytes.Length -gt 0 -and [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($elementsBytes)) -eq $elementsSha -and $elementsFileText -eq $elementsText -and (Get-CatalogueMember $full.picked['doc_up_elements'] 'File') -eq $elementsFile) "P4-16: doc-realized wrote the wall and door map it printed: $elementsFile"
foreach ($key in 'doc-up-realize-plan', 'doc-up-realize') {
    $fedRequest = Get-StepField $full $key 'request'
    Assert ((Get-CatalogueMember $fedRequest 'realized_file') -eq $elementsFile -and (Get-CatalogueMember $fedRequest 'realized_sha256') -ceq $elementsSha -and $null -ne $fedRequest -and $null -eq $fedRequest.PSObject.Properties['realized']) "P4-16 $key names only the doc-realized output for doc-update --realized (no realized member)"
}
foreach ($key in 'doc-up-update-plan', 'doc-up-update') { Assert ($null -eq (Get-RequestValue $full $key 'realized_file') -and $null -ne (Get-RequestValue $full $key 'realized')) "P4-16 $key plans on the map the first run printed, not on the doc-realized file" }
Assert ($elementsFileText -eq $elementsText -and (Get-WallY $full 'doc-up-realize-plan' 'before') -eq -6 -and (Get-WallY $full 'doc-up-realize-plan' 'after') -eq -6) 'P4-14: the first plan realizes the documentation of the unmoved fixture from the wall and door only'
$upRealized = Get-CataloguePath (Get-StepField $full 'doc-up-realize' 'response') 'realized'
Assert ((Get-CatalogueMapText (Get-RequestValue $full 'doc-up-update-plan' 'realized')) -eq (Get-CatalogueMapText $upRealized) -and @($upRealized.PSObject.Properties).Count -eq 11 -and (Get-WallY $full 'doc-up-update-plan' 'before') -eq -6 -and (Get-WallY $full 'doc-up-update-plan' 'after') -eq -5) 'P4-14: the update plans the moved wall on the realized map the first run printed (2 elements + 9 documentation items)'
$realizeReport = Get-CatalogueList (Get-StepField $full 'doc-up-realize' 'response') 'report'
$updateReport = Get-CatalogueList (Get-StepField $full 'doc-up-update' 'response') 'report'
Assert ($realizeReport.Count -eq 9 -and $updateReport.Count -eq 2 -and @(@($realizeReport) + @($updateReport) | Where-Object { $_.status -ne 'done' }).Count -eq 0) "P4-14: every planned step ran: $(ConvertTo-CatalogueText $updateReport)"
$upTagKey = Get-CatalogueDocUpdateKey 'tag-door-' $script:CatalogueDocUpdateDoorId
$upStale = [string](Get-CatalogueMember $upRealized "doc:$upTagKey")
$upNew = [string]$full.picked['doc_up_updated'].New
Assert ($upStale -and $upNew -and $upStale -ne $upNew -and $full.picked['doc_up_updated'].Stale -eq $upStale -and (Get-RequestValue $full 'doc-up-stale-gone' 'args.unique_id') -eq $upStale -and (Get-RequestValue $full 'doc-up-tag-new' 'args.unique_id') -eq $upNew) 'P4-14: the stale door tag is read back gone and the new one is inspected'
Assert (!$fullRun.Fake.Elements.Contains($upStale) -and $fullRun.Fake.Elements.Contains($upNew) -and @($fullRun.Fake.Elements[$upNew]['References']) -contains $upDoor) 'P4-14: in the fake add-in the stale tag is gone and the new tag tags the door'
$upSent = @($fullRun.Fake.Received | Where-Object { $_ -match '\Adoc(dry|del|new)\.' })
Assert (@($upSent | Where-Object { $_ -like 'docnew.*' }).Count -eq 10 -and @($upSent | Where-Object { $_ -like 'docdel.*' }).Count -eq 1 -and @($upSent | Where-Object { $_ -like 'docdry.*' }).Count -eq 4) "P4-14: the add-in got 9 + 1 creates, 1 delete and 4 dry runs (two passes, dry run and --execute): $($upSent -join ',')"
foreach ($key in $docUpCalls) {
    $rows = @(Get-StepField $full $key 'comparisons' | Where-Object { $null -ne $_ })
    Assert ($rows.Count -ge 4 -and @($rows | Where-Object { !$_.ok }).Count -eq 0) "P4-14 $key records requested vs observed rows: $(@($rows | ForEach-Object { $_.check }) -join ' | ')"
}
foreach ($key in 'doc-up-realize-plan', 'doc-up-update-plan') { Assert (Test-Path -LiteralPath ([string](Get-CataloguePath (Get-StepField $full $key 'response') 'output')) -PathType Leaf) "P4-14 $key wrote its plan file" }

# Faults: a lost reply stops the run; a refusal stops only the update; no doc-update channel sends none of it.
function Get-SentAfter($Result, [string]$Key) { @($Result.steps | Where-Object { $_.index -gt [int](Get-StepField $Result $Key 'index') -and $null -ne $_.request }) }
foreach ($case in @(@{ Key = 'doc-up-update'; Command = 'tag.create'; New = 10; Deleted = 1 }, @{ Key = 'doc-up-realize'; Command = 'sheet.create'; New = 4; Deleted = 0 })) {
    $lost = Invoke-FakeSequence @{ DocUpdateLoseReplyOf = "$($case.Key)|$($case.Command)" } -All
    $lostResult = $lost.Result
    $lostIndex = [int](Get-StepField $lostResult $case.Key 'index')
    $lostEntries = @(Get-CatalogueList (Get-StepField $lostResult $case.Key 'response') 'report' | ForEach-Object { $_ } | Where-Object { (Get-CatalogueMember $_ 'reply_lost') -eq $true })
    Assert ($lostResult.aborted -like "*doc-update perdió la respuesta de $($case.Command)*no se envía nada más*" -and !(Get-StepField $lostResult $case.Key 'passed') -and $lostEntries.Count -eq 1) "P4-14 a reply_lost entry in $($case.Key) stops the run: $($lostResult.aborted)"
    Assert (@(Get-SentAfter $lostResult $case.Key).Count -eq 0 -and $lostResult.overall.not_sent -eq $lostResult.overall.total - $lostIndex -and (Format-CatalogueSummary $lostResult) -like '*DETENIDO*doc-update perdió la respuesta*') "P4-14 after a lost reply in $($case.Key) nothing more is sent, in any group: $(@(Get-SentAfter $lostResult $case.Key | ForEach-Object { $_.key }) -join ',')"
    Assert (@($lost.Fake.Received | Where-Object { $_ -like 'docnew.*' }).Count -eq $case.New -and @($lost.Fake.Received | Where-Object { $_ -like 'docdel.*' }).Count -eq $case.Deleted -and $lost.DocUpdate.Calls[$lost.DocUpdate.Calls.Count - 1] -eq $case.Key) "P4-14 the write whose reply was lost is sent once, never again: $(@($lost.Fake.Received | Where-Object { $_ -like 'doc*' }) -join ',')"
}
$untracked = 'abcdef01-2345-6789-abcd-ef0123456789-0000beef'
foreach ($case in @(
        @{ What = 'a plan that changed between the dry run and --execute'; Faults = @{ DocUpdateDrift = 'doc-up-update' }; Key = 'doc-up-update'; Code = 'doc_update_plan_changed'; Calls = 4 },
        @{ What = 'an untracked dependent of the stale tag'; Faults = @{ DocUpdateDependents = @{ 'doc-up-update-plan' = @($untracked) } }; Key = 'doc-up-update-plan'; Code = 'dependent_unknown'; Calls = 3 })) {
    $refused = Invoke-FakeSequence $case.Faults -All
    $refusedResult = $refused.Result
    $refusedReason = [string](Get-StepField $refusedResult $case.Key 'reason')
    Assert (!(Get-StepField $refusedResult $case.Key 'passed') -and $refusedReason -like "*$($case.Code)*" -and $null -eq $refusedResult.aborted) "P4-14 $($case.What) fails $($case.Key) with $($case.Code) without stopping the run: $refusedReason"
    Assert (@($refused.Fake.Received | Where-Object { $_ -like 'docdel.*' }).Count -eq 0 -and @($refused.Fake.Received | Where-Object { $_ -like 'docnew.*' }).Count -eq 9 -and $refused.DocUpdate.Calls.Count -eq $case.Calls -and $null -eq (Get-StepField $refusedResult 'doc-up-stale-gone' 'request') -and $null -eq (Get-StepField $refusedResult 'doc-up-tag-new' 'request')) "P4-14 after $($case.Code) no write of the update is sent: $(@($refused.Fake.Received | Where-Object { $_ -like 'doc*' }) -join ',')"
    Assert ((Get-GroupField $refusedResult 'modificar' 'failed') -eq 0 -and (Get-GroupField $refusedResult 'copia' 'failed') -eq 0 -and (Get-GroupField $refusedResult 'diario' 'failed') -eq 0) "P4-14 later groups still run after $($case.Code): $(Get-FailedSteps $refusedResult)"
}
# Review S1: an --execute call whose CLI line is lost (a crash: no output, exit 134) may have sent writes: the run
# stops and nothing more is sent. The same loss on a dry run (it sends no write) fails only that step.
$crashLine = { param($index, $key, $json, $inner) $reply = & $inner $index $key $json; if ($key -eq $crashKey.Key) { return @{ output = ''; exit_code = 134; timed_out = $false } }; $reply }
$crashKey = @{ Key = 'doc-up-realize' }
$crash = (Invoke-FakeSequence -All -DocWrap $crashLine).Result
Assert ($crash.aborted -like '*doc-up-realize*doc-update*' -and @(Get-SentAfter $crash 'doc-up-realize').Count -eq 0 -and $crash.overall.not_sent -eq $crash.overall.total - [int](Get-StepField $crash 'doc-up-realize' 'index')) "P4-14 an --execute without a usable CLI line stops the run: $($crash.aborted)"
$crashKey.Key = 'doc-up-realize-plan'
$crashDry = (Invoke-FakeSequence -All -DocWrap $crashLine).Result
Assert ($null -eq $crashDry.aborted -and !(Get-StepField $crashDry 'doc-up-realize-plan' 'passed') -and $null -eq (Get-StepField $crashDry 'doc-up-realize' 'request') -and (Get-GroupField $crashDry 'modificar' 'failed') -eq 0) "P4-14 a dry run without a usable CLI line fails only the update: $(Get-FailedSteps $crashDry)"
# Review S2: the reply_lost entry alone stops the run, whatever the top-level code (here neither is a transport code
# the sequence knows): an entry response_invalid under a top-level response_invalid, and an entry pipe_read_timeout
# under doc_update_internal_error (the CLI's report rebuilt after a library exception).
function Set-TestLostEntry([string]$Output, [string]$TopCode, [string]$EntryCode) {
    $line = $Output | ConvertFrom-Json
    $line.status = 'failed'; $line.applied = $false; $line.run = 'failed'
    Add-Member -InputObject $line -NotePropertyName code -NotePropertyValue $TopCode -Force
    if ($null -ne $line.PSObject.Properties['realized']) { $line.PSObject.Properties.Remove('realized') }
    $entries = @($line.report)
    for ($n = 0; $n -lt $entries.Count; $n++) {
        if ($n -eq 2) { $entries[$n].status = 'failed'; foreach ($pair in @(@('code', $EntryCode), @('field', $null), @('detail', 'reply is not a well-formed response'), @('reply_lost', $true))) { Add-Member -InputObject $entries[$n] -NotePropertyName $pair[0] -NotePropertyValue $pair[1] -Force } }
        elseif ($n -gt 2) { $entries[$n].status = 'not_sent' }
    }
    return ($line | ConvertTo-Json -Depth 20 -Compress)
}
foreach ($case in @(@{ Top = 'response_invalid'; Entry = 'response_invalid' }, @{ Top = 'doc_update_internal_error'; Entry = 'pipe_read_timeout' })) {
    $lostCodes = $case
    $rewritten = (Invoke-FakeSequence -All -DocWrap { param($index, $key, $json, $inner) $reply = & $inner $index $key $json; if ($key -eq 'doc-up-realize') { $reply.output = Set-TestLostEntry $reply.output $lostCodes.Top $lostCodes.Entry; $reply.exit_code = 1 }; $reply }).Result
    Assert ($rewritten.aborted -like "*doc-update perdió la respuesta*$($case.Entry)*" -and @(Get-SentAfter $rewritten 'doc-up-realize').Count -eq 0) "P4-14 a reply_lost $($case.Entry) entry under $($case.Top) stops the run: $($rewritten.aborted)"
}

# P4-16: a realized_* refusal of doc-realized (the run record does not say what the session believes it made) stops the
# run: nothing more is sent, the envelope is the step's response. Other doc-realized failures fail only the update.
foreach ($case in @(@{ Code = 'realized_unique_id_duplicate'; Stops = $true }, @{ Code = 'input_too_large'; Stops = $false })) {
    $refusal = $case
    $realizedRefused = Invoke-FakeSequence -All -DocWrap { param($index, $key, $json, $inner) if ($key -eq 'doc-up-elements') { return @{ output = ([ordered]@{ status = 'failed'; code = $refusal.Code; detail = 'element:' + $script:CatalogueDocUpdateDoorId } | ConvertTo-Json -Compress); exit_code = 1; timed_out = $false } }; & $inner $index $key $json }
    $refusedRun = $realizedRefused.Result
    $refusedStep = Get-Step $refusedRun 'doc-up-elements'
    Assert ($null -ne $refusedStep -and !(Get-CatalogueMember $refusedStep 'passed') -and [string](Get-CataloguePath (Get-CatalogueMember $refusedStep 'response') 'code') -eq $case.Code -and $realizedRefused.DocUpdate.Calls.Count -eq 0 -and $null -eq (Get-StepField $refusedRun 'doc-up-realize-plan' 'request')) "P4-16 a doc-realized $($case.Code) fails doc-up-elements and no doc-update is sent: $(Get-CatalogueMember $refusedStep 'reason')"
    if ($case.Stops) {
        Assert ($refusedRun.aborted -like "*doc-realized*$($case.Code)*no se envía nada más*" -and @(Get-SentAfter $refusedRun 'doc-up-elements').Count -eq 0 -and $refusedRun.overall.not_sent -eq $refusedRun.overall.total - [int](Get-CatalogueMember $refusedStep 'index') -and (Format-CatalogueSummary $refusedRun) -like '*DETENIDO*doc-realized*') "P4-16 a realized_* refusal stops the run: $($refusedRun.aborted)"
    }
    else {
        Assert ($null -eq $refusedRun.aborted -and (Get-GroupField $refusedRun 'modificar' 'failed') -eq 0 -and (Get-GroupField $refusedRun 'copia' 'failed') -eq 0) "P4-16 a doc-realized $($case.Code) fails only the update: $($refusedRun.aborted) $(Get-FailedSteps $refusedRun)"
    }
}

# P4-16 review: the doc-realized output changed between doc-up-elements and the doc-update that reads it (one byte):
# the owner invoker (Invoke-CatalogueDocUpdate) re-hashes it against realized_sha256 before copying it and throws, so
# the run stops and nothing reaches doc-update. The throw comes before any process starts (placeholder CLI paths).
$shaRequests = Join-Path $inProcessDirectory ('sha-requests-' + [guid]::NewGuid())
$shaWrap = {
    param($index, $key, $json, $inner)
    if ($key -ne 'doc-up-realize-plan') { return (& $inner $index $key $json) }
    $file = [string](Get-CatalogueMember ($json | ConvertFrom-Json) 'realized_file')
    $bytes = [IO.File]::ReadAllBytes($file)
    $bytes[2] = [byte][char]'E'
    [IO.File]::WriteAllBytes($file, $bytes)
    Invoke-CatalogueDocUpdate -Dotnet 'not-started' -CliDll 'not-started' -PipeName 'not-started' -RequestDirectory $shaRequests -Index $index -Key $key -Json $json -TimeoutSeconds 60
}
$shaRun = Invoke-FakeSequence -All -DocWrap $shaWrap
$shaResult = $shaRun.Result
$shaFolder = Join-Path $shaRequests ('{0:D2}-doc-up-realize-plan.doc-update' -f [int](Get-StepField $shaResult 'doc-up-realize-plan' 'index'))
Assert ($shaResult.aborted -like '*ya no tiene el sha256*' -and $shaRun.DocUpdate.Calls.Count -eq 0 -and @(Get-SentAfter $shaResult 'doc-up-realize-plan').Count -eq 0 -and !(Get-StepField $shaResult 'doc-up-realize-plan' 'passed') -and !(Test-Path -LiteralPath (Join-Path $shaFolder 'realized.json'))) "P4-16 a doc-realized output that changed before doc-update stops the run, nothing sent: $($shaResult.aborted)"
# P4-16 review: an earlier reply that is JSON but not an object ("x") is kept as raw_response with no response, so the
# run record stays one doc-realized reads (response null or an object) and the update still runs.
$stringRun = (Invoke-FakeSequence -All -Wrap { param($index, $key, $json, $inner) if ($key -eq 'wall-arc-conflict') { return @{ output = '"x"'; exit_code = 1; timed_out = $false } }; & $inner $index $key $json }).Result
$stringStep = Get-Step $stringRun 'wall-arc-conflict'
Assert ($null -ne $stringStep -and $null -eq (Get-CatalogueMember $stringStep 'response') -and (Get-CatalogueMember $stringStep 'raw_response') -eq '"x"' -and !(Get-CatalogueMember $stringStep 'passed') -and [string](Get-CatalogueMember $stringStep 'reason') -like '*JSON*') "P4-16 a non-object JSON reply keeps no response, only raw_response: $(Get-CatalogueMember $stringStep 'reason')"
Assert ($null -eq $stringRun.aborted -and (Get-StepField $stringRun 'doc-up-elements' 'passed') -and (Get-GroupField $stringRun 'documentacion' 'failed') -eq 0) "P4-16 after a non-object reply doc-realized still reads the run record: $(Get-StepField $stringRun 'doc-up-elements' 'reason') $($stringRun.aborted)"

# --- P4-17: the default documentation names must not exist yet in the test copy ---
# Between the reviewed dry run (doc-up-realize-plan) and its --execute, three read-only query.elements steps list the
# views (OST_Views, "View Name"), sheets (OST_Sheets, "Sheet Number") and schedules (OST_Schedules, "View Name") of the
# test copy (limit 5000, nothing truncated, the parameter read on every row). The names compared are the ones the
# reviewed plan creates (DocDefaults: "Level 1 Plan", A101, A900, "Door Schedule", "Room Schedule"), ignoring case. A
# name that already exists fails doc-up-realize with doc_update_name_collision naming it, before anything is sent;
# later groups still run. An unreadable listing (truncated, parameter missing: e.g. another Revit language) fails its
# query step and doc-up-realize is not sent either (fail closed).
$nameSpecs = [ordered]@{ 'doc-up-names-views' = @('OST_Views', 'View Name'); 'doc-up-names-sheets' = @('OST_Sheets', 'Sheet Number'); 'doc-up-names-schedules' = @('OST_Schedules', 'View Name') }
foreach ($key in $nameSpecs.Keys) {
    $nameRequest = Get-StepField $full $key 'request'
    Assert ((Get-StepField $full $key 'command') -eq 'query.elements' -and (Get-CataloguePath $nameRequest 'args.category') -eq $nameSpecs[$key][0] -and ((Get-CatalogueList (Get-CatalogueMember $nameRequest 'args') 'parameters') -join '|') -ceq $nameSpecs[$key][1] -and [int](Get-CataloguePath $nameRequest 'args.limit') -eq 5000 -and @((Get-CatalogueMember $nameRequest 'args').PSObject.Properties).Count -eq 3 -and (Get-StepField $full $key 'passed')) "P4-17 $key lists $($nameSpecs[$key][0]) reading '$($nameSpecs[$key][1])' (limit 5000): $(Get-StepField $full $key 'reason')"
}
$plannedNames = $full.picked['doc_up_realize_plan'].Names
Assert ($null -ne $plannedNames -and ($plannedNames['views'] -join '|') -ceq 'Level 1 Plan' -and ($plannedNames['sheets'] -join '|') -ceq 'A101|A900' -and ($plannedNames['schedules'] -join '|') -ceq 'Door Schedule|Room Schedule') "P4-17 the names compared are the ones the reviewed plan creates (DocDefaults): $(if ($plannedNames) { $plannedNames | ConvertTo-Json -Compress })"
Assert (!(Get-Step $full 'doc-up-realize').Contains('code') -and !$full.picked.ContainsKey('doc_up_name_collision')) 'P4-17 a clean run types no collision (no code on doc-up-realize, no picked.doc_up_name_collision)'
Assert ([int](Get-StepField $full 'doc-up-names-sheets' 'index') -gt [int](Get-StepField $full 'doc-up-realize-plan' 'index') -and [int](Get-StepField $full 'doc-up-names-schedules' 'index') + 1 -eq [int](Get-StepField $full 'doc-up-realize' 'index')) 'P4-17 the name queries run after the dry run and right before its --execute'
function Get-TestNameUid([int]$Id) { '0f1e2d3c-4b5a-6978-8796-a5b4c3d2e1f0-{0:x8}' -f (0xd100 + $Id) }
# picked.doc_up_name_collision as sorted "kind|name|unique_id" lines.
function Get-TestCollisionText($Result) {
    $lines = [string[]]@(@($Result.picked['doc_up_name_collision']) | Where-Object { $null -ne $_ } | ForEach-Object { "$($_['kind'])|$($_['name'])|$($_['unique_id'])" })
    [Array]::Sort($lines, [StringComparer]::Ordinal)
    return ($lines -join ',')
}
function New-TestNameRow([int]$Id, [string]$Parameter, $Value) {
    [ordered]@{ id = 90000 + $Id; unique_id = (Get-TestNameUid $Id); category = 'Fake'; built_in_category = $null; level = $null; family = $null; type = $null; type_unique_id = $null
        parameters = @(New-FakeTextParameter $Parameter $null $Value); missing_parameters = @() }
}
# Replaces the rows of a query.elements reply (the test copy already holds these views, sheets or schedules).
function Set-TestNameRows([string]$Output, [object[]]$Rows, [switch]$Truncated) {
    $line = $Output | ConvertFrom-Json
    $line.readback.elements = @($Rows)
    $line.readback.returned = @($Rows).Count
    $line.readback.matched = @($Rows).Count + $(if ($Truncated) { 1 } else { 0 })
    if ($Truncated) { $line.readback.truncated = $true; $line.readback.truncated_reason = 'limit' }
    return ($line | ConvertTo-Json -Depth 20 -Compress)
}
function Invoke-TestNameRun([hashtable]$Rows, [switch]$Truncated) {
    $script:testNameRows = $Rows
    $script:testNameTruncated = [bool]$Truncated
    return Invoke-FakeSequence -All -Wrap { param($index, $key, $json, $inner) $reply = & $inner $index $key $json; if ($script:testNameRows.ContainsKey($key)) { $reply.output = Set-TestNameRows $reply.output $script:testNameRows[$key] -Truncated:$script:testNameTruncated }; $reply }
}
$later = @('diario', 'formas', 'extrusion', 'suelos', 'recintos', 'pdf', 'alzados', 'duplicados', 'detalle', 'columnas', 'llamadas', 'bordes', 'matrices', 'barandas', 'aberturas', 'enlazar', 'platea', 'transformar', 'copia', 'modificar')
foreach ($case in @(
        @{ What = 'a colliding sheet (A900)'; Rows = @{ 'doc-up-names-sheets' = @((New-TestNameRow 1 'Sheet Number' 'A900'), (New-TestNameRow 2 'Sheet Number' 'A1010')) }; Named = @("'A900'"); NotNamed = @('A101', 'A1010', 'Level 1 Plan'); Typed = "sheets|A900|$(Get-TestNameUid 1)" },
        @{ What = 'a view, a sheet and a schedule named like the plan (ignoring case)'; Rows = @{ 'doc-up-names-views' = @((New-TestNameRow 3 'View Name' 'level 1 plan'), (New-TestNameRow 4 'View Name' 'Level 1')); 'doc-up-names-sheets' = @((New-TestNameRow 5 'Sheet Number' 'A101')); 'doc-up-names-schedules' = @((New-TestNameRow 6 'View Name' 'Room Schedule'), (New-TestNameRow 7 'View Name' $null)) }; Named = @("'Level 1 Plan'", "'A101'", "'Room Schedule'"); NotNamed = @('A900', 'Door Schedule'); Typed = "schedules|Room Schedule|$(Get-TestNameUid 6),sheets|A101|$(Get-TestNameUid 5),views|Level 1 Plan|$(Get-TestNameUid 3)" },
        # Review: the add-in checks a new plan view or schedule name against view templates and every ViewSchedule, so
        # both listings count for both kinds.
        @{ What = 'a view template named like the door schedule (views listing)'; Rows = @{ 'doc-up-names-views' = @((New-TestNameRow 13 'View Name' 'Door Schedule')) }; Named = @("'Door Schedule'"); NotNamed = @('Level 1 Plan', 'A101', 'A900', 'Room Schedule'); Typed = "schedules|Door Schedule|$(Get-TestNameUid 13)" },
        @{ What = 'a schedule named like the level plan (schedules listing)'; Rows = @{ 'doc-up-names-schedules' = @((New-TestNameRow 14 'View Name' 'Level 1 Plan')) }; Named = @("'Level 1 Plan'"); NotNamed = @('Door Schedule', 'Room Schedule', 'A101', 'A900'); Typed = "views|Level 1 Plan|$(Get-TestNameUid 14)" })) {
    $collide = Invoke-TestNameRun $case.Rows
    $collideResult = $collide.Result
    $realizeStep = Get-Step $collideResult 'doc-up-realize'
    $collideReason = [string](Get-CatalogueMember $realizeStep 'reason')
    $missingNames = @($case.Named | Where-Object { $collideReason -notlike "*$_*" })
    $extraNames = @($case.NotNamed | Where-Object { $collideReason -like "*'$_'*" })
    Assert ($null -ne $realizeStep -and !$realizeStep.passed -and !$realizeStep.blocked -and $null -eq $realizeStep.request -and $collideReason -like 'no enviado: doc_update_name_collision:*' -and $missingNames.Count -eq 0 -and $extraNames.Count -eq 0) "P4-17 $($case.What): doc-up-realize fails doc_update_name_collision naming exactly them, nothing sent: $collideReason"
    Assert ((Get-CatalogueMember $realizeStep 'code') -ceq 'doc_update_name_collision' -and (Get-TestCollisionText $collideResult) -ceq $case.Typed) "P4-17 $($case.What): the step record carries code doc_update_name_collision and picked.doc_up_name_collision lists kind/name/unique_id: code $(Get-CatalogueMember $realizeStep 'code'), got $(Get-TestCollisionText $collideResult), want $($case.Typed)"
    Assert (@($docUpNames | Where-Object { !(Get-StepField $collideResult $_ 'passed') }).Count -eq 0 -and ($collide.DocUpdate.Calls -join ',') -eq 'doc-up-realize-plan' -and @($collide.Fake.Received | Where-Object { $_ -like 'doc*' }).Count -eq 0 -and $null -eq (Get-StepField $collideResult 'doc-up-move' 'request')) "P4-17 $($case.What): no doc-update --execute and no documentation write reach the add-in: $(@($collide.Fake.Received | Where-Object { $_ -like 'doc*' }) -join ',') calls $($collide.DocUpdate.Calls -join ',')"
    Assert ($null -eq $collideResult.aborted -and (Get-GroupField $collideResult 'documentacion' 'failed') -eq 6 -and @($later | Where-Object { (Get-GroupField $collideResult $_ 'failed') -ne 0 -or (Get-GroupField $collideResult $_ 'not_sent') -ne 0 }).Count -eq 0 -and (Format-CatalogueSummary $collideResult) -like '*resultado: FALLÓ en documentacion') "P4-17 $($case.What): only the update fails, later groups still run: $(Format-CatalogueSummary $collideResult) $(Get-FailedSteps $collideResult)"
}
# Names that only look alike (A1010, Level 1, Door Schedule 2) leave the run as clean as before.
$nearMiss = (Invoke-TestNameRun @{ 'doc-up-names-sheets' = @((New-TestNameRow 8 'Sheet Number' 'A1010')); 'doc-up-names-views' = @((New-TestNameRow 9 'View Name' 'Level 1')); 'doc-up-names-schedules' = @((New-TestNameRow 10 'View Name' 'Door Schedule 2')) }).Result
Assert ($nearMiss.all_passed -and $null -eq $nearMiss.aborted) "P4-17 names that only look alike do not collide: $(Get-FailedSteps $nearMiss)"
# Unreadable listings fail closed: the query step fails and doc-up-realize is not sent.
$missingRow = [ordered]@{ id = 90011; unique_id = '0f1e2d3c-4b5a-6978-8796-a5b4c3d2e1f0-0000d10b'; category = 'Fake'; built_in_category = $null; level = $null; family = $null; type = $null; type_unique_id = $null; parameters = @(); missing_parameters = @('Sheet Number') }
foreach ($case in @(@{ What = 'a sheet without the Sheet Number parameter (another Revit language)'; Rows = @{ 'doc-up-names-sheets' = @($missingRow) }; Truncated = $false; Key = 'doc-up-names-sheets' },
        @{ What = 'a truncated schedule listing'; Rows = @{ 'doc-up-names-schedules' = @((New-TestNameRow 12 'View Name' 'Other')) }; Truncated = $true; Key = 'doc-up-names-schedules' })) {
    $unread = Invoke-TestNameRun $case.Rows -Truncated:$case.Truncated
    $unreadResult = $unread.Result
    $pick = $case.Key.Replace('-', '_')
    Assert (!(Get-StepField $unreadResult $case.Key 'passed') -and $null -eq (Get-StepField $unreadResult 'doc-up-realize' 'request') -and [string](Get-StepField $unreadResult 'doc-up-realize' 'reason') -like "*falta $pick*" -and ($unread.DocUpdate.Calls -join ',') -eq 'doc-up-realize-plan' -and @($unread.Fake.Received | Where-Object { $_ -like 'doc*' }).Count -eq 0 -and $null -eq $unreadResult.aborted -and (Get-GroupField $unreadResult 'modificar' 'failed') -eq 0) "P4-17 $($case.What) fails $($case.Key) and sends no update: $(Get-FailedSteps $unreadResult)"
}
# P4-17 review: a listing longer than one page (limit 5000) is read to its end through next_cursor: each later page is
# the same query.elements with args.cursor and an operation id of its own; a name on a later page still collides.
# Page n of the wrap answers the rows of $script:testPageRows[n-1] (truncated, next_cursor "page-<n+1>", until the last).
function Invoke-TestPagedRun([string]$Key, [object[]]$Pages, [switch]$Endless, [switch]$SameCursor) {
    $script:testPageKey = $Key; $script:testPageRows = $Pages; $script:testPageEndless = [bool]$Endless; $script:testPageSame = [bool]$SameCursor
    $script:testPageSent = [Collections.Generic.List[object]]::new()
    $script:testPageKeys = [Collections.Generic.List[string]]::new()
    return Invoke-FakeSequence -All -Wrap {
        param($index, $key, $json, $inner)
        if ($key -cne $script:testPageKey -and $key -notlike "$($script:testPageKey)-p*") { return (& $inner $index $key $json) }
        $script:testPageSent.Add(($json | ConvertFrom-Json))
        $script:testPageKeys.Add($key)
        $n = $script:testPageSent.Count
        # The fake add-in reads no foreign cursor: it answers the page without it (operation id and args otherwise kept).
        $plain = $json | ConvertFrom-Json
        if ($plain.args.PSObject.Properties['cursor']) { $plain.args.PSObject.Properties.Remove('cursor') }
        $reply = & $inner $index $key ($plain | ConvertTo-Json -Depth 20 -Compress)
        $total = @($script:testPageRows | ForEach-Object { $_ }).Count
        $rows = @($script:testPageRows[[Math]::Min($n, $script:testPageRows.Count) - 1])
        $more = $script:testPageEndless -or $n -lt $script:testPageRows.Count
        $line = $reply.output | ConvertFrom-Json
        $line.readback.elements = $rows
        $line.readback.returned = $rows.Count
        $line.readback.matched = $(if ($script:testPageEndless) { 100000 } else { $total })
        $line.readback.truncated = $more
        $line.readback.truncated_reason = $(if ($more) { 'limit' } else { $null })
        $line.readback.next_cursor = $(if (!$more) { $null } elseif ($script:testPageSame) { 'page-2' } else { "page-$($n + 1)" })
        $reply.output = $line | ConvertTo-Json -Depth 20 -Compress
        $reply
    }
}
$paged = Invoke-TestPagedRun 'doc-up-names-sheets' @(@((New-TestNameRow 20 'Sheet Number' 'A1010'), (New-TestNameRow 21 'Sheet Number' 'B1')), @(, (New-TestNameRow 22 'Sheet Number' 'A900')))
$pagedResult = $paged.Result
$pagedSent = @($script:testPageSent)
# Each page is its own invoker call (the CLI invoker writes one new request file per index and key).
Assert (($script:testPageKeys -join ',') -ceq 'doc-up-names-sheets,doc-up-names-sheets-p2') "P4-17 review: a later page has an invoker key of its own: $($script:testPageKeys -join ',')"
$pagedStep = Get-Step $pagedResult 'doc-up-names-sheets'
# Get-CatalogueList already returns one array (wrapping it in @() would nest it).
$pagedPages = Get-CatalogueList $pagedStep 'pages'
Assert ($pagedSent.Count -eq 2 -and $null -eq (Get-CataloguePath $pagedSent[0] 'args.cursor') -and [string](Get-CataloguePath $pagedSent[1] 'args.cursor') -ceq 'page-2' -and [string]$pagedSent[1].operation_id -cne [string]$pagedSent[0].operation_id -and [string]$pagedSent[1].operation_id -like "$($pagedSent[0].operation_id)-*" -and [string](Get-CataloguePath $pagedSent[1] 'args.category') -ceq 'OST_Sheets' -and ((Get-CatalogueList $pagedSent[1].args 'parameters') -join '|') -ceq 'Sheet Number' -and [int](Get-CataloguePath $pagedSent[1] 'args.limit') -eq 5000) "P4-17 review: a truncated listing is followed through next_cursor (same filter, own operation id): $(($pagedSent | ForEach-Object { "$($_.operation_id) $(Get-CataloguePath $_ 'args.cursor')" }) -join '; ')"
Assert ($null -ne $pagedStep -and $pagedStep.passed -and $pagedPages.Count -eq 1 -and [string](Get-CatalogueMember $pagedPages[0] 'cursor') -ceq 'page-2' -and $pagedSent.Count -eq 2 -and [string](Get-CatalogueMember $pagedPages[0] 'operation_id') -ceq [string]$pagedSent[1].operation_id -and [int](Get-CataloguePath $pagedStep.response 'readback.returned') -eq 3 -and (Get-CataloguePath $pagedStep.response 'readback.truncated') -eq $false) "P4-17 review: the paged listing step passes with every page's rows and records its later pages: $(if ($pagedStep) { $pagedStep.reason })"
Assert ([string](Get-StepField $pagedResult 'doc-up-realize' 'reason') -like 'no enviado: doc_update_name_collision:*' -and (Get-TestCollisionText $pagedResult) -ceq "sheets|A900|$(Get-TestNameUid 22)" -and ($paged.DocUpdate.Calls -join ',') -eq 'doc-up-realize-plan' -and (Get-GroupField $pagedResult 'modificar' 'failed') -eq 0) "P4-17 review: a name on a later page collides: $(Get-StepField $pagedResult 'doc-up-realize' 'reason')"
# A listing that never ends (or repeats its cursor) fails closed, saying it was not read to its end; nothing is sent.
foreach ($case in @(@{ What = 'a listing longer than the session reads'; Same = $false; Like = '*supera*'; Sent = 20 }, @{ What = 'a listing that repeats its cursor'; Same = $true; Like = '*cursor repetido*'; Sent = 2 })) {
    $endless = Invoke-TestPagedRun 'doc-up-names-views' @(, @(, (New-TestNameRow 30 'View Name' 'Other'))) -Endless -SameCursor:$case.Same
    $endlessResult = $endless.Result
    $endlessReason = [string](Get-StepField $endlessResult 'doc-up-names-views' 'reason')
    Assert (@($script:testPageSent).Count -eq $case.Sent -and !(Get-StepField $endlessResult 'doc-up-names-views' 'passed') -and $endlessReason -like $case.Like -and $null -eq (Get-StepField $endlessResult 'doc-up-realize' 'request') -and ($endless.DocUpdate.Calls -join ',') -eq 'doc-up-realize-plan' -and $null -eq $endlessResult.aborted -and (Get-GroupField $endlessResult 'modificar' 'failed') -eq 0) "P4-17 review: $($case.What) fails closed ($(@($script:testPageSent).Count) pages sent): $endlessReason"
}
# P4-17 review: a create of the reviewed plan without its name (view.create_plan name, sheet.create number,
# schedule.create name) cannot be checked: doc-up-realize is refused with its own code, nothing sent, later groups run.
foreach ($case in @(@{ Command = 'view.create_plan'; Member = 'name' }, @{ Command = 'sheet.create'; Member = 'number' }, @{ Command = 'schedule.create'; Member = 'name' })) {
    $script:testUnnamed = $case
    $unnamed = Invoke-FakeSequence -All -DocWrap {
        param($index, $key, $json, $inner)
        $reply = & $inner $index $key $json
        if ($key -ne 'doc-up-realize-plan') { return $reply }
        $line = $reply.output | ConvertFrom-Json
        $plan = [IO.File]::ReadAllText([string]$line.output) | ConvertFrom-Json
        $target = @($plan.Replacement.Commands.Steps | Where-Object { $_.Command -eq $script:testUnnamed.Command }) | Select-Object -First 1
        $stepArgs = $target.ArgsJson | ConvertFrom-Json
        $stepArgs.PSObject.Properties.Remove($script:testUnnamed.Member)
        $target.ArgsJson = $stepArgs | ConvertTo-Json -Depth 20 -Compress
        $bytes = [Text.UTF8Encoding]::new($false).GetBytes(($plan | ConvertTo-Json -Depth 64 -Compress))
        [IO.File]::WriteAllBytes([string]$line.output, $bytes)
        $line.sha256 = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($bytes)).ToLowerInvariant()
        $line.bytes = $bytes.Length
        $reply.output = $line | ConvertTo-Json -Depth 20 -Compress
        $reply
    }
    $unnamedResult = $unnamed.Result
    $unnamedStep = Get-Step $unnamedResult 'doc-up-realize'
    $unnamedReason = [string](Get-CatalogueMember $unnamedStep 'reason')
    Assert ((Get-StepField $unnamedResult 'doc-up-realize-plan' 'passed') -and $null -ne $unnamedStep -and !$unnamedStep.passed -and $null -eq $unnamedStep.request -and $unnamedReason -like 'no enviado: doc_update_plan_unnamed:*' -and $unnamedReason -like "*$($case.Command)*" -and (Get-CatalogueMember $unnamedStep 'code') -ceq 'doc_update_plan_unnamed' -and !$unnamedResult.picked.ContainsKey('doc_up_name_collision')) "P4-17 review: a $($case.Command) without its $($case.Member) refuses doc-up-realize with doc_update_plan_unnamed: code $(Get-CatalogueMember $unnamedStep 'code'), $unnamedReason $(Get-FailedSteps $unnamedResult)"
    Assert (($unnamed.DocUpdate.Calls -join ',') -eq 'doc-up-realize-plan' -and @($unnamed.Fake.Received | Where-Object { $_ -like 'doc*' }).Count -eq 0 -and $null -eq $unnamedResult.aborted -and (Get-GroupField $unnamedResult 'documentacion' 'failed') -eq 6 -and @($later | Where-Object { (Get-GroupField $unnamedResult $_ 'failed') -ne 0 -or (Get-GroupField $unnamedResult $_ 'not_sent') -ne 0 }).Count -eq 0) "P4-17 review: a $($case.Command) without its $($case.Member): nothing sent, later groups still run: $(Format-CatalogueSummary $unnamedResult) $(Get-FailedSteps $unnamedResult)"
}

$noDoc = (Invoke-FakeSequence -All -NoDocUpdate).Result
$noDocSent = @($noDoc.steps | Where-Object { $_.key -in $docUpExpected -and $_.key -notin 'doc-up-wall', 'doc-up-door' -and $null -ne $_.request })
# P4-16: doc-up-elements is the first step that needs the channel; the doc-update calls then lack its map.
Assert ([string](Get-StepField $noDoc 'doc-up-realize-plan' 'reason') -like '*falta doc_up_elements*' -and $noDocSent.Count -eq 0 -and $null -eq $noDoc.aborted -and (Get-GroupField $noDoc 'documentacion' 'failed') -eq 11 -and [string](Get-StepField $noDoc 'doc-up-names-sheets' 'reason') -like '*falta doc_up_realize_plan*' -and [string](Get-StepField $noDoc 'doc-up-elements' 'reason') -like '*falta el canal doc-update*' -and (Get-GroupField $noDoc 'modificar' 'failed') -eq 0) "P4-14 without a doc-update channel none of the update is sent and later groups run: $(Get-FailedSteps $noDoc)"
# Review B1: the owner session passes the doc-update invoker (CLI doc-update on the child's pipe, its requests in the run
# folder, an --execute-sized timeout of its own) to Invoke-CatalogueSequence, and its announcement names the update.
$sessionText = [IO.File]::ReadAllText((Join-Path $root 'scripts/owner-native-session.ps1'))
$sessionCall = [regex]::Match($sessionText, '\$sequence = Invoke-CatalogueSequence [^\r\n]*').Value
$sessionDocInvoker = [regex]::Match($sessionText, '\$catalogueDocUpdate = \{[^\r\n]*\}').Value
Assert ($sessionCall -match '-InvokeDocUpdate \$catalogueDocUpdate\b' -and $sessionDocInvoker -match '\bInvoke-CatalogueDocUpdate -Dotnet \$dotnet -CliDll \$cli -PipeName \$boot\.pipeName -RequestDirectory \$catalogueRequests -Index \$index -Key \$key -Json \$json -TimeoutSeconds \$DocUpdateTimeoutSeconds\b' -and $sessionText -match '\[ValidateRange\(\d+, *3600\)\]\[int\]\$DocUpdateTimeoutSeconds = 3600' -and $sessionText -notmatch 'corte, etiqueta y cota obsoletos' -and $sessionText -match 'doc-update') "P4-14: the owner session wires -InvokeDocUpdate with its own timeout: $sessionCall | $sessionDocInvoker"

} finally {
    if ([IO.Path]::GetFileName($inProcessTree).StartsWith('bim-catalogue-session-', [StringComparison]::Ordinal) -and $inProcessTree.StartsWith([IO.Path]::GetFullPath([IO.Path]::GetTempPath()), [StringComparison]::Ordinal)) { Remove-Item -LiteralPath $inProcessTree -Recurse -Force -ErrorAction SilentlyContinue }
}
# P9-74: the in-process run annotates nothing: the real-CLI run repeats these checks and annotates their notices.
if (!$Dotnet -and !$CliDll) {
    foreach ($line in $testNotices) { Write-Host "notice (annotated by the real-CLI run): $line" }
    Assert ($testAnnotated.Count -eq 0) ("P9-74: the in-process run writes no ::notice annotation (the real-CLI run" +
        " annotates them): $($testAnnotated.Count) written: $($testAnnotated -join ' | ')")
}
if ($failures.Count -and ($Dotnet -or $CliDll)) { Write-TestNoticesOrdered }
if ($failures.Count -and $env:GITHUB_ACTIONS) { '::error title=catalogue session::' + ((@($failures | Select-Object -First 12) | ForEach-Object { $_ -replace '[\r\n]+', ' ' }) -join '%0A') }
if ($failures.Count) { throw ("catalogue session unit checks failed:`n" + ($failures -join "`n")) }
'PASS catalogue session: envelopes, picking, 17-step v1 sequence, one-run groups (all pass, failing group, lost pipe), P1-11 groups (direct shapes, extrusion roofs, move/copy/rotate/mirror, save_copy), P1-14 save_as and the P4-14 doc-update documentation update against the Core contracts and fault detection (in-process fake executor)'

# --- Real CLI and a fake add-in pipe ---
if (!$Dotnet -and !$CliDll) { 'NOTE real CLI pass skipped: run with -Dotnet and -CliDll'; return }
Invoke-TestRealCliBody $failures 'catalogue session CLI' {
# P9-76: the real-CLI run (not indented, to keep its lines as they were) runs inside this body, so the buffered
# notices are written even when something in it throws.
# P9-76 plant: a throw in a body run by Invoke-TestNoticesFinally still runs its notice write, and the throw goes on.
$p976Written = [Collections.Generic.List[string]]::new()
$p976Threw = ''
try {
    Invoke-TestNoticesFinally { $p976Written.Add('body'); throw 'P9-76 planted throw' } { $p976Written.Add('written') }
} catch { $p976Threw = $_.Exception.Message }
Assert ($p976Threw -ceq 'P9-76 planted throw' -and ($p976Written -join ',') -ceq 'body,written') ("P9-76: a throw" +
    " planted in an Invoke-TestNoticesFinally body still writes the notices, then is rethrown: threw '$p976Threw'," +
    " ran '$($p976Written -join ',')'")
# P9-76: the real-CLI run is that body: the line after the skip line opens it, and its close comes after the real-CLI
# run's own finally (Exit-TestOwnerRoot); no bare notice-write line is left after it.
$p976Self = [IO.File]::ReadAllLines($PSCommandPath)
$p976Skip = -1; $p976Close = -1; $p976Exit = -1; $p976Bare = 0
for ($i = 0; $i -lt $p976Self.Count; $i++) {
    if ($p976Self[$i] -clike "if (!`$Dotnet -and !`$CliDll) { 'NOTE real CLI pass skipped*") { $p976Skip = $i }
    if ($p976Self[$i] -clike '} # P9-76: end of the real-CLI Invoke-TestNoticesFinally body*') { $p976Close = $i }
    if ($p976Self[$i] -clike ('*Exit-TestOwner' + 'Root $ownerFileCreated *')) { $p976Exit = $i }
    if ($p976Self[$i].Trim() -ceq ('Write-TestNotices' + 'Ordered')) { $p976Bare++ }
}
# P9-78: the body is opened by Invoke-TestRealCliBody (which runs it through Invoke-TestNoticesFinally).
$p976Open = $p976Skip -ge 0 -and $p976Self[$p976Skip + 1] -ceq "Invoke-TestRealCliBody `$failures 'catalogue session CLI' {"
Assert ($p976Open -and $p976Exit -gt $p976Skip -and $p976Close -gt $p976Exit -and $p976Bare -eq 0) ("P9-76: the" +
    " real-CLI run is the Invoke-TestNoticesFinally body: opened after the skip line $p976Open, skip line" +
    " $($p976Skip + 1), owner-file restore line $($p976Exit + 1), close line $($p976Close + 1), bare writes $p976Bare")
# P9-76 plant: a raw ::notice write is found; one through Add-TestNotice or in a comment is not; this script has none.
$p976Raw = 'notice title=P9-76 plant::raw'
$p976RawText = "    Write-Host `"::$p976Raw`"`n    Add-TestNotice `"::$p976Raw`"`n    # Write-Host `"::$p976Raw`"`n" +
    "    Write-Host '::$p976Raw'`n    Write-Host -Object `"::$p976Raw`"`n    Write-Host (`"::$p976Raw`")"
$p976Found = @(Find-TestRawNotices $p976RawText)
$p976Own = @(Find-TestRawNotices ($p976Self -join "`n"))
# P9-76 review: the -Object and parenthesised forms are planted too.
Assert ($p976Found.Count -eq 4 -and $p976Found[0] -ceq "    Write-Host `"::$p976Raw`"" -and
    $p976Found[2] -ceq "    Write-Host -Object `"::$p976Raw`"" -and $p976Found[3] -ceq "    Write-Host (`"::$p976Raw`")" -and
    $p976Own.Count -eq 0) ("P9-76:" +
    " a raw Write-Host ::notice outside Add-TestNotice is found (planted, 4 of 6 lines) and this script has none:" +
    " planted '$($p976Found -join ' | ')', own '$($p976Own -join ' | ')'")
# P9-78 plant: a bare '::notice' string statement (pipeline output) is found: at the line's start, after { and after
# return; an assignment, a comparison and a comment are not.
$p978Raw = 'notice title=P9-78 plant::bare'
$p978RawText = "    '::$p978Raw'`n    `"::$p978Raw`"`n    if (`$x) { '::$p978Raw' }`n    `$v = '::$p978Raw'`n" +
    "    Assert (`$v -clike '::$p978Raw')`n    # '::$p978Raw'`n    return `"::$p978Raw`""
$p978Found = @(Find-TestRawNotices $p978RawText)
$p978Own = @(Find-TestRawNotices ($p976Self -join "`n"))
Assert ($p978Found.Count -eq 4 -and $p978Found[0] -ceq "    '::$p978Raw'" -and $p978Found[1] -ceq "    `"::$p978Raw`"" -and
    $p978Found[2] -ceq "    if (`$x) { '::$p978Raw' }" -and $p978Found[3] -ceq "    return `"::$p978Raw`"" -and $p978Own.Count -eq 0) ("P9-78:" +
    " a bare '::notice' string statement is found (planted, 4 of 7 lines) and this script has none: planted" +
    " '$($p978Found -join ' | ')', own '$($p978Own -join ' | ')'")
# P9-78 plant: a throw in a body run by Invoke-TestRealCliBody still writes the notices, then the ::error summary
# with the throw first and the earlier failures after it, then goes on.
$p978Failures = [Collections.Generic.List[string]]::new()
$p978Failures.Add('P9-78 earlier failure')
$p978Lines = [Collections.Generic.List[string]]::new()
$p978Threw = ''
try {
    Invoke-TestRealCliBody $p978Failures 'catalogue session CLI' { throw 'P9-78 planted throw' } { $p978Lines.Add('notices') } { param($line) $p978Lines.Add($line) }
} catch { $p978Threw = $_.Exception.Message }
$p978Want = '::error title=catalogue session CLI::P9-78: the real-CLI run threw: P9-78 planted throw%0AP9-78 earlier failure'
Assert ($p978Threw -ceq 'P9-78 planted throw' -and $p978Lines.Count -eq 2 -and $p978Lines[0] -ceq 'notices' -and
    $p978Lines[1] -ceq $p978Want -and (Get-TestFailureSummary 'catalogue session CLI' @('a', "b`nc")) -ceq '::error title=catalogue session CLI::a%0Ab c') ("P9-78:" +
    " a throw planted in an Invoke-TestRealCliBody body writes the notices, then the ::error summary, then is rethrown:" +
    " threw '$p978Threw', wrote '$($p978Lines -join ' || ')'")
# P9-76 plant: a notice-printing gate (tests/cli) moved ahead of catalogue-session-cli is found; one after it is not.
$p976Plant = "Invoke-EvidenceCommand cli-inputs `$Dotnet @('run','--project',`"`$root/tests/cli`")`n" +
    "Invoke-EvidenceCommand catalogue-session-cli `$pwsh @()`n" +
    "Invoke-EvidenceCommand mcp-contract `$Dotnet @('run','--project',`"`$root/tests/mcp`")"
$p976Ahead = Get-TestNoticeGatesBefore $p976Plant 'catalogue-session-cli' $root $PSCommandPath
Assert ($p976Ahead.Found -and $p976Ahead.Printing.Count -ge 1 -and @($p976Ahead.Printing | Where-Object { $_ -notlike "*tests?cli?*" }).Count -eq 0) ("P9-76: a" +
    " notice-printing gate planted ahead of catalogue-session-cli is found: found $($p976Ahead.Found), printing" +
    " '$($p976Ahead.Printing -join ' | ')'")
$runDirectory = Join-Path $root ('.bim/native-runs/catalogue-test-' + [guid]::NewGuid())
$work = Join-Path $runDirectory 'work'
New-Item -ItemType Directory -Force $work | Out-Null
$document = Join-Path $runDirectory 'BIM-Agentic-Test.rvt'
[IO.File]::WriteAllBytes($document, [byte[]]@())
$pipeName = 'bim-agentic-os-2025-' + (Get-Random -Minimum 100000 -Maximum 999999)
$ownerFileCreated = Enter-TestOwnerRoot $enabledRootsFile $testOwnerText
$ready = Join-Path $work 'ready.txt'
$log = Join-Path $work 'received.txt'
# .NET pipes on Unix are sockets under the temp directory; keep that path short (108-byte limit) for both processes.
$savedTmp = $env:TMPDIR
if (!$IsWindows) { $env:TMPDIR = '/tmp' }
$server = $null
try {
    $pwsh = (Get-Process -Id $PID).Path
    $start = [Diagnostics.ProcessStartInfo]::new($pwsh)
    # Request budget: the catalogue sequence and the P1-15 checks send well under 1000 requests; the P1-19 stress sends
    # one request per wall per run, and the catalogue leaves about 11 walls (asserted <= $stressPagesPerRun below).
    $stressRuns = 200
    $stressPagesPerRun = 20
    $serverBudget = 1000 + $stressRuns * $stressPagesPerRun
    foreach ($argument in @('-NoProfile', '-File', "$PSScriptRoot/fake-revit-command-pipe.ps1", '-PipeName', $pipeName, '-DocumentUid', $documentUid, '-ReadyFile', $ready, '-LogFile', $log, '-MaxRequests', [string]$serverBudget, '-TimeoutSeconds', '900')) { $start.ArgumentList.Add($argument) }
    $start.UseShellExecute = $false
    $start.RedirectStandardOutput = $true
    $start.RedirectStandardError = $true
    $server = [Diagnostics.Process]::Start($start)
    $serverOut = $server.StandardOutput.ReadToEndAsync()
    $serverErr = $server.StandardError.ReadToEndAsync()
    $deadline = [DateTime]::UtcNow.AddSeconds(60)
    while (!(Test-Path -LiteralPath $ready) -and [DateTime]::UtcNow -lt $deadline -and !$server.HasExited) { Start-Sleep -Milliseconds 100 }
    if (!(Test-Path -LiteralPath $ready)) { throw "fake pipe server did not start: $(if ($server.HasExited) { $serverErr.GetAwaiter().GetResult() })" }
    $requests = Join-Path $work 'requests'
    $invoke = { param($index, $key, $json) Invoke-CatalogueCli -Dotnet $Dotnet -CliDll $CliDll -PipeName $pipeName -RequestDirectory $requests -Index $index -Key $key -Json $json -TimeoutSeconds 60 }
    $invokeWire = { param($index, $key, $line) Invoke-CatalogueWire -PipeName $pipeName -Line $line -RequestDirectory $requests -Index $index -Key $key -TimeoutSeconds 60 }
    $invokeDocUpdate = { param($index, $key, $json) Invoke-CatalogueDocUpdate -Dotnet $Dotnet -CliDll $CliDll -PipeName $pipeName -RequestDirectory $requests -Index $index -Key $key -Json $json -TimeoutSeconds 120 }
    $real = Invoke-CatalogueSequence -Stamp $stamp -Run 7 -DocumentPath ([IO.Path]::GetFullPath($document)) -DocumentUid $documentUid -Invoke $invoke -InvokeWire $invokeWire -InvokeDocUpdate $invokeDocUpdate
    $notes = ($real.steps | Where-Object { !$_.passed } | ForEach-Object { "[$($_.group)] $($_.key): $($_.reason) $($_.raw_response)" }) -join '; '
    # P1-14: document.save_as takes only a Windows drive path (C:\...\Name.rvt, RevitSaveAsGuard.PathProblem). On
    # Windows (core-windows) the whole one-run passes through the real CLI; elsewhere the CLI refuses both save_as
    # targets as args_invalid path_relative before the pipe, so exactly these five steps fail and nothing else.
    $asKeys = @('c-as-outside', 'c-as-save', 'c-as-save-again', 'c-as-levels-new', 'c-as-levels-previous')
    $realAsSave = [IO.Path]::Combine([IO.Path]::GetDirectoryName([IO.Path]::GetFullPath($document)), "BIM-Agentic-Test-c04-$stamp-r7-guardado.rvt")
    # S3: an existing owner file that lists no usable owner folder makes c-as-outside blocked (expected, reported), not failed.
    $ownerBlocked = $null -eq (Get-CatalogueOwnerRoot ([IO.Path]::GetFullPath($document)))
    if ($ownerBlocked) {
        $outsideStep = Get-Step $real 'c-as-outside'
        Assert ($outsideStep.blocked -and $null -eq $outsideStep.request -and [string]$outsideStep.reason -like '*revit-enabled-roots.txt*') "with no usable owner folder c-as-outside is blocked: $($outsideStep.reason)"
        'NOTE c-as-outside blocked as expected: the existing .bim/revit-enabled-roots.txt lists no owner folder outside .bim/native-runs'
    }
    $blockedKeys = @($real.steps | Where-Object { $_.blocked } | ForEach-Object { $_.key })
    Assert (($blockedKeys -join ',') -eq $(if ($ownerBlocked) { 'c-as-outside' } else { '' })) "real CLI blocked steps: $($blockedKeys -join ',')"
    if ($IsWindows) {
        Assert ($real.counts.passed -eq 17 -and $real.overall.failed -eq 0 -and $null -eq $real.aborted -and ($real.all_passed -or $ownerBlocked)) "real CLI one-run: $(Format-CatalogueSummary $real) $notes"
        Assert ((Test-Path -LiteralPath $realAsSave -PathType Leaf) -and [string](Get-CataloguePath (Get-StepField $real 'c-as-save-again' 'response') 'detail') -like 'target_exists:*' -and ($ownerBlocked -or [string](Get-CataloguePath (Get-StepField $real 'c-as-outside' 'response') 'detail') -like 'outside_copies_root:*') -and $real.picked['document_path'] -eq $realAsSave) "the real CLI saves as the new file, refuses the repeat (target_exists) and the owner-folder target (outside_copies_root): $notes"
    }
    else {
        $unexpected = @($real.steps | Where-Object { !$_.passed -and $_.key -notin $asKeys })
        Assert ($real.counts.passed -eq 17 -and $unexpected.Count -eq 0 -and $null -eq $real.aborted) "real CLI one-run outside the save_as steps: $(Format-CatalogueSummary $real) $notes"
        foreach ($key in @(@('c-as-outside', 'c-as-save') | Where-Object { !$ownerBlocked -or $_ -ne 'c-as-outside' })) {
            $refusedReply = Get-StepField $real $key 'response'
            Assert ([string](Get-CatalogueMember $refusedReply 'code') -eq 'args_invalid' -and [string](Get-CatalogueMember $refusedReply 'field') -eq 'args.path' -and [string](Get-CatalogueMember $refusedReply 'detail') -like 'path_relative:*') "off Windows the real CLI refuses the $key POSIX target as path_relative: $(Get-StepField $real $key 'reason')"
        }
        Assert (@($real.steps | Where-Object { $_.key -in $asKeys -and $_.passed }).Count -eq 0 -and $real.picked['document_switched_by'] -eq 'c-save' -and !(Test-Path -LiteralPath $realAsSave) -and (Format-CatalogueSummary $real) -like '*resultado: FALLÓ en copia*') "off Windows no save_as passes or switches the document: $(Format-CatalogueSummary $real)"
    }
    # P1-18: the session's record writer on the real-CLI run: on Windows the save_as file and its sha256 (= the file on
    # disk) next to copy_path; off Windows c-as-save is refused path_relative, so both are null.
    if ($sessionWriterMatch.Success) {
        $realRecord = Get-TestRunRecord $real ([IO.Path]::GetFullPath($document)) $work
        if ($IsWindows) {
            $realDiskSha = if (Test-Path -LiteralPath $realAsSave -PathType Leaf) { Get-CatalogueFileSha256 $realAsSave } else { $null }
            Assert ((Test-SaveAsMembersFollowCopy $realRecord.Names) -and [string]$realRecord.SaveAsPath -ceq $realAsSave -and $null -ne $realDiskSha -and [string]$realRecord.SaveAsSha -ceq $realDiskSha) "P1-18: the real-CLI run record names the save_as file and its sha256: $($realRecord.Names -join ',') $($realRecord.SaveAsPath) $($realRecord.SaveAsSha) disk=$realDiskSha"
        }
        else {
            Assert ((Test-SaveAsMembersFollowCopy $realRecord.Names) -and $null -eq $realRecord.SaveAsPath -and $null -eq $realRecord.SaveAsSha -and $null -ne $realRecord.CopyPath) "P1-18: off Windows the real-CLI run record keeps save_as_path and save_as_sha256 null: $($realRecord.Names -join ',') $($realRecord.SaveAsPath) $($realRecord.SaveAsSha)"
        }
    }
    # P9-39: through the real CLI and the fake add-in pipe, the slab edge reply edges carry index_note, null beside each
    # found index (b-edge-index 1 edge, b-edge-lines 2): the member survives the CLI, not only the fake's source.
    foreach ($p939Case in @(@{ Key = 'b-edge-index'; Count = 1 }, @{ Key = 'b-edge-lines'; Count = 2 })) {
        $p939Problems = @(Get-SlabEdgeNoteProblems (Get-StepField $real $p939Case.Key 'response') $p939Case.Count)
        Assert ((Get-StepField $real $p939Case.Key 'passed') -eq $true -and $p939Problems.Count -eq 0) "P9-39: through the real CLI the $($p939Case.Key) reply edges carry index_note, null beside their index: $($p939Problems -join '; ') $(Get-StepField $real $p939Case.Key 'reason')"
    }
    $received = @(Get-Content -LiteralPath $log -ErrorAction SilentlyContinue)
    $invalid = ($real.steps | Where-Object { $_.key -eq 'invalid-arc' }).operation_id
    $realUp = @($real.steps | Where-Object { $_.key -like 'doc-up-*' })
    # P4-14: the update passes through the real doc-update verb. Its own requests reach the pipe under the CLI's
    # operation ids: 4 dry runs (two passes, in the update's dry run and again in its --execute), then exactly the 11
    # writes its two reports list (9 creates, then 1 delete and 1 create), each once. Every catalogue step reaches it too.
    $realUpCatalogue = @($realUp | Where-Object { $_.command -notin 'doc-update', 'doc-realized' })
    Assert ($realUp.Count -eq 13 -and @($realUp | Where-Object { !$_.passed }).Count -eq 0 -and @($realUpCatalogue | Where-Object { $received -notcontains $_.operation_id }).Count -eq 0) "P4-14: the documentation update passes through the real CLI: $(@($realUp | Where-Object { !$_.passed } | ForEach-Object { "$($_.key): $($_.reason) $($_.raw_response)" }) -join '; ')"
    # P4-17: through the real CLI too, the names compared are the ones its reviewed plan creates (DocDefaults).
    $realNames = $real.picked['doc_up_realize_plan']
    Assert ($null -ne $realNames -and ($realNames.Names['views'] -join '|') -ceq 'Level 1 Plan' -and ($realNames.Names['sheets'] -join '|') -ceq 'A101|A900' -and ($realNames.Names['schedules'] -join '|') -ceq 'Door Schedule|Room Schedule' -and !$real.picked.ContainsKey('doc_up_name_collision')) "P4-17 real CLI: the plan names are Level 1 Plan / A101,A900 / Door Schedule,Room Schedule: $(if ($realNames) { $realNames.Names | ConvertTo-Json -Compress })"
    $docLines = @($received | Where-Object { $_ -match '\Adoc(dry|del|new)\.' })
    $reportIds = [string[]]@(foreach ($key in 'doc-up-realize', 'doc-up-update') { Get-CatalogueList (Get-StepField $real $key 'response') 'report' | ForEach-Object { $_ } | ForEach-Object { [string](Get-CatalogueMember $_ 'operation_id') } })
    $writeLines = [string[]]@($docLines | Where-Object { $_ -notlike 'docdry.*' })
    [Array]::Sort($reportIds, [StringComparer]::Ordinal)
    [Array]::Sort($writeLines, [StringComparer]::Ordinal)
    Assert (@($docLines | Where-Object { $_ -like 'docdry.*' }).Count -eq 4 -and $reportIds.Count -eq 11 -and ($writeLines -join ',') -ceq ($reportIds -join ',')) "P4-14: the pipe got 4 dry runs and each reported write once: $($docLines -join ',')"
    # The run folder keeps, per doc-update step, its request, inputs, plan file and the CLI's line (the per-step report).
    foreach ($key in $docUpCalls) {
        $step = Get-Step $real $key
        $folder = Join-Path $requests ('{0:D2}-{1}.doc-update' -f [int]$step.index, $key)
        $reportFile = Join-Path $folder 'report.json'
        $kept = $null
        try { $kept = [IO.File]::ReadAllText($reportFile) | ConvertFrom-Json } catch { $kept = $null }
        $files = @('before.json', 'after.json', 'realized.json', 'bindings.json', 'plan.json', 'stderr.txt' | Where-Object { !(Test-Path -LiteralPath (Join-Path $folder $_) -PathType Leaf) })
        Assert ($null -ne $kept -and (ConvertTo-Json -InputObject $kept -Depth 20 -Compress) -ceq (ConvertTo-Json -InputObject $step.response -Depth 20 -Compress) -and $files.Count -eq 0 -and [IO.Path]::GetFullPath([string]$step.response.output) -eq [IO.Path]::GetFullPath((Join-Path $folder 'plan.json'))) "P4-14 $key keeps its inputs, plan and report in the run folder ($folder): missing $($files -join ',')"
    }
    # P4-16: doc-up-elements ran the real doc-realized verb on this run's own record (every earlier step) and the run
    # folder keeps its request, inputs, output and line; both first doc-update calls read byte-for-byte that output.
    $realElements = Get-Step $real 'doc-up-elements'
    $realElementsIndex = [int](Get-CatalogueMember $realElements 'index')
    $realizedFolder = Join-Path $requests ('{0:D2}-doc-up-elements.doc-realized' -f $realElementsIndex)
    Assert ([string](Get-CataloguePath $realElements 'request.record_file') -and [IO.Path]::GetFullPath([string](Get-CataloguePath $realElements 'request.record_file')) -eq [IO.Path]::GetFullPath((Join-Path $realizedFolder 'record.json')) -and $null -eq (Get-CataloguePath $realElements 'request.record')) "P4-16 the doc-up-elements step names the record file the invoker kept, not the record: $(Get-CataloguePath $realElements 'request.record_file')"
    $realizedMissing = @('record.json', 'fixture.json', 'assignments.json', 'realized.json', 'report.json', 'stderr.txt' | Where-Object { !(Test-Path -LiteralPath (Join-Path $realizedFolder $_) -PathType Leaf) })
    Assert ($realizedMissing.Count -eq 0) "P4-16 doc-up-elements keeps its record, fixture, assignments, output, line and stderr in the run folder ($realizedFolder): missing $($realizedMissing -join ',')"
    if ($realizedMissing.Count -eq 0) {
        $realizedKept = [IO.File]::ReadAllText((Join-Path $realizedFolder 'report.json')) | ConvertFrom-Json
        $realizedOutput = [IO.File]::ReadAllBytes((Join-Path $realizedFolder 'realized.json'))
        $realRecord = [IO.File]::ReadAllText((Join-Path $realizedFolder 'record.json')) | ConvertFrom-Json
        $realElementsText = Get-CatalogueMapText ([ordered]@{ ('element:' + $script:CatalogueDocUpdateWallId) = (Get-CatalogueFirstCreated (Get-StepField $real 'doc-up-wall' 'response')); ('element:' + $script:CatalogueDocUpdateDoorId) = (Get-CatalogueFirstCreated (Get-StepField $real 'doc-up-door' 'response')) })
        $keptOutput = [string](Get-CatalogueMember $realizedKept 'output')
        Assert ((Get-CatalogueMember $realElements 'passed') -and (ConvertTo-Json -InputObject $realizedKept -Depth 20 -Compress) -ceq (ConvertTo-Json -InputObject (Get-CatalogueMember $realElements 'response') -Depth 20 -Compress) -and $keptOutput -and [IO.Path]::GetFullPath($keptOutput) -eq [IO.Path]::GetFullPath((Join-Path $realizedFolder 'realized.json')) -and [int](Get-CatalogueMember $realizedKept 'entries') -eq 2 -and [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($realizedOutput)) -eq [string](Get-CatalogueMember $realizedKept 'sha256')) "P4-16 the real doc-realized line is the step's response and names its output: $(Get-CatalogueMember $realElements 'reason') $(Get-CatalogueMember $realElements 'raw_response')"
        Assert ((Get-CatalogueMapText ([Text.UTF8Encoding]::new($false).GetString($realizedOutput) | ConvertFrom-Json)) -eq $realElementsText -and (Get-CatalogueList $realRecord 'steps').Count -eq $realElementsIndex - 1 -and [string](Get-CatalogueMember $realRecord 'document_unique_id') -eq $documentUid) "P4-16 the real doc-realized map is the wall and door the run made, from a record of the $($realElementsIndex - 1) earlier steps"
        foreach ($key in 'doc-up-realize-plan', 'doc-up-realize') {
            $fed = Join-Path $requests ('{0:D2}-{1}.doc-update/realized.json' -f [int](Get-StepField $real $key 'index'), $key)
            $fedBytes = if (Test-Path -LiteralPath $fed -PathType Leaf) { [IO.File]::ReadAllBytes($fed) } else { [byte[]]@() }
            Assert ($fedBytes.Length -gt 0 -and [Convert]::ToBase64String($fedBytes) -ceq [Convert]::ToBase64String($realizedOutput)) "P4-16 $key feeds doc-update --realized byte-for-byte the doc-realized output ($fed)"
        }
    }
    # P4-16 through the real verb: a run whose record realizes two sources from one step (the door assigned to the
    # wall's step, as a replayed retry would report it) is refused realized_unique_id_duplicate; the run stops there and
    # the envelope is kept in the run folder (report.json), with no realized.json. In-process fake add-in, real CLI.
    $tamperRequests = Join-Path $work 'requests-realized-refused'
    # The wrap changes the request after the sequence recorded its stub: the step's recorded assignments are the
    # session's, the CLI got the tampered ones (kept in the run folder as assignments.json).
    $tamperWrap = {
        param($index, $key, $json, $inner)
        if ($key -ne 'doc-up-elements') { return (& $inner $index $key $json) }
        $tampered = $json | ConvertFrom-Json
        $tampered.assignments.('element:' + $script:CatalogueDocUpdateDoorId) = 'doc-up-wall'
        Invoke-CatalogueDocUpdate -Dotnet $Dotnet -CliDll $CliDll -PipeName $pipeName -RequestDirectory $tamperRequests -Index $index -Key $key -Json ($tampered | ConvertTo-Json -Depth 64 -Compress) -TimeoutSeconds 120
    }
    # The in-process tree was removed when the in-process checks ended: the fake sequence gets its test document back.
    New-Item -ItemType Directory -Force $inProcessDirectory | Out-Null
    [IO.File]::WriteAllBytes($documentPath, [byte[]]@())
    $tamperRun = Invoke-FakeSequence -All -DocWrap $tamperWrap
    $tamperResult = $tamperRun.Result
    $tamperStep = Get-Step $tamperResult 'doc-up-elements'
    $tamperFolder = Join-Path $tamperRequests ('{0:D2}-doc-up-elements.doc-realized' -f [int](Get-CatalogueMember $tamperStep 'index'))
    $tamperKept = $null
    try { $tamperKept = [IO.File]::ReadAllText((Join-Path $tamperFolder 'report.json')) | ConvertFrom-Json } catch { $tamperKept = $null }
    Assert ([string](Get-CatalogueMember $tamperKept 'code') -eq 'realized_unique_id_duplicate' -and [string](Get-CatalogueMember $tamperKept 'status') -eq 'failed' -and (ConvertTo-Json -InputObject $tamperKept -Depth 20 -Compress) -ceq (ConvertTo-Json -InputObject (Get-CatalogueMember $tamperStep 'response') -Depth 20 -Compress) -and !(Test-Path -LiteralPath (Join-Path $tamperFolder 'realized.json'))) "P4-16 the real doc-realized refusal is kept in the run folder: $(ConvertTo-CatalogueText $tamperKept)"
    Assert ($tamperResult.aborted -like '*doc-realized*realized_unique_id_duplicate*' -and @(Get-SentAfter $tamperResult 'doc-up-elements').Count -eq 0 -and $tamperRun.DocUpdate.Calls.Count -eq 0) "P4-16 a real realized_* refusal stops the run: $($tamperResult.aborted)"
    if ([IO.Path]::GetFileName($inProcessTree).StartsWith('bim-catalogue-session-', [StringComparison]::Ordinal) -and $inProcessTree.StartsWith([IO.Path]::GetFullPath([IO.Path]::GetTempPath()), [StringComparison]::Ordinal)) { Remove-Item -LiteralPath $inProcessTree -Recurse -Force -ErrorAction SilentlyContinue }
    # The client-side refusals (collinear arc, crossed outline, closed roof profile, zero move, full turn, save_copy
    # outside the copies root and over an existing file, save_as into an owner folder and over an existing file) are
    # refused by the real CLI before the pipe (off Windows also both save_as targets, args_invalid).
    $clientSteps = @($real.steps | Where-Object { $_.key -in $clientKeys })
    $notForwarded = @($clientKeys) + $(if ($IsWindows) { @() } else { @('c-as-outside', 'c-as-save') })
    $sentSteps = @($real.steps | Where-Object { $null -ne $_.request })
    $forwardedCount = @($sentSteps | Where-Object { $_.key -notin $notForwarded -and $_.command -notin 'doc-update', 'doc-realized' }).Count
    $expectedSent = $real.overall.total - $(if ($ownerBlocked) { 1 } else { 0 }) - $(if ($IsWindows) { 0 } else { 2 })
    Assert ($received.Count -eq $forwardedCount + $docLines.Count -and $sentSteps.Count -eq $expectedSent) "pipe must receive every sent step but the client-side refusals ($forwardedCount of $($sentSteps.Count) sent) plus the $($docLines.Count) doc-update requests, got $($received.Count)"
    Assert ($received -notcontains $invalid) 'the collinear arc reached the pipe'
    $forwardedIds = @($real.steps | Where-Object { $_.key -notin $clientKeys } | ForEach-Object { $_.operation_id })
    foreach ($step in $clientSteps) { if ($forwardedIds -notcontains $step.operation_id) { Assert ($received -notcontains $step.operation_id) "client-side refusal $($step.key) reached the pipe" } }
    # P9-12: the fake add-in wrote the three PDF exports into the repository's own .bim/exports: checked, then removed.
    $realExports = [IO.Path]::GetFullPath((Join-Path $root '.bim/exports'))
    foreach ($key in 'e-pdf', 'e-pdf-one', 'c-pdf-clean') {
        $realFolder = [string](Get-CataloguePath (Get-StepField $real $key 'response') 'readback.export.directory')
        $realOwn = $realFolder -and [IO.Path]::GetDirectoryName($realFolder) -eq $realExports -and [IO.Path]::GetFileName($realFolder) -cmatch '\A[0-9]{8}T[0-9]{9}Z(-[0-9]+)?\z'
        Assert ($realOwn -and (Test-Path -LiteralPath $realFolder -PathType Container)) "P9-12 real CLI: $key exports into a new .bim/exports folder: $realFolder"
        if ($realOwn -and (Test-Path -LiteralPath $realFolder -PathType Container)) { Remove-Item -LiteralPath $realFolder -Recurse -Force }
    }
    $realCopy = [IO.Path]::Combine([IO.Path]::GetDirectoryName([IO.Path]::GetFullPath($document)), "BIM-Agentic-Test-c04-$stamp-r7-copia.rvt")
    Assert ((Test-Path -LiteralPath $realCopy -PathType Leaf) -and [string](Get-CataloguePath (Get-StepField $real 'c-save-again' 'response') 'detail') -like 'target_exists:*' -and [string](Get-CataloguePath (Get-StepField $real 'c-outside' 'response') 'detail') -like 'outside_copies_root:*') 'the real CLI refuses the repeat (target_exists) and the outside target (outside_copies_root)'
    Assert (@($received | Where-Object { $_ -eq 'journal.read' }).Count -eq 5) 'the five journal reads reached the pipe as wire lines'
    Assert (@(Get-ChildItem -LiteralPath $requests -Filter *.json).Count -eq $sentSteps.Count) 'one request file per sent step'
    if ($IsWindows -and !$ownerBlocked) { Assert ((Format-CatalogueSummary $real) -like 'Catálogo: 17/17 pasos OK; grupos: *; resultado: TODO OK') "real CLI summary: $(Format-CatalogueSummary $real)" }
    # P1-15: revit-command --all pages query.elements through the real CLI (one pipe request per page); a non-query
    # envelope, a rejected pipe and an unknown option are refused before the pipe.
    $runAll = {
        param([string]$Name, $Envelope, [string]$Pipe, [string]$Option)
        $file = Join-Path $work ("all-$Name.json")
        [IO.File]::WriteAllText($file, ($Envelope | ConvertTo-Json -Depth 10 -Compress), [Text.UTF8Encoding]::new($false))
        $allStart = [Diagnostics.ProcessStartInfo]::new($Dotnet)
        foreach ($argument in @($CliDll, 'revit-command', $file, $Pipe, $Option)) { $allStart.ArgumentList.Add($argument) }
        $allStart.UseShellExecute = $false
        $allStart.RedirectStandardOutput = $true
        $allStart.RedirectStandardError = $true
        $allProcess = [Diagnostics.Process]::Start($allStart)
        try {
            $allOut = $allProcess.StandardOutput.ReadToEndAsync()
            $null = $allProcess.StandardError.ReadToEndAsync()
            if (!$allProcess.WaitForExit(120000)) { $allProcess.Kill(); return @{ Exit = -1; Json = $null; Raw = 'timeout' } }
            $allRaw = $allOut.GetAwaiter().GetResult()
            $allJson = $null
            try { $allJson = $allRaw | ConvertFrom-Json } catch { $allJson = $null }
            @{ Exit = $allProcess.ExitCode; Json = $allJson; Raw = $allRaw }
        } finally { $allProcess.Dispose() }
    }
    # c-save re-pointed the open document to its copy and, on Windows, c-as-save to the new file (Revit Save As), so
    # later requests name the document the run ended on.
    $allDocument = [ordered]@{ path = $(if ($IsWindows) { $realAsSave } else { $realCopy }); unique_id = $documentUid }
    $wallsAll = & $runAll 'walls' ([ordered]@{ protocol_version = 1; operation_id = 'p115-all-walls'; document = $allDocument; command = 'query.elements'; args = [ordered]@{ category = 'wall'; limit = 1 } }) $pipeName '--all'
    $allIds = @($wallsAll.Json.elements | ForEach-Object { [long]$_.id })
    $allReceived = @(Get-Content -LiteralPath $log -ErrorAction SilentlyContinue | Where-Object { $_ -eq 'p115-all-walls' })
    Assert ($wallsAll.Exit -eq 0 -and $wallsAll.Json.status -eq 'succeeded' -and [int]$wallsAll.Json.matched -ge 2 -and [int]$wallsAll.Json.returned -eq [int]$wallsAll.Json.matched -and [int]$wallsAll.Json.pages -eq [int]$wallsAll.Json.matched -and $allReceived.Count -eq [int]$wallsAll.Json.pages -and (($allIds | Sort-Object -Unique) -join ',') -eq ($allIds -join ',')) "revit-command --all pages every wall with limit 1, one pipe request per page: $($wallsAll.Raw)"
    $levelsAll = & $runAll 'levels' ([ordered]@{ protocol_version = 1; operation_id = 'p115-all-levels'; document = $allDocument; command = 'query.levels'; args = [ordered]@{} }) $pipeName '--all'
    Assert ($levelsAll.Exit -eq 1 -and $levelsAll.Json.status -eq 'failed' -and $levelsAll.Json.code -eq 'paging_command_invalid' -and [int]$levelsAll.Json.pages -eq 0 -and @(Get-Content -LiteralPath $log | Where-Object { $_ -eq 'p115-all-levels' }).Count -eq 0) "revit-command --all refuses a non-query envelope before the pipe: $($levelsAll.Raw)"
    $badPipeAll = & $runAll 'bad-pipe' ([ordered]@{ protocol_version = 1; operation_id = 'p115-all-bad-pipe'; document = $allDocument; command = 'query.elements'; args = [ordered]@{ category = 'wall' } }) 'not-a-process-pipe' '--all'
    Assert ($badPipeAll.Exit -eq 1 -and $badPipeAll.Json.code -eq 'explicit_process_pipe_required' -and $null -ne $badPipeAll.Json.PSObject.Properties['pages'] -and [int]$badPipeAll.Json.pages -eq 0) "revit-command --all reports an early refusal in the listing shape: $($badPipeAll.Raw)"
    $unknownOption = & $runAll 'unknown-option' ([ordered]@{ protocol_version = 1; operation_id = 'p115-all-unknown'; document = $allDocument; command = 'query.elements'; args = [ordered]@{ category = 'wall' } }) $pipeName '--everything'
    Assert ($unknownOption.Exit -eq 1 -and $unknownOption.Json.code -eq 'explicit_process_pipe_required' -and $unknownOption.Json.field -eq 'args[3]' -and [string]$unknownOption.Json.detail -like '*--everything*' -and @(Get-Content -LiteralPath $log | Where-Object { $_ -eq 'p115-all-unknown' }).Count -eq 0) "revit-command refuses an unknown option by name: $($unknownOption.Raw)"
    # P1-19: --all opens one pipe connection per page in quick succession; the fake server must accept every next
    # connection (no window where a page connection is reset between two server instances). 200 paged runs (~40s).
    # Reply members are read through PSObject.Properties so a reply of an unexpected shape keeps its diagnostic. The
    # loop stops at the third failure (a stalled server would otherwise cost up to 120s per run).
    $member = { param($Object, [string]$Name) if ($null -ne $Object -and $null -ne $Object.PSObject.Properties[$Name]) { $Object.PSObject.Properties[$Name].Value } }
    $wallTotal = [int](& $member $wallsAll.Json 'matched')
    Assert ($wallTotal -le $stressPagesPerRun) "the stress request budget assumes at most $stressPagesPerRun walls; the catalogue left $wallTotal"
    $stressBad = [Collections.Generic.List[string]]::new()
    $stressDone = 0
    $stressWatch = [Diagnostics.Stopwatch]::StartNew()
    for ($stress = 1; $stress -le $stressRuns -and $stressBad.Count -lt 3; $stress++) {
        $stressId = 'p119-stress-' + $stress.ToString('000')
        $stressRun = & $runAll "stress-$stress" ([ordered]@{ protocol_version = 1; operation_id = $stressId; document = $allDocument; command = 'query.elements'; args = [ordered]@{ category = 'wall'; limit = 1 } }) $pipeName '--all'
        $stressDone++
        $stressReceived = @(Get-Content -LiteralPath $log -ErrorAction SilentlyContinue | Where-Object { $_ -eq $stressId }).Count
        $stressStatus = & $member $stressRun.Json 'status'
        $stressMatched = & $member $stressRun.Json 'matched'
        $stressPages = & $member $stressRun.Json 'pages'
        $stressReturned = & $member $stressRun.Json 'returned'
        $stressOk = $stressRun.Exit -eq 0 -and $stressStatus -eq 'succeeded' -and $null -ne $stressMatched -and [int]$stressMatched -eq $wallTotal -and $null -ne $stressPages -and [int]$stressPages -eq $wallTotal -and $null -ne $stressReturned -and [int]$stressReturned -eq $wallTotal -and $stressReceived -eq $wallTotal
        if (!$stressOk) { $stressBad.Add("run ${stress}: exit=$($stressRun.Exit) status=$stressStatus code=$(& $member $stressRun.Json 'code') detail=$(& $member $stressRun.Json 'detail') matched=$stressMatched pages=$stressPages returned=$stressReturned received=$stressReceived") }
        if ($server.HasExited) { $stressBad.Add("fake pipe server exited after run $stress"); break }
    }
    $stressWatch.Stop()
    Assert ($stressBad.Count -eq 0) "revit-command --all stress: $($stressBad.Count) failures in $stressDone/$stressRuns paged runs ($([int]$stressWatch.Elapsed.TotalSeconds)s): $(@($stressBad | Select-Object -First 3) -join ' | ')"
    if ($failures.Count -and $server.HasExited) { $failures.Add('fake pipe server stderr: ' + $serverErr.GetAwaiter().GetResult()) }
    # Review S2, through the real CLI: an add-in pipe that runs the first write of an --execute and drops its reply. The
    # CLI reports that step failed with reply_lost true and the rest not_sent, and never sends it again (the session
    # stops on such an entry: in-process cases above). A fresh fake pipe of its own; the plan comes from its dry run.
    $dropPipe = 'bim-agentic-os-2025-' + (Get-Random -Minimum 100000 -Maximum 999999)
    $dropReady = Join-Path $work 'drop-ready.txt'
    $dropLog = Join-Path $work 'drop-received.txt'
    $dropStart = [Diagnostics.ProcessStartInfo]::new($pwsh)
    foreach ($argument in @('-NoProfile', '-File', "$PSScriptRoot/fake-revit-command-pipe.ps1", '-PipeName', $dropPipe, '-DocumentUid', $documentUid, '-ReadyFile', $dropReady, '-LogFile', $dropLog, '-MaxRequests', '50', '-TimeoutSeconds', '300', '-DropReplyCommand', 'view.create_plan')) { $dropStart.ArgumentList.Add($argument) }
    $dropStart.UseShellExecute = $false
    $dropStart.RedirectStandardOutput = $true
    $dropStart.RedirectStandardError = $true
    $dropServer = [Diagnostics.Process]::Start($dropStart)
    try {
        $null = $dropServer.StandardOutput.ReadToEndAsync()
        $dropErr = $dropServer.StandardError.ReadToEndAsync()
        $dropDeadline = [DateTime]::UtcNow.AddSeconds(60)
        while (!(Test-Path -LiteralPath $dropReady) -and [DateTime]::UtcNow -lt $dropDeadline -and !$dropServer.HasExited) { Start-Sleep -Milliseconds 100 }
        if (!(Test-Path -LiteralPath $dropReady)) { throw "drop-reply fake pipe did not start: $(if ($dropServer.HasExited) { $dropErr.GetAwaiter().GetResult() })" }
        $picked = @{ level = '0f1e2d3c-4b5a-6978-8796-a5b4c3d2e1f0-0000d000' }
        $dropRequest = New-CatalogueDocUpdateRequest 0 0 ([ordered]@{ ('element:' + $script:CatalogueDocUpdateWallId) = '0f1e2d3c-4b5a-6978-8796-a5b4c3d2e1f0-0000d001'; ('element:' + $script:CatalogueDocUpdateDoorId) = '0f1e2d3c-4b5a-6978-8796-a5b4c3d2e1f0-0000d002' }) $null
        $dropRequest['bindings']['document'] = [ordered]@{ path = [IO.Path]::GetFullPath($document); unique_id = $documentUid }
        $dropRequests = Join-Path $work 'requests-drop'
        $dropDry = Invoke-CatalogueDocUpdate -Dotnet $Dotnet -CliDll $CliDll -PipeName $dropPipe -RequestDirectory $dropRequests -Index 1 -Key 'drop-plan' -Json ($dropRequest | ConvertTo-Json -Depth 20 -Compress) -TimeoutSeconds 120
        $dropDryLine = $null
        try { $dropDryLine = $dropDry.output | ConvertFrom-Json } catch { $dropDryLine = $null }
        $dropSha = [string](Get-CatalogueMember $dropDryLine 'sha256')
        $dropRequest['expected_document'] = $dropSha
        $dropRun = Invoke-CatalogueDocUpdate -Dotnet $Dotnet -CliDll $CliDll -PipeName $dropPipe -RequestDirectory $dropRequests -Index 2 -Key 'drop-run' -Json ($dropRequest | ConvertTo-Json -Depth 20 -Compress) -TimeoutSeconds 120
        $dropLine = $null
        try { $dropLine = $dropRun.output | ConvertFrom-Json } catch { $dropLine = $null }
        $dropEntries = @(Get-CatalogueList $dropLine 'report' | ForEach-Object { $_ })
        $dropLost = @($dropEntries | Where-Object { (Get-CatalogueMember $_ 'reply_lost') -eq $true })
        $dropReceived = @(Get-Content -LiteralPath $dropLog -ErrorAction SilentlyContinue)
        $dropLostId = [string](Get-CatalogueMember (Get-CatalogueFirst $dropLost) 'operation_id')
        Assert ($dropSha -match '\A[0-9A-F]{64}\z' -and $dropRun.exit_code -eq 1 -and [string](Get-CatalogueMember $dropLine 'status') -eq 'failed' -and $dropEntries.Count -eq 9 -and $dropLost.Count -eq 1 -and [string](Get-CatalogueMember (Get-CatalogueFirst $dropEntries) 'command') -eq 'view.create_plan' -and (Get-CatalogueMember (Get-CatalogueFirst $dropEntries) 'reply_lost') -eq $true -and @($dropEntries | Select-Object -Skip 1 | Where-Object { (Get-CatalogueMember $_ 'status') -ne 'not_sent' }).Count -eq 0) "P4-14 through the real CLI a dropped reply is reported reply_lost and nothing after it is sent: $($dropRun.output)"
        Assert ($dropLostId -and @($dropReceived | Where-Object { $_ -eq $dropLostId }).Count -eq 1 -and @($dropReceived | Where-Object { $_ -like 'docnew.*' }).Count -eq 1) "P4-14 the write whose reply was dropped reached the pipe exactly once: $($dropReceived -join ',')"
    } finally { if (!$dropServer.HasExited) { $dropServer.Kill() }; $dropServer.Dispose() }
    # P9-38, through the real CLI: a fake pipe of its own started with the test-only railing faults RailingPositionUnread and
    # RailingRailHostUnread (no railing position and no rail host to read) runs the whole -Catalogue; the owner console
    # block prints one 'Sin verificar (barandas)' line per note the CLI replies left and the run line counts them.
    $railPipe = 'bim-agentic-os-2025-' + (Get-Random -Minimum 100000 -Maximum 999999)
    $railReady = Join-Path $work 'railing-ready.txt'
    $railLog = Join-Path $work 'railing-received.txt'
    $railStart = [Diagnostics.ProcessStartInfo]::new($pwsh)
    foreach ($argument in @('-NoProfile', '-File', "$PSScriptRoot/fake-revit-command-pipe.ps1", '-PipeName', $railPipe, '-DocumentUid', $documentUid, '-ReadyFile', $railReady, '-LogFile', $railLog, '-MaxRequests', '1000', '-TimeoutSeconds', '900', '-RailingFaults', 'RailingPositionUnread,RailingRailHostUnread')) { $railStart.ArgumentList.Add($argument) }
    $railStart.UseShellExecute = $false
    $railStart.RedirectStandardOutput = $true
    $railStart.RedirectStandardError = $true
    $railServer = [Diagnostics.Process]::Start($railStart)
    try {
        $null = $railServer.StandardOutput.ReadToEndAsync()
        $railErr = $railServer.StandardError.ReadToEndAsync()
        $railDeadline = [DateTime]::UtcNow.AddSeconds(60)
        while (!(Test-Path -LiteralPath $railReady) -and [DateTime]::UtcNow -lt $railDeadline -and !$railServer.HasExited) { Start-Sleep -Milliseconds 100 }
        $railStarted = Test-Path -LiteralPath $railReady
        Assert $railStarted "P9-38: the fake pipe starts with -RailingFaults: $(if ($railServer.HasExited) { $railErr.GetAwaiter().GetResult() -replace '[\r\n]+', ' ' })"
        if ($railStarted) {
            # P9-40: the three PDF exports this run makes go into the repository's own .bim/exports and are removed in a
            # finally. P9-42: when the run returns, only the folders its replies name (readback.export.directory) are
            # removed; only when something in it throws is every folder that appeared there meanwhile removed. P9-44: of
            # those only the folders both named and new since the run started (a named folder there before is kept); a
            # $Named that throws is a failed assertion, and the replies must name the three PDF export folders below.
            # P9-46: new folders the replies do not name are a failed assertion; the fallback (the body or $Named throws)
            # removes only new folders stamped within this run's own time window; paths compare case-exact on Linux.
            # The body runs in the helper's scope, so the run result comes back through $railRun.
            $railRun = @{ Result = $null }
            Invoke-TestExportsCleaned $realExports {
                $railRequests = Join-Path $work 'requests-railing'
                $railInvoke = { param($index, $key, $json) Invoke-CatalogueCli -Dotnet $Dotnet -CliDll $CliDll -PipeName $railPipe -RequestDirectory $railRequests -Index $index -Key $key -Json $json -TimeoutSeconds 60 }
                $railWire = { param($index, $key, $line) Invoke-CatalogueWire -PipeName $railPipe -Line $line -RequestDirectory $railRequests -Index $index -Key $key -TimeoutSeconds 60 }
                $railDocUpdate = { param($index, $key, $json) Invoke-CatalogueDocUpdate -Dotnet $Dotnet -CliDll $CliDll -PipeName $railPipe -RequestDirectory $railRequests -Index $index -Key $key -Json $json -TimeoutSeconds 120 }
                $railReal = Invoke-CatalogueSequence -Stamp $stamp -Run 9 -DocumentPath ([IO.Path]::GetFullPath($document)) -DocumentUid $documentUid -Invoke $railInvoke -InvokeWire $railWire -InvokeDocUpdate $railDocUpdate
                $railRun.Result = $railReal
                $railReceived = @(Get-Content -LiteralPath $railLog -ErrorAction SilentlyContinue)
                $railNotes = @(Get-CatalogueRailingUnverifiedNotes $railReal)
                $railLines = @(Get-TestConsoleLines $railReal)
                $railMissing = @($railNotes | Where-Object { $note = $_; @($railLines | Where-Object { $_ -ceq "  Sin verificar (barandas): $note" }).Count -ne 1 })
                $railRunLine = [string](@($railLines | Where-Object { $_ -like '>>> Ejecución 1:*' }) | Select-Object -Last 1)
                $railSteps = @(foreach ($key in 'm-on-stair', 'm-on-stair-stringer') { Get-Step $railReal $key })
                $railUnread = @($railSteps | ForEach-Object { Get-CatalogueList (Get-CataloguePath $_.response 'readback') 'railings' | ForEach-Object { $_ } } | Where-Object { $null -eq $_.position -and $_.position_verified -eq $false })
                Add-TestNotice "::notice title=P9-38 railing faults through the real CLI::$($railReal.overall.total) steps (in-process $($full.overall.total)); $($railNotes.Count) notes; $($railLines.Count) console lines; socket paths: $($p950Lengths -join '; ')"
                Assert ($railReal.overall.total -eq $full.overall.total -and $railReal.overall.total -eq 247 -and @($railSteps | Where-Object { $_.passed -and $railReceived -contains $_.operation_id }).Count -eq 2 -and $railUnread.Count -ge 2) "P9-38: through the real CLI both Place on Host steps pass on the faulted pipe with unread railing positions: $(@($railSteps | ForEach-Object { "$($_.key) $($_.passed) $($_.reason)" }) -join ' | ')"
                Assert ($railNotes.Count -ge 4 -and @($railNotes | Where-Object { $_ -like 'm-on-stair: *' }).Count -ge 2 -and @($railNotes | Where-Object { $_ -like 'm-on-stair-stringer: *' }).Count -ge 2 -and $railMissing.Count -eq 0 -and $railRunLine -like "*(con $($railNotes.Count) sin verificar en barandas*") "P9-38: through the real CLI the owner console prints each 'Sin verificar (barandas)' line once and the run line counts them: $($railLines -join ' / ')"
                # P9-40: the console line count differs by OS (run 50972796476: 33 on core-windows, 38 on core/ubuntu) because
                # the owner console prints one line per step that did not pass, then one per group, one per railing note and
                # the run line. On Windows every step passes; elsewhere the real CLI refuses both save_as targets as
                # args_invalid path_relative before the pipe (P1-14), so the five save_as steps ($asKeys) fail: 5 more lines.
                # An owner file listing no usable owner folder blocks c-as-outside. On Windows that adds one line (the only
                # step not passing). Off Windows it adds none: c-as-outside is one of the five save_as steps above, so it is
                # already one of those 5 lines, blocked instead of refused. P9-42: the group count is the real-CLI run's own.
                # P9-80: the group aberturas adds one group line on every OS (34 on Windows, 39 elsewhere); P9-81: the group enlazar
                # one more (35 on Windows, 40 elsewhere); P9-82: the group platea one more (36 on Windows, 41 elsewhere).
                $railNotPassing = @($railReal.steps | Where-Object { !$_.passed } | ForEach-Object { [string]$_.key })
                $railExpectedNotPassing = @(if ($IsWindows) { if ($ownerBlocked) { 'c-as-outside' } } else { $asKeys })
                $railExpectedLines = @($railReal.groups).Count + $railNotes.Count + 1 + $railExpectedNotPassing.Count
                $railPinnedLines = if ($ownerBlocked) { $railExpectedLines } elseif ($IsWindows) { 36 } else { 41 }
                Assert (($railNotPassing -join ',') -ceq ($railExpectedNotPassing -join ',') -and $railLines.Count -eq $railExpectedLines -and $railLines.Count -eq $railPinnedLines -and @($railLines | Where-Object { $_ -like '  Falló el paso *' -or $_ -like '  Bloqueado el paso *' }).Count -eq $railExpectedNotPassing.Count) "P9-40: the railing console has $railExpectedLines lines on $(if ($IsWindows) { 'Windows' } else { 'this OS' }) ($(@($railReal.groups).Count) groups (in-process $(@($full.groups).Count)) + $($railNotes.Count) notes + 1 run line + not passed '$($railExpectedNotPassing -join ',')'; pinned $railPinnedLines): got $($railLines.Count), not passed '$($railNotPassing -join ',')'"
            } { Get-TestReplyExportFolders $railRun.Result }
            # P9-44: the replies name exactly the three PDF export folders (e-pdf, e-pdf-one, c-pdf-clean), each its own.
            $railNamedFolders = @(Get-TestReplyExportFolders $railRun.Result)
            $railPdfFolders = @(foreach ($key in 'e-pdf', 'e-pdf-one', 'c-pdf-clean') { [string](Get-CataloguePath (Get-StepField $railRun.Result $key 'response') 'readback.export.directory') })
            $railPdfDistinct = @($railPdfFolders | Where-Object { $_ } | Sort-Object -Unique)
            Assert ($railPdfDistinct.Count -eq 3 -and (@($railNamedFolders | Sort-Object) -join '|') -ceq ($railPdfDistinct -join '|')) "P9-44: the faulted run's replies name the three PDF export folders (e-pdf, e-pdf-one, c-pdf-clean) and no other: named '$($railNamedFolders -join ' | ')', PDF steps '$($railPdfFolders -join ' | ')'"
            # P9-40: and none of this run's export folders is left behind (P9-44: the same list the replies name).
            $railLeft = @($railNamedFolders | Where-Object { Test-Path -LiteralPath $_ })
            Assert ($railLeft.Count -eq 0) "P9-40: the faulted run's export folders are removed: $($railLeft -join ' | ')"
        }
    } finally { if (!$railServer.HasExited) { $railServer.Kill() }; $railServer.Dispose() }
    # Dead pipe: the add-in is gone, the CLI cannot connect, the run stops after the first step.
    if (!$server.HasExited) { $server.Kill(); $null = $server.WaitForExit(10000) }
    $deadRequests = Join-Path $work 'requests-dead'
    $deadInvoke = { param($index, $key, $json) Invoke-CatalogueCli -Dotnet $Dotnet -CliDll $CliDll -PipeName $pipeName -RequestDirectory $deadRequests -Index $index -Key $key -Json $json -TimeoutSeconds 60 }
    $deadRun = Invoke-CatalogueSequence -Stamp $stamp -Run 8 -DocumentPath ([IO.Path]::GetFullPath($document)) -DocumentUid $documentUid -Invoke $deadInvoke -InvokeWire $invokeWire
    $firstDead = $deadRun.steps[0]
    Assert ($null -ne $deadRun.aborted -and !$firstDead.passed -and $deadRun.overall.not_sent -eq $deadRun.overall.total - 1) "dead pipe must stop the real CLI run after one step: $($deadRun.aborted) / $($firstDead.reason) / $($firstDead.raw_response)"
} finally {
    if ($server) { if (!$server.HasExited) { $server.Kill() }; $server.Dispose() }
    if (!$IsWindows) { $env:TMPDIR = $savedTmp }
    Exit-TestOwnerRoot $ownerFileCreated $enabledRootsFile $testOwnerText
    $boundary = [IO.Path]::GetFullPath((Join-Path $root '.bim/native-runs')) + [IO.Path]::DirectorySeparatorChar
    $target = [IO.Path]::GetFullPath($runDirectory)
    if ($target.StartsWith($boundary, [StringComparison]::Ordinal) -and [IO.Path]::GetFileName($target).StartsWith('catalogue-test-', [StringComparison]::Ordinal)) { Remove-Item -LiteralPath $target -Recurse -Force }
}
} # P9-76: end of the real-CLI Invoke-TestNoticesFinally body (its finally wrote the notices)
# P9-74: the P9-38 step-count notice (247 steps since P9-82, the -Catalogue total) is one of the real-CLI run's notices and the
# first this script annotates (P9-76: the budget below replaces the P9-74 'at most 7').
$p974Steps = 247
$p974Railing = @($testNotices | Where-Object { $_ -clike '::notice title=P9-38 *' })
$p974Want = "::notice title=P9-38 railing faults through the real CLI::$p974Steps steps (in-process $p974Steps);*"
Assert ($p974Railing.Count -eq 1 -and $p974Railing[0] -clike $p974Want) ("P9-74: the real-CLI run has one P9-38" +
    " '$p974Steps steps' notice: $($testNotices -join ' | ')")
# P9-76: the budget. No gate before catalogue-session-cli in scripts/verify.ps1 prints a notice (scanned), so this
# script's notices are the step's first; it keeps to 2 (P9-38 carrying the socket paths, and the merged
# bim958s-bim966s or the Windows P9-72 notice). This depends on the verify.ps1 step order. P9-78: the later gates
# printed 11 (red run 52519001107: 2 here + 11 = 13, 3 dropped); generative-tests now prints one merged notice, and
# scripts/verify.ps1 fails when a gate prints past its share ($noticeShares there: this script's share is 2).
$p976Budget = 2
# P9-76 review: the socket-paths facts ride in the P9-38 notice, after its '247 steps (in-process 247);' text.
$p976Sockets = "socket paths: $($p950Lengths -join '; ')"
Assert ($p950Lengths.Count -ge 2 -and $p974Railing.Count -eq 1 -and $p974Railing[0].EndsWith("; $p976Sockets", [StringComparison]::Ordinal) -and
    @($testNotices | Where-Object { $_ -clike '::notice title=catalogue railing socket paths*' }).Count -eq 0) ("P9-76:" +
    " the P9-38 notice carries the $($p950Lengths.Count) socket-path facts and no separate socket-paths notice is" +
    " left: $($testNotices -join ' | ')")
$p976Gates = Get-TestNoticeGatesBefore ([IO.File]::ReadAllText([IO.Path]::Combine($root, 'scripts', 'verify.ps1'))) 'catalogue-session-cli' $root $PSCommandPath
Assert ($p976Gates.Found -and $p976Gates.Scanned.Count -ge 10 -and $p976Gates.Printing.Count -eq 0 -and
    $testNotices.Count -le $p976Budget) ("P9-76: the real-CLI run has at most $p976Budget notices and no earlier" +
    " verify.ps1 gate prints one: $($testNotices.Count) notices '$($testNotices -join ' | ')'; gate found" +
    " $($p976Gates.Found), $($p976Gates.Scanned.Count) sources scanned, printing '$($p976Gates.Printing -join ' | ')'")
if ($env:GITHUB_ACTIONS) {
    Assert ($testAnnotated.Count -eq $testNotices.Count -and $testAnnotated.Count -ge 1 -and $testAnnotated[0] -clike $p974Want) ("P9-74:" +
        " the P9-38 step-count notice is the first annotation this script writes: $($testAnnotated -join ' | ')")
}
if ($failures.Count -and $env:GITHUB_ACTIONS) { Get-TestFailureSummary 'catalogue session CLI' $failures }
if ($failures.Count) { throw ("catalogue session CLI checks failed:`n" + ($failures -join "`n")) }
'PASS catalogue session through the real CLI revit-command verb and a fake add-in pipe: v1 17/17 and every one-run group passed (P1-11 included), client-side refusals not forwarded, dead pipe stops the run'
