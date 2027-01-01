param([switch]$HostOnly, [string]$Dotnet)
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/harness-common.ps1"
$root = Split-Path $PSScriptRoot
$evidence = Join-Path $root ('.bim/verification/' + [DateTime]::UtcNow.ToString('yyyyMMddTHHmmssfffZ'))
$pwsh = (Get-Process -Id $PID).Path
$env:BIM_PWSH = $pwsh  # tests/mirror-journal drift loop: the fake add-in runs on this pwsh; missing pwsh fails
# P9-78: this script is one CI step (core, core-windows) and GitHub keeps only the first 10 notices of a step. Each
# gate's ::notice lines (counted in its evidence log, as the runner reads them: leading blanks trimmed) must stay
# within its share; a gate not listed has none. The shares add up to at most 9, so one slot stays spare. Measured
# before P9-78 (red run 52519001107, core and core-windows alike): 13 notices, 3 of them dropped: catalogue-session-cli
# 2, mcp-contract 1, cli-inputs 1 (skill-list), generative-tests 7 (now merged into one line), packaging-reproducible 2
# (P4-33 hidden-file control and the P4-38 tokenizer cost, a warning when under its threshold).
$noticeShares = [ordered]@{ 'catalogue-session-cli' = 2; 'mcp-contract' = 1; 'cli-inputs' = 1; 'generative-tests' = 1; 'packaging-reproducible' = 2 }
$noticeCap = 9
function Get-VerifyNoticeCounts([string]$Directory) {
    $counts = [ordered]@{}
    foreach ($file in @(Get-ChildItem -LiteralPath $Directory -Filter '*.log' -File | Sort-Object Name)) {
        $counts[$file.BaseName] = @(Get-Content -LiteralPath $file.FullName | Where-Object { $_ -cmatch '^\s*::notice[\s:]' }).Count
    }
    $counts
}
function Get-VerifyNoticeProblems($Counts, $Shares, [int]$Cap) {
    $shareSum = 0; foreach ($share in $Shares.Values) { $shareSum += $share }
    if ($shareSum -gt $Cap) { "the shares add up to $shareSum, over $Cap" }
    $total = 0
    foreach ($gate in $Counts.Keys) {
        $count = [int]$Counts[$gate]; $total += $count
        $share = if ($Shares.Contains($gate)) { [int]$Shares[$gate] } else { 0 }
        if ($count -gt $share) { "$gate printed $count notices, over its share of $share" }
    }
    if ($total -gt $Cap) { "the step printed $total notices, over $Cap" }
}
# P9-78 plants: a gate past its share, an unlisted gate printing one and shares over the cap are each refused.
$plantProblems = @(Get-VerifyNoticeProblems ([ordered]@{ 'generative-tests' = 2; 'cli-inputs' = 1 }) $noticeShares $noticeCap) +
    @(Get-VerifyNoticeProblems ([ordered]@{ 'planted-gate' = 1 }) $noticeShares $noticeCap) +
    @(Get-VerifyNoticeProblems ([ordered]@{}) ([ordered]@{ a = 5; b = 5 }) $noticeCap)
$plantWant = 'generative-tests printed 2 notices, over its share of 1|planted-gate printed 1 notices, over its share of 0|the shares add up to 10, over 9'
if (($plantProblems -join '|') -cne $plantWant -or @(Get-VerifyNoticeProblems ([ordered]@{ 'generative-tests' = 1 }) $noticeShares $noticeCap).Count -ne 0) {
    throw "P9-78 notice-share self-test failed: '$($plantProblems -join '|')'"
}
try {
    Invoke-EvidenceCommand harness $pwsh @('-NoProfile','-File',"$root/tests/harness/Program.ps1") $evidence
    Invoke-EvidenceCommand static $pwsh @('-NoProfile','-File',"$PSScriptRoot/harness-check.ps1") $evidence
    Invoke-EvidenceCommand baton-coordination $pwsh @('-NoProfile','-File',"$root/tests/baton/verify.ps1") $evidence
    Invoke-EvidenceCommand native-smoke-cli $pwsh @('-NoProfile','-File',"$root/tests/integration/test-native-smoke-cli.ps1") $evidence
    Invoke-EvidenceCommand fixture-launcher $pwsh @('-NoProfile','-File',"$root/tests/integration/test-fixture-launcher.ps1") $evidence
    Invoke-EvidenceCommand catalogue-session $pwsh @('-NoProfile','-File',"$root/tests/integration/test-catalogue-session.ps1") $evidence
    Invoke-EvidenceCommand owner-open-project $pwsh @('-NoProfile','-File',"$root/tests/integration/test-owner-open-project.ps1") $evidence
    Invoke-EvidenceCommand install-mcp $pwsh @('-NoProfile','-File',"$root/tests/integration/test-install-mcp.ps1") $evidence
    Invoke-EvidenceCommand puente-modelado $pwsh @('-NoProfile','-File',"$root/tests/integration/test-puente-modelado.ps1") $evidence
    if ($HostOnly) {
        'MODE host-only: net8 target build and native execution UNVERIFIED'
        Invoke-EvidenceCommand core-tests $pwsh @('-NoProfile','-File',"$PSScriptRoot/test-roslyn.ps1") $evidence
        Invoke-EvidenceCommand benchmark $pwsh @('-NoProfile','-File',"$PSScriptRoot/benchmark-roslyn.ps1") $evidence
    } else {
        if (!$Dotnet) {
            $local = Join-Path $root '.tools/dotnet/dotnet.exe'
            if (Test-Path $local) { $Dotnet = $local } else { $Dotnet = (Get-Command dotnet -ErrorAction SilentlyContinue).Source }
        }
        if (!$Dotnet) { throw 'net8 SDK missing. Install .NET 8 SDK or explicitly use -HostOnly; target build remains unverified.' }
        Invoke-EvidenceCommand sdk $Dotnet @('--info') $evidence
        foreach ($project in @('core/Bim.Core','evaluation/Bim.Evaluation','adapters/ifc/Bim.Ifc.Compiler','interfaces/cli','tests/ifc-compiler','tests/typed-geometry','tests/evaluation','tests/Bim.Tests','tests/reconcile','tests/harness/Benchmark','tests/integration/FixtureGuard.Tests','tests/integration/CheckpointGuard.Tests','tests/integration/NativeRoomGuard.Tests','tests/integration/NativeReconcileGuard.Tests','tests/native-room','interfaces/mcp','tests/mcp','tests/cli','tests/revit-commands','tests/integration/RevitCommandGuard.Tests','tests/graph','tests/brief','tests/audit','tests/bcf','tests/intent','tests/plan-to-commands','tests/skills','core/Bim.Generative','tests/generative','adapters/cad/Bim.Cad','tests/cad','tests/mirror-journal','tests/provenance','adapters/gltf/Bim.Gltf','tests/gltf','tests/classification','tests/local-validation','tests/doc-regeneration','tests/parity-census')) {
            Invoke-EvidenceCommand ('build-' + ($project -replace '/', '-')) $Dotnet @('build',"$root/$project",'--configuration','Release','--warnaserror') $evidence
        }
        Invoke-EvidenceCommand evaluator-unit-health $Dotnet @('run','--project',"$root/tests/evaluation",'--configuration','Release','--no-build') $evidence
        Invoke-EvidenceCommand ifc-compiler-contract $Dotnet @('run','--project',"$root/tests/ifc-compiler",'--configuration','Release','--no-build') $evidence
        Invoke-EvidenceCommand typed-geometry-contract $Dotnet @('run','--project',"$root/tests/typed-geometry",'--configuration','Release','--no-build') $evidence
        Invoke-EvidenceCommand evaluator-cli-health $pwsh @('-NoProfile','-File',"$root/tests/evaluation/test-evaluate-cli.ps1",'-Dotnet',$Dotnet) $evidence
        Invoke-EvidenceCommand native-cli-endpoint $pwsh @('-NoProfile','-File',"$root/tests/integration/test-native-cli-endpoint.ps1",'-Dotnet',$Dotnet,'-CliDll',"$root/interfaces/cli/bin/Release/net8.0/Bim.Cli.dll") $evidence
        Invoke-EvidenceCommand catalogue-session-cli $pwsh @('-NoProfile','-File',"$root/tests/integration/test-catalogue-session.ps1",'-Dotnet',$Dotnet,'-CliDll',"$root/interfaces/cli/bin/Release/net8.0/Bim.Cli.dll") $evidence
        Invoke-EvidenceCommand native-room-contract $Dotnet @('run','--project',"$root/tests/native-room",'--configuration','Release','--no-build') $evidence
        Invoke-EvidenceCommand mcp-contract $Dotnet @('run','--project',"$root/tests/mcp",'--configuration','Release','--no-build') $evidence
        Invoke-EvidenceCommand install-mcp-launch $pwsh @('-NoProfile','-File',"$root/tests/integration/test-install-mcp.ps1",'-Dotnet',$Dotnet,'-McpDll',"$root/interfaces/mcp/bin/Release/net8.0/Bim.Mcp.dll") $evidence
        Invoke-EvidenceCommand native-room-guards $Dotnet @('run','--project',"$root/tests/integration/NativeRoomGuard.Tests",'--configuration','Release','--no-build') $evidence
        Invoke-EvidenceCommand native-reconcile-guards $Dotnet @('run','--project',"$root/tests/integration/NativeReconcileGuard.Tests",'--configuration','Release','--no-build') $evidence
        Invoke-EvidenceCommand checkpoint-guards $Dotnet @('run','--project',"$root/tests/integration/CheckpointGuard.Tests",'--configuration','Release','--no-build') $evidence
        Invoke-EvidenceCommand fixture-guards $Dotnet @('run','--project',"$root/tests/integration/FixtureGuard.Tests",'--configuration','Release','--no-build') $evidence
        Invoke-EvidenceCommand core-tests $Dotnet @('run','--project',"$root/tests/Bim.Tests",'--configuration','Release','--no-build') $evidence
        Invoke-EvidenceCommand reconcile-tests $Dotnet @('run','--project',"$root/tests/reconcile",'--configuration','Release','--no-build') $evidence
        Invoke-EvidenceCommand benchmark $Dotnet @('run','--project',"$root/tests/harness/Benchmark",'--configuration','Release','--no-build') $evidence
        Invoke-EvidenceCommand cli-inputs $Dotnet @('run','--project',"$root/tests/cli",'--configuration','Release','--no-build') $evidence
        Invoke-EvidenceCommand revit-commands-contract $Dotnet @('run','--project',"$root/tests/revit-commands",'--configuration','Release','--no-build') $evidence
        Invoke-EvidenceCommand revit-command-guards $Dotnet @('run','--project',"$root/tests/integration/RevitCommandGuard.Tests",'--configuration','Release','--no-build') $evidence
        Invoke-EvidenceCommand intent-tests $Dotnet @('run','--project',"$root/tests/intent",'--configuration','Release','--no-build') $evidence
        Invoke-EvidenceCommand plan-to-commands-tests $Dotnet @('run','--project',"$root/tests/plan-to-commands",'--configuration','Release','--no-build') $evidence
        Invoke-EvidenceCommand skills-tests $Dotnet @('run','--project',"$root/tests/skills",'--configuration','Release','--no-build') $evidence
        Invoke-EvidenceCommand generative-tests $Dotnet @('run','--project',"$root/tests/generative",'--configuration','Release','--no-build') $evidence
        Invoke-EvidenceCommand cad-tests $Dotnet @('run','--project',"$root/tests/cad",'--configuration','Release','--no-build') $evidence
        Invoke-EvidenceCommand graph-tests $Dotnet @('run','--project',"$root/tests/graph",'--configuration','Release','--no-build') $evidence
        Invoke-EvidenceCommand brief-tests $Dotnet @('run','--project',"$root/tests/brief",'--configuration','Release','--no-build') $evidence
        Invoke-EvidenceCommand audit-tests $Dotnet @('run','--project',"$root/tests/audit",'--configuration','Release','--no-build') $evidence
        Invoke-EvidenceCommand bcf-tests $Dotnet @('run','--project',"$root/tests/bcf",'--configuration','Release','--no-build') $evidence
        Invoke-EvidenceCommand mirror-journal-tests $Dotnet @('run','--project',"$root/tests/mirror-journal",'--configuration','Release','--no-build') $evidence
        Invoke-EvidenceCommand provenance-tests $Dotnet @('run','--project',"$root/tests/provenance",'--configuration','Release','--no-build') $evidence
        Invoke-EvidenceCommand gltf-tests $Dotnet @('run','--project',"$root/tests/gltf",'--configuration','Release','--no-build') $evidence
        Invoke-EvidenceCommand classification-tests $Dotnet @('run','--project',"$root/tests/classification",'--configuration','Release','--no-build') $evidence
        Invoke-EvidenceCommand local-validation-tests $Dotnet @('run','--project',"$root/tests/local-validation",'--configuration','Release','--no-build') $evidence
        Invoke-EvidenceCommand doc-regeneration-tests $Dotnet @('run','--project',"$root/tests/doc-regeneration",'--configuration','Release','--no-build') $evidence
        Invoke-EvidenceCommand parity-census-tests $Dotnet @('run','--project',"$root/tests/parity-census",'--configuration','Release','--no-build') $evidence
        Invoke-EvidenceCommand packaging-reproducible $pwsh @('-NoProfile','-File',"$root/tests/packaging/test-package.ps1",'-Dotnet',$Dotnet) $evidence
    }
    $noticeCounts = Get-VerifyNoticeCounts $evidence
    $noticeProblems = @(Get-VerifyNoticeProblems $noticeCounts $noticeShares $noticeCap)
    $noticeText = (@(foreach ($gate in $noticeCounts.Keys) { if ($noticeCounts[$gate] -or $noticeShares.Contains($gate)) { "$gate $($noticeCounts[$gate])/$(if ($noticeShares.Contains($gate)) { $noticeShares[$gate] } else { 0 })" } }) -join ', ')
    "notice shares (P9-78): $noticeText"
    if ($noticeProblems.Count) {
        if ($env:GITHUB_ACTIONS -eq 'true') { Write-Host ('::error title=verify notice shares::' + (($noticeProblems -join '; ') + '; counts ' + $noticeText) -replace '%', '%25') }
        throw "P9-78 notice shares exceeded: $($noticeProblems -join '; ')"
    }
    'Native acceptance is not executed by this engineering gate. Run tests/integration/native-room-ab.ps1 against a newly opted-in isolated licensed Revit fixture; require its actual report for any native acceptance claim.' | Tee-Object -FilePath "$evidence/native-status.log"
    "PASS available gates; evidence: $evidence"
} catch {
    # CI job logs are not always reachable; one annotation carries the tail of the failing gate's evidence log.
    if ($env:GITHUB_ACTIONS -eq 'true' -and $_.Exception.Message -match '^(\S+) failed with exit code .*\(see (.+\.log)\)$' -and (Test-Path -LiteralPath $Matches[2])) {
        $tail = (@(Get-Content -LiteralPath $Matches[2] -Tail 15) -join ' | ') -replace '[\r\n]+', ' '
        if ($tail.Length -gt 3500) { $tail = $tail.Substring($tail.Length - 3500) }
        Write-Host ("::error title=verify " + $Matches[1] + "::" + ($tail -replace '%', '%25'))
    }
    Write-Error $_; exit 1
}

