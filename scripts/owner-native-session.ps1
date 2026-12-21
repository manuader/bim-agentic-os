# One owner-attended native session: native source check, Release builds, then N isolated Revit A/B runs.
# Each run uses a NEW child Revit process with its own run directory and staged manifest. Revit processes that
# were already running (for example a production model) are recorded and never touched. The unsigned add-in
# prompt needs the owner's Load Once in each child; this script only waits for it, it never answers it.
# -Catalogue (C04 + P1-06 one-run verification) replaces the A/B evaluation with the scripted owner sequence of
# scripts/owner-catalogue-steps.ps1 through the CLI revit-command verb: first the 17 catalogue v1 steps, unchanged,
# then, in one go, every later group that waits for Revit, each step checked against its readback with requested vs
# observed rows: v2 (P9-01 roof, stair, curtain wall, floor opening), vistas (P4-01 plan, section, boxed 3D),
# snapshot (P2-01 query.snapshot twice byte-identical, door/window on the wall axis, floor unmapped), consultas
# (P1-02 query.elements/query.inspect, truncation, reference_not_found), estructura (P9-02), documentacion (P4-02 and the P4-14 documentation update of its own wall and door through doc-update --execute, invoked per call with -DocUpdateTimeoutSeconds;
# dimensions, tags, schedule, sheet, views on the sheet, duplicate placement refused), diario (P2-03 journal.read,
# sent straight to the add-in pipe), then (P1-11) formas (P9-09 direct_shape.create box and extrusion, crossed outline
# refused), extrusion (P9-07 roof.create_extrusion barrel on an axis-aligned, a reversed and a diagonal plane, closed
# profile refused), transformar (P1-09/P1-10 element.move with replay, copy, rotate, mirror; zero move, full turn and
# a door turned without its wall refused) and copia (P1-08 document.save_copy next to the test copy with its sha256
# checked against the file, refused outside .bim/native-runs and on the repeat; Revit then has the copy open; then
# P1-14 document.save_as of the copy as -guardado.rvt next to it, refused into an owner folder and on the repeat, with
# the post-save path readback; Revit then has the new file open and every later step names it), and modificar (P1-05 set_parameter dry run/real/replay, delete dry run/refused/
# confirmed; destructive, always last, on the file Revit has open after the saves). A failed step or group never stops later groups; a timeout, a lost pipe or a
# closed Revit stops the run (nothing more is sent; since P1-06 this also applies to the v1 steps, which before were
# each still sent and failed). A missing fixture precondition (second level, a loaded type of a kind) makes the step
# and its dependents "blocked", not failed. Schedule field names need the Revit UI in English. -CatalogueV1Only
# (implies -Catalogue) runs only the 17 v1 steps.
# Records .bim/native-sessions/<utc>/catalogue-run<N>.json (every step: request, response, requested vs observed,
# pass/fail; copy_path, and since P1-18 save_as_path and save_as_sha256, null unless c-as-save passed) and prints the result line: "Catálogo: 17/17 pasos OK; grupos: v2 6/6, ...; total N/N; resultado: TODO OK"
# means everything passed ("resultado: FALLÓ en <grupos>" names the failed groups; "OK con bloqueados: <grupo (n)>"
# means nothing failed but some preconditions were missing). Unless -CloseWaitSeconds is given
# the child Revit stays open so the owner can look at the (unsaved) result. See docs/owner-verification-session.md.
[CmdletBinding()]
param(
 [ValidateRange(1,10)][int]$Runs = 3,
 [string]$TemplatePath = 'C:/ProgramData/Autodesk/RVT 2025/Templates/Default_M_ENU.rte',
 [string]$RevitExe = 'C:/Program Files/Autodesk/Revit 2025/Revit.exe',
 [ValidateRange(60,1800)][int]$LoadWaitSeconds = 900,
 [ValidateRange(30,900)][int]$EvaluationTimeoutSeconds = 300,
 [ValidateRange(0,600)][int]$CloseWaitSeconds = 180,
 [switch]$SkipSourceCheck,
 [switch]$Catalogue,
 [switch]$CatalogueV1Only,
 [ValidateRange(10,1800)][int]$StepTimeoutSeconds = 300,
 # P4-14: one doc-update call (the dry runs and every write of a documentation update plan, each bounded by the CLI's
 # own read timeout) gets this wait instead of the one-request $StepTimeoutSeconds.
 [ValidateRange(60, 3600)][int]$DocUpdateTimeoutSeconds = 3600
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
if ($PSVersionTable.PSVersion -lt [version]'7.2') { throw 'PowerShell 7.2+ (pwsh) required: run this script with pwsh -File' }
if (!$IsWindows) { throw 'Windows with Revit 2025 required' }
$root = Split-Path $PSScriptRoot
Set-Location $root
. (Join-Path $PSScriptRoot 'owner-catalogue-steps.ps1')
if ($CatalogueV1Only) { $Catalogue = [switch]$true }
. (Join-Path $PSScriptRoot 'owner-revit-common.ps1')
if ($Catalogue -and !$PSBoundParameters.ContainsKey('Runs')) { $Runs = 1 }
if ($Catalogue -and !$PSBoundParameters.ContainsKey('CloseWaitSeconds')) { $CloseWaitSeconds = 0 }
$stamp = [DateTime]::UtcNow.ToString('yyyyMMddTHHmmssZ')
$session = Join-Path $root ".bim/native-sessions/$stamp"
New-Item -ItemType Directory -Force $session | Out-Null
$log = Join-Path $session 'session.log'
# P9-36: railing notes left unverified across the -Catalogue runs, named on the session line.
$catalogueRailingUnverified = 0
function Say([string]$text) { $line = '[' + [DateTime]::UtcNow.ToString('HH:mm:ssZ') + '] ' + $text; Write-Host $line; Add-Content -LiteralPath $log -Value $line }
function Sha([string]$path) { Get-OwnerSha $path }
$summary = [ordered]@{ schema_version = 1; mode = $(if ($Catalogue) { 'catalogue' } else { 'room_ab' }); catalogue_scope = $(if (!$Catalogue) { $null } elseif ($CatalogueV1Only) { 'v1_only' } else { 'one_run_all_groups' }); started_utc = [DateTime]::UtcNow.ToString('o'); session = $session; head = ''; protected_revit_pids = @(); source_check = 'not_run'; builds = [ordered]@{}; runs = @(); finished_utc = $null; outcome = 'incomplete' }
function Save { $summary.finished_utc = [DateTime]::UtcNow.ToString('o'); $summary | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath (Join-Path $session 'summary.json') }

try {
 $summary.head = (& git -C $root rev-parse --short HEAD).Trim()
 Say "Repo head $($summary.head); session evidence in $session"
 $summary.protected_revit_pids = @(Get-Process -Name Revit -ErrorAction SilentlyContinue | ForEach-Object Id)
 Say ("Revit processes already running (never touched): " + ($(if ($summary.protected_revit_pids.Count) { $summary.protected_revit_pids -join ', ' } else { 'none' })))
 foreach ($path in @($TemplatePath, $RevitExe)) { if (!(Test-Path -LiteralPath $path -PathType Leaf)) { throw "Required input missing: $path" } }

 if ($SkipSourceCheck) { $summary.source_check = 'skipped'; Say 'Native source check skipped by request' }
 else {
  Say 'Step 1: native source check against installed Revit DLLs'
  $checkLog = Join-Path $session 'native-source-check.log'
  & (Join-Path $PSHOME 'pwsh.exe') -NoProfile -File (Join-Path $root 'scripts/check-native-source.ps1') *>&1 | Tee-Object -FilePath $checkLog | Out-Host
  if ($LASTEXITCODE -ne 0) { $summary.source_check = 'failed'; throw "Native source check failed; see $checkLog" }
  $summary.source_check = 'passed'
  Say 'Native source check PASSED'
 }

 $dotnet = Get-OwnerDotnet $root
 Say "Step 2: Release builds with $dotnet"
 Invoke-OwnerReleaseBuild -Root $root -Dotnet $dotnet -LogDirectory $session -Projects @('runtimes/revit-native/Bim.Revit.csproj', 'interfaces/cli/Bim.Cli.csproj') -Results $summary.builds
 $assembly = (Resolve-Path (Join-Path $root 'runtimes/revit-native/bin/Release/net8.0-windows/Bim.Revit.dll')).Path
 $coreDll = Join-Path (Split-Path $assembly) 'Bim.Core.dll'
 $cli = (Resolve-Path (Join-Path $root 'interfaces/cli/bin/Release/net8.0/Bim.Cli.dll')).Path
 $summary.builds['Bim.Revit.dll_sha256'] = Sha $assembly
 $summary.builds['Bim.Core.dll_sha256'] = Sha $coreDll
 Say "Built Bim.Revit.dll SHA256 $($summary.builds['Bim.Revit.dll_sha256'])"
 Save

 $manifest = Get-OwnerInstalledManifest
 $addins = Split-Path $manifest
 # A leftover from an earlier native run or open-project session is removed only when this repository staged it.
 $leftover = Remove-OwnerLeftoverManifest -Root $root -Manifest $manifest
 if ($leftover) { Say "Removed leftover fixture manifest from an earlier run ($leftover)" }

 for ($i = 1; $i -le $Runs; $i++) {
  $run = [ordered]@{ index = $i; run_directory = ''; child_pid = $null; bootstrap = 'not_started'; evaluation_exit = $null; outcome = $null; verification_state = $null; product_acceptance = $null; counts = $null; total_ms = $null; revit_execute_ms = $null; staged_addin_sha256 = $null; closed = $null; catalogue = $null }
  $summary.runs += $run
  $runDir = Join-Path $root ('.bim/native-runs/' + [guid]::NewGuid())
  $run.run_directory = $runDir
  Say "Run $i/$Runs : preparing $runDir"
  & (Join-Path $root 'tests/integration/launch-native-fixture.ps1') -RunDirectory $runDir -TemplatePath $TemplatePath -AddinAssembly $assembly -RevitExe $RevitExe -ConfirmIsolatedTestProcess | Out-Null
  $staged = Join-Path $runDir 'addin/Bim.Revit.dll'
  $run.staged_addin_sha256 = Sha $staged
  if ($run.staged_addin_sha256 -ne $summary.builds['Bim.Revit.dll_sha256']) { throw 'Staged add-in differs from the build output' }
  if (Test-Path -LiteralPath $manifest) { throw "Manifest appeared at $manifest during the session; stopping" }
  New-Item -ItemType Directory -Force $addins | Out-Null
  $child = $null
  Copy-Item -LiteralPath (Join-Path $runDir 'Bim.Agentic.Fixture.addin') -Destination $manifest
  try {
  $config = Join-Path $runDir 'fixture-config.json'
  $result = Join-Path $runDir 'fixture-result.json'
  $start = [Diagnostics.ProcessStartInfo]::new($RevitExe)
  $start.UseShellExecute = $false
  # Exactly one opt-in variable: an inherited project variable would make the add-in expose nothing.
  $null = $start.Environment.Remove('BIM_AGENTIC_PROJECT_CONFIG')
  $start.Environment['BIM_AGENTIC_TEST_CONFIG'] = $config
  $child = [Diagnostics.Process]::Start($start)
  $run.child_pid = $child.Id
  @{ process_id = $child.Id; run_directory = $runDir; manifest = $manifest; manifest_sha256 = (Sha $manifest); started_utc = [DateTime]::UtcNow.ToString('o'); protected_pids = $summary.protected_revit_pids } | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $runDir 'controller-launch.json')
  Save
  Say ">>> Ejecución ${i}: se abrió un Revit nuevo (PID $($child.Id)). Cuando aparezca el aviso de seguridad de 'BIM Agentic OS Fixture' en ESA ventana, haga clic en 'Load Once'. Espero hasta $LoadWaitSeconds s."
  Say '>>> No abra otro Revit hasta que termine esta sesión: mientras el manifiesto de prueba está instalado, un Revit nuevo cargaría el complemento de prueba.'
  $deadline = [DateTime]::UtcNow.AddSeconds($LoadWaitSeconds)
  while ([DateTime]::UtcNow -lt $deadline -and !(Test-Path -LiteralPath $result)) {
   if ($child.HasExited) { break }
   Start-Sleep -Milliseconds 500
  }
   if (!(Test-Path -LiteralPath $result)) { $run.bootstrap = $(if ($child.HasExited) { 'child_exited' } else { 'timed_out' }); throw "Run $i bootstrap $($run.bootstrap); no fixture evidence" }
   Start-Sleep -Milliseconds 500
   $boot = Get-Content -LiteralPath $result -Raw | ConvertFrom-Json
   if ($boot.status -ne 'succeeded') { $run.bootstrap = "failed:$($boot.code)"; throw "Run $i bootstrap failed: $($boot.code)" }
   if ($boot.processId -ne $child.Id -or $boot.pipeName -ne ('bim-agentic-os-2025-' + $child.Id)) { $run.bootstrap = 'provenance_mismatch'; throw "Run $i fixture evidence does not match child PID $($child.Id)" }
   $expectedDocument = [IO.Path]::GetFullPath((Join-Path $runDir 'BIM-Agentic-Test.rvt'))
   if (![IO.Path]::GetFullPath([string]$boot.documentPath).Equals($expectedDocument, [StringComparison]::OrdinalIgnoreCase)) { $run.bootstrap = 'document_mismatch'; throw "Run $i fixture document is not this run's own fixture" }
   $run.bootstrap = 'succeeded'
   if ($Catalogue) {
    if ($CatalogueV1Only) { Say ">>> Ejecución ${i}: Revit está listo (PID $($child.Id)). Ahora el script crea muros, una puerta, una ventana, un suelo y una habitación en el modelo de prueba (solo catálogo v1). No toque Revit hasta que termine." }
    else { Say ">>> Ejecución ${i}: Revit está listo (PID $($child.Id)). Ahora el script corre el catálogo v1 y después todos los grupos pendientes (v2, vistas, snapshot, consultas, estructura, documentación (que al final, con doc-update --execute, crea la documentación por defecto de su propio muro y su puerta, mueve el muro y rehace la etiqueta de la puerta), diario, formas, techos por extrusión, mover/copiar/rotar/reflejar, guardar una copia y guardar como y, al final, modificar y borrar) en el modelo de prueba. No toque Revit hasta que termine." }
    $catalogueRequests = Join-Path $runDir 'catalogue-requests'
    $catalogueInvoke = { param($index, $key, $json) Invoke-CatalogueCli -Dotnet $dotnet -CliDll $cli -PipeName $boot.pipeName -RequestDirectory $catalogueRequests -Index $index -Key $key -Json $json -TimeoutSeconds $StepTimeoutSeconds }
    $catalogueWire = { param($index, $key, $line) Invoke-CatalogueWire -PipeName $boot.pipeName -Line $line -RequestDirectory $catalogueRequests -Index $index -Key $key -TimeoutSeconds $StepTimeoutSeconds }
    $catalogueDocUpdate = { param($index, $key, $json) Invoke-CatalogueDocUpdate -Dotnet $dotnet -CliDll $cli -PipeName $boot.pipeName -RequestDirectory $catalogueRequests -Index $index -Key $key -Json $json -TimeoutSeconds $DocUpdateTimeoutSeconds }
    $sequence = Invoke-CatalogueSequence -Stamp $stamp -Run $i -DocumentPath $boot.documentPath -DocumentUid $boot.documentUniqueId -Invoke $catalogueInvoke -InvokeWire $catalogueWire -InvokeDocUpdate $catalogueDocUpdate -V1Only:$CatalogueV1Only -Progress { param($line) Say "  $line" } -Alive { !$child.HasExited }
    $cataloguePath = Join-Path $session "catalogue-run$i.json"
    [ordered]@{
     schema_version = 1; session_stamp = $stamp; run = $i; head = $summary.head; child_pid = $child.Id; pipe_name = $boot.pipeName
     document_path = $boot.documentPath; document_unique_id = $boot.documentUniqueId; revit_build = $boot.revitBuild
     scope = $summary.catalogue_scope
     result_line = (Format-CatalogueSummary $sequence); counts = $sequence.counts; groups = $sequence.groups; overall = $sequence.overall; all_passed = $sequence.all_passed; aborted = $sequence.aborted; picked = $sequence.picked
     fixture_saved = $false
     copy_path = $sequence.picked['copy_path']
     # P1-18: the file c-as-save wrote and the sha256 it read back (checked equal to the file on disk), only when c-as-save
     # passed; both null otherwise (failed, not sent, -CatalogueV1Only).
     save_as_path = $($savedAs = @($sequence.steps | Where-Object { $_.key -eq 'c-as-save' -and $_.passed } | Select-Object -First 1); if ($savedAs.Count -and $sequence.picked['save_as_path']) { [string]$sequence.picked['save_as_path'] } else { $savedAs = @(); $null })
     save_as_sha256 = $(if ($savedAs.Count) { [string](Get-CataloguePath $savedAs[0].response 'readback.save_as.sha256') } else { $null })
     open_document_path = $(if ($sequence.picked['document_path']) { $sequence.picked['document_path'] } else { $boot.documentPath })
     document_switched_by = $sequence.picked['document_switched_by']
     document_note = 'The fixture document is never saved. The copia group saves two new files next to the fixture, before the destructive group: document.save_copy writes BIM-Agentic-Test-c04-*-copia.rvt (copy_path) and document.save_as then saves that copy as BIM-Agentic-Test-c04-*-guardado.rvt (save_as_path, with the sha256 read back as save_as_sha256, when c-as-save passed; null otherwise); Revit ends with the file open_document_path names open and the last group (which deletes the v1 south wall and its door) changes it only in memory. Closing the child Revit without saving discards those changes.'
     steps = $sequence.steps
    } | ConvertTo-Json -Depth 24 | Set-Content -LiteralPath $cataloguePath
    $run.catalogue = [ordered]@{ file = $cataloguePath; counts = $sequence.counts; groups = $sequence.groups; overall = $sequence.overall; all_passed = $sequence.all_passed; aborted = $sequence.aborted }
    $run.outcome = Format-CatalogueSummary $sequence
    foreach ($step in @($sequence.steps | Where-Object { !$_.passed })) { Say "  $(if ($step.blocked) { 'Bloqueado' } else { 'Falló' }) el paso $($step.index) [$($step.group)] ($($step.description)): $($step.reason)" }
    foreach ($group in @($sequence.groups)) { Say "  Grupo $($group.key): $($group.passed)/$($group.total) OK$(if ($group.blocked) { ", $($group.blocked) bloqueados" })$(if ($group.not_sent) { ", $($group.not_sent) sin enviar" })" }
    # P9-36: railing evidence left unverified is never a silent TODO OK: every picked.railing_unverified note is printed
    # (a failing step's too, marked "paso fallido") and the run line counts them.
    $railingNotes = @(Get-CatalogueRailingUnverifiedNotes $sequence)
    foreach ($note in $railingNotes) { Say "  Sin verificar (barandas): $note" }
    $catalogueRailingUnverified += $railingNotes.Count
    Say ">>> Ejecución ${i}: $($run.outcome)$(if ($railingNotes.Count) { " (con $($railingNotes.Count) sin verificar en barandas: vea las líneas 'Sin verificar' de arriba)" }). Detalle: $cataloguePath"
   }
   else {
    Say "Run ${i}: fixture ready in PID $($child.Id); running the A/B evaluation (no automatic retry)"
     try {
      & (Join-Path $root 'tests/integration/native-room-ab.ps1') -RunDirectory $runDir -DocumentPath $boot.documentPath -DocumentIdentity $boot.documentUniqueId -ProcessId $child.Id -PipeName $boot.pipeName -Dotnet $dotnet -CliDll $cli -TimeoutSeconds $EvaluationTimeoutSeconds | Out-Null
      $run.evaluation_exit = $LASTEXITCODE
     } catch { $run.evaluation_exit = 'wrapper_error: ' + $_.Exception.Message; throw }
     $reportPath = Join-Path $runDir 'native-room-report.json'
     if (Test-Path -LiteralPath $reportPath) {
      $report = Get-Content -LiteralPath $reportPath -Raw | ConvertFrom-Json
      $run.outcome = $report.outcome
      $run.verification_state = $report.verification_state
      $run.product_acceptance = $report.product_acceptance
      $run.counts = $report.counts
      $run.total_ms = $report.metrics.total_ms.value
      $run.revit_execute_ms = $report.metrics.revit_execute_ms.value
     }
     Say "Run ${i}: outcome $($run.outcome), product_acceptance $($run.product_acceptance), total_ms $($run.total_ms)"
   }
  }
  finally {
   if ((Test-Path -LiteralPath $manifest) -and (Sha $manifest) -eq (Sha (Join-Path $runDir 'Bim.Agentic.Fixture.addin'))) { Remove-Item -LiteralPath $manifest }
   if ($child -and !$child.HasExited -and $CloseWaitSeconds -gt 0) {
    $null = $child.CloseMainWindow()
    $run.closed = $child.WaitForExit($CloseWaitSeconds * 1000)
    if (!$run.closed) { Say "Run ${i}: child PID $($child.Id) did not close in $CloseWaitSeconds s; left running, close it yourself (not production)" }
   }
   elseif ($child -and !$child.HasExited) {
    if ($Catalogue -and !$CatalogueV1Only -and $run.catalogue -and $sequence.picked['document_path']) {
     Say ">>> Ejecución ${i}: el Revit de prueba (PID $($child.Id)) queda abierto para que mire el resultado. Se guardaron archivos nuevos junto al modelo de prueba (la copia y, si guardar como pasó, el archivo -guardado.rvt); Revit tiene abierto $($sequence.picked['document_path']) con los cambios del último grupo (modificar y borrar) solo en memoria. Al cerrarlo, Revit preguntará si guardar: elija No, así los archivos quedan iguales a los sha256 registrados. El modelo de prueba original no se guardó."
    }
    else { Say ">>> Ejecución ${i}: el Revit de prueba (PID $($child.Id)) queda abierto para que mire el resultado. El modelo de prueba NO está guardado; al cerrarlo, Revit preguntará si guardar: puede elegir No." }
   }
   Save
  }
 }
 if ($Catalogue) {
  $joined = Join-CatalogueResults @($summary.runs | Where-Object { $_.catalogue } | ForEach-Object { $_.catalogue })
  $summary.outcome = Format-CatalogueSummary $joined
  $summary['catalogue_all_passed'] = $joined.all_passed
  Say ">>> Sesión terminada. $($summary.outcome)$(if ($catalogueRailingUnverified) { " (con $catalogueRailingUnverified sin verificar en barandas)" })"
 }
 else {
  $accepted = @($summary.runs | Where-Object { $_.product_acceptance -eq $true }).Count
  $summary.outcome = "$accepted/$Runs runs product_acceptance=true"
  Say "Session finished: $($summary.outcome)"
 }
}
catch { Say "DETENIDO (STOPPED): $($_.Exception.Message)"; $summary.outcome = 'stopped: ' + $_.Exception.Message; throw }
finally { Save; Say "Summary: $(Join-Path $session 'summary.json')" }
